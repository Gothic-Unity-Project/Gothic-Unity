using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using DirectMusic;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Audio
{
    public class MusicDomain
    {
        public enum MusicTagsTime
        {
            Day,
            Night
        }

        public enum MusicTagsMode
        {
            Standard,
            Thrill,
            Fight
        }

        /// <summary>
        /// Who decides what plays.
        /// </summary>
        private enum MusicSource
        {
            // The zones' DirectMusic themes (Gothic's own).
            DirectMusic,
            // The Chronicles Of Myrtana's KmLib.dll: its OGG tracks per zone, for the whole session (PlayKmMusic).
            KmLib,
            // A mod's scripts pick OGG files themselves (CMusic.dll, Dolina Zombie: PlayScriptTrack) - until the next
            // game starts or a menu/loading theme plays.
            Script
        }

        public MusicTagsTime TimeTag = MusicTagsTime.Day;
        public MusicTagsMode ModeTag = MusicTagsMode.Standard;

        [Inject] private ConfigService _configService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;


        // Depending on speed of track, 2048 == around less than a second
        // If we cache each call to dxMusic synthesizer, we would skip a lot of transition options as the synthesizer assumes we're already ahead.
        // This is due to the fact, that whenever we ask for data from dxMusic, the handler "moves" forward as it assumes we play to the end until asking for more data.
        // But if we ask for numerous seconds and therefore "cache" music way too long, the transition will take place very late which can be heard by gamers.
        private const int _bufferSize = 2048;
        private const int _frequencyRate = 44100;
        private const int _scriptMusicFadeMs = 2000;
        private const int _scriptMusicInstantFadeMs = 500;


        private AudioSource _audioSourceComp;
        private AudioReverbFilter _reverbFilterComp;
        // Swapped on world load (ResetPerformance) while the audio thread renders - volatile for PCMReaderCallback.
        private volatile Performance _dxPerformance;
        // The replaced performance stays referenced until the next reset - the audio thread may still be rendering it.
        private Performance _retiredPerformance;

        private Dictionary<string, MusicThemeInstance> _themes = new();
        private MusicThemeInstance _currentTheme;
        private DaedalusVm _vm;

        // Set once RenderPcm faulted (see PCMReaderCallback). Read and written on the audio thread only.
        private bool _isMusicRenderingDisabled;

        // The world's music zones with their boxes in world order, its default zone, the zone playing and the player
        // (OpenGothic WorldSound). Empty in the menu and while loading.
        private readonly List<(IZoneMusic Zone, Bounds Bounds)> _zones = new();
        private IZoneMusic _defaultZone;
        private IZoneMusic _currentZone;

        // DeveloperConfig.EnableKmLibMusic: The Chronicles Of Myrtana's own music system (see PlayKmMusic).
        private KmMusicScriptReader.Data _kmMusic;
        private OggMusicPlayer _oggPlayer;
        // The Chronicles' Music_OverrideTrack: this MUSICTRACK plays instead of the zones' until the scripts end it.
        private string _kmOverrideTrack;
        // Set in SetSource only. Read on the audio thread too (PCMReaderCallback).
        private volatile MusicSource _source = MusicSource.DirectMusic;
        // Part of the zone number the scripts read (GetScriptMusicState), one more per world load. It starts somewhere
        // else in every session: a save remembers the scripts' last zone number, after a restart the same number
        // would never make them pick their music again (CMUSIC_PLAY) until the hero changed the zone.
        private int _worldCount = new System.Random().Next(1, 1000);
        private Transform _player;


        public void SetBackgroundMusic(AudioSource audioSource, AudioReverbFilter reverbFilter)
        {
            _audioSourceComp = audioSource;
            _reverbFilterComp = reverbFilter;
        }

        public void Init()
        {
            // The Chronicles Of Myrtana plays OGG tracks through its KmLib.dll; its DirectMusic data only hums.
            if (TryInitKmMusic())
            {
                InitializeUnity();
                return;
            }

            _dxPerformance = Performance.Create(_frequencyRate);

            InitializeUnity();
            InitializeDxMusic();
        }

        private bool TryInitKmMusic()
        {
            if (!_configService.Dev.EnableKmLibMusic)
                return false;

            try
            {
                var script = _resourceCacheService.Vfs.Find("GOTHIC.DAT")?.Buffer.Bytes;
                _kmMusic = KmMusicScriptReader.TryRead(script);
            }
            catch (Exception e)
            {
                Logger.LogWarning($"[KmMusic] Reading the music data failed: {e.Message}", LogCat.Audio);
                _kmMusic = null;
            }

            if (_kmMusic == null || _kmMusic.Zones.Count == 0)
            {
                _kmMusic = null;
                return false;
            }

            _oggPlayer = new OggMusicPlayer();
            SetSource(MusicSource.KmLib);
            GlobalEventDispatcher.GameTimeHourChangeCallback.AddListener(_ => Play());
            Logger.Log($"[KmMusic] {_kmMusic.Tracks.Count} tracks, {_kmMusic.Zones.Count} zones - KmLib music " +
                       "instead of DirectMusic", LogCat.Audio);
            return true;
        }

        /// <summary>
        /// Play active music zone theme with segment tags like NGT + FGT
        /// </summary>
        public void Play()
        {
            PlayInternal();
        }

        /// <summary>
        /// Play a specific music theme without using musicZones and modes.
        /// e.g., for MainMenu music. The last world's zones don't take the music back until the next world is loaded.
        /// </summary>
        public void Play(string musicInstanceName)
        {
            ClearZones();
            PlayInternal(musicInstanceName);
        }

        /// <summary>
        /// Like the engine (OpenGothic WorldSound::tickSoundZone): the zone playing stays while the player is inside it,
        /// else the last zone containing him in world order plays, else the default zone. Zones by priority picked the
        /// big zone around G2's pirate camp instead of the camp's.
        /// </summary>
        public void UpdateZone()
        {
            if (PickZone())
                Play();
        }

        /// <returns>True if another zone plays now.</returns>
        private bool PickZone()
        {
            // Not there yet when the world started (OnWorldLoaded): looked up again, else no zone ever played.
            if (_player == null && _zones.Count > 0)
            {
                _player = GameObject.FindWithTag(Constants.PlayerTag)?.transform;
                if (_player != null)
                    Logger.Log("[Music] Player found after the world's start - zones are picked now", LogCat.Audio);
            }
            if (_player == null)
                return false;

            var zone = FindZone(_player.position);
            if (zone == _currentZone)
                return false;

            Logger.Log($"[Music] Zone '{_currentZone?.Name ?? "-"}' -> '{zone?.Name ?? _defaultZone?.Name ?? "-"}'",
                LogCat.Audio);
            _currentZone = zone;
            RaiseZoneChanged();
            return true;
        }

        private void RaiseZoneChanged()
        {
            var zone = _currentZone ?? _defaultZone;
            if (zone != null)
                GlobalEventDispatcher.MusicZoneChanged.Invoke(zone.Name);
        }
        
        /// <summary>
        /// The time of day and the danger the hero is in (AudioService checks them), and the zone he is in. Plays the
        /// matching theme - once, also when the zone and the situation change together.
        /// </summary>
        public void SetSituation(MusicTagsTime time, MusicTagsMode mode)
        {
            var isSituationChanged = TimeTag != time || ModeTag != mode;
            TimeTag = time;
            ModeTag = mode;

            if (PickZone() || isSituationChanged)
                Play();
        }

        /// <summary>
        /// Play active theme with segment tags like NGT + FGT. Like the engine (OpenGothic
        /// WorldSound::tickSoundZone), a zone that has no theme for this situation falls back: night to day, threat to
        /// fight, both to standard, and at last the zones with lower priority (the world's default zone).
        /// </summary>
        private void PlayInternal()
        {
            if (_source == MusicSource.Script)
                return;

            if (_source == MusicSource.KmLib)
            {
                // No zones while loading and in the menu: an override starts with the world (OnWorldLoaded).
                var kmZone = _currentZone ?? _defaultZone;
                if (kmZone == null)
                    return;
                if (_kmOverrideTrack != null)
                    PlayKmTrack(_kmOverrideTrack, "override of the scripts");
                else
                    PlayKmMusic(kmZone.Name);
                return;
            }

            var zones = new[] { _currentZone, _defaultZone }.Where(i => i != null);

            var timeTags = TimeTag == MusicTagsTime.Night ? new[] { "NGT", "DAY" } : new[] { "DAY" };
            var modeTags = ModeTag switch
            {
                MusicTagsMode.Standard => new[] { "STD" },
                MusicTagsMode.Thrill => new[] { "THR", "FGT", "STD" },
                MusicTagsMode.Fight => new[] { "FGT", "STD" },
                _ => throw new ArgumentOutOfRangeException()
            };

            foreach (var zone in zones)
            {
                // e.g., Towerdungeon_TD => TD is needed only
                var formattedZoneName = zone.Name.Substring(zone.Name.IndexOf("_") + 1);
                foreach (var timeTag in timeTags)
                {
                    foreach (var modeTag in modeTags)
                    {
                        if (!_themes.TryGetValue($"{formattedZoneName}_{timeTag}_{modeTag}", out var theme))
                            continue;

                        PlayInternal(theme);
                        return;
                    }
                }
            }
        }
        
        private void PlayInternal(string musicInstanceName)
        {
            // Menu and loading screen: KmLib plays nothing there (its menu music is an intro video).
            if (_source == MusicSource.KmLib)
            {
                _oggPlayer.Stop(1000);
                return;
            }

            // The scripts' own music is over: Gothic's menu and loading themes play again (DirectMusic), the next
            // game's scripts pick their music anew.
            if (_source == MusicSource.Script)
            {
                _oggPlayer.Stop(0);
                SetSource(MusicSource.DirectMusic);
            }

            if (!_themes.TryGetValue(musicInstanceName, out var music))
                return;
            
            PlayInternal(music);
        }

        private void PlayInternal(MusicThemeInstance theme)
        {
            // Do not restart the current theme if already playing.
            // Multiple MusicThemeInstances can reference the same audio. Therefore, checking actual files only.
            if (_currentTheme != null && theme.File == _currentTheme.File)
            {
                return;
            }
            
            var themeFileNode = _resourceCacheService.Vfs.Find(theme.File);
            if (themeFileNode == null)
            {
                Logger.LogWarning($"Music theme >{theme.File}< not found in VFS. Safety skip", LogCat.Audio);
                return;
            }

            // DMusic crashes for some unfinished small themes (<3kB). Therefore, skipping them now with a warning until fixed.
            // Issue report: https://github.com/GothicKit/dmusic-cs/issues/1

            if (themeFileNode.Buffer.Bytes.Length < 1000)
            {
                Logger.LogWarning($"Music theme >{theme.File}< might be broken with less than 1kB size. Safety skip", LogCat.Audio);
                return;
            }

            var segment = _resourceCacheService.TryGetSegment(theme.File);
            if (segment == null)
            {
                Logger.LogWarning($"Music theme >{theme.File}< could not be prepared for playback. Safety skip",
                    LogCat.Audio);
                return;
            }

            var timing = ToTiming(theme.TransSubType);
            var embellishment = ToEmbellishment(theme.TransType);

            Logger.Log($"Changing music theme to: {theme.File}", LogCat.Audio);

            _dxPerformance.PlayTransition(segment, embellishment, timing);

            // Tests sounded feasible like when you stop the music you get somme afterglow hall.
            // TODO - But I have no clue if decayTime is the right timer to set here. Alter if you have better ears than I have. ;-)
            _reverbFilterComp.decayTime = theme.ReverbTime / 1000; // ms in seconds

            _currentTheme = theme;
        }

        /// <summary>
        /// Like KmLib: the zone's name ends in its MUSICZONE instance (ARCHOLOS_CIT -> CIT, DEFAULT_DEF -> DEF), which
        /// names a MUSICTRACK for day, night and fighting at day/night. The track is an OGG in _work/Data/Music/KM/.
        /// </summary>
        private void PlayKmMusic(string zoneName)
        {
            var zoneKey = zoneName.Substring(zoneName.LastIndexOf('_') + 1);
            if (!_kmMusic.Zones.TryGetValue(zoneKey, out var zone) && !_kmMusic.Zones.TryGetValue("DEF", out zone))
            {
                Logger.LogWarning($"[KmMusic] No music zone definition found for {zoneName}", LogCat.Audio);
                return;
            }

            var isDay = ReflexProjectInstaller.DIContainer.Resolve<GameTimeService>().IsDay();
            var isFight = ModeTag == MusicTagsMode.Fight;
            var trackName = isFight
                ? (isDay ? zone.DayFight : zone.NightFight) ?? (isDay ? zone.Day : zone.Night)
                : (isDay ? zone.Day : zone.Night) ?? zone.Day;
            if (trackName != null)
                PlayKmTrack(trackName, $"{zoneName} ({(isDay ? "day" : "night")}{(isFight ? ", fight" : "")})");
        }

        /// <param name="reason">For the log: the zone and its situation, or the scripts' override.</param>
        private void PlayKmTrack(string trackName, string reason)
        {
            if (!_kmMusic.Tracks.TryGetValue(trackName, out var track) || string.IsNullOrEmpty(track.File))
                return;

            // Same track (another zone with the same music): keep playing.
            if (track.Name == _oggPlayer.CurrentName)
                return;

            // 1.x ships the tracks as .OGG, 2.0 as .OGA (the same Ogg Vorbis data).
            var bytes = (_resourceCacheService.Vfs.Find($"{track.File}.OGG") ??
                         _resourceCacheService.Vfs.Find($"{track.File}.OGA"))?.Buffer.Bytes;
            if (bytes == null)
            {
                Logger.LogWarning($"[KmMusic] {track.File}.OGG/.OGA ({track.Name}) not found", LogCat.Audio);
                return;
            }

            Logger.Log($"[KmMusic] {reason} -> {track.Name} ({track.File}.OGG)", LogCat.Audio);
            _oggPlayer.Play(bytes, track.Name, track.LoopOffsetMs, track.FadeInMs, track.FadeOutMs);
        }

        /// <summary>
        /// KmLib's MusicSystem_OverrideTrack (The Chronicles Of Myrtana's cutscenes, boss fights, tavern musicians):
        /// the MUSICTRACK instance plays instead of the zones' music until DisableKmTrackOverride. Nothing without
        /// KmLib music (DeveloperConfig.EnableKmLibMusic off, other games).
        /// </summary>
        public void OverrideKmTrack(string trackName)
        {
            if (_kmMusic == null)
            {
                Logger.LogWarningOnce("KmMusic.Override", $"[KmMusic] Override {trackName} ignored: no KmLib music " +
                                      "(EnableKmLibMusic off). Logged once.", LogCat.Audio);
                return;
            }
            if (trackName == null || !_kmMusic.Tracks.ContainsKey(trackName))
            {
                Logger.LogWarning($"[KmMusic] Override: no MUSICTRACK '{trackName}' - the zones' music stays.",
                    LogCat.Audio);
                return;
            }

            _kmOverrideTrack = trackName;
            PlayInternal();
        }

        /// <summary>
        /// KmLib's MusicSystem_DisableTrackOverride: the zones' music again. The scripts call it also when nothing is
        /// overridden (every world start, INIT_MusicSystem_Always).
        /// </summary>
        public void DisableKmTrackOverride()
        {
            if (_kmOverrideTrack == null)
                return;

            Logger.Log($"[KmMusic] Override {_kmOverrideTrack} ended - the zones' music again", LogCat.Audio);
            _kmOverrideTrack = null;
            PlayInternal();
        }

        /// <summary>
        /// A mod that plays its own OGG files with a DLL called by its scripts (CMusic.dll, Dolina Zombie): from the
        /// first one found on, the scripts decide what plays (MusicSource.Script) - until a menu or loading theme or the
        /// next game.
        /// </summary>
        public void PlayScriptTrack(string fileName, bool isInstant)
        {
            if (_source == MusicSource.KmLib)
                return;

            _oggPlayer ??= new OggMusicPlayer();
            if (_source == MusicSource.Script && fileName.EqualsIgnoreCase(_oggPlayer.CurrentName))
                return;

            // A missing file leaves the music to the zones' themes - no silence.
            var bytes = _resourceCacheService.Vfs.Find(fileName)?.Buffer.Bytes;
            if (bytes == null)
            {
                Logger.LogWarningOnce($"Music.{fileName}", $"[Music] {fileName} (asked for by the scripts) not found.",
                    LogCat.Audio);
                return;
            }

            SetSource(MusicSource.Script);
            Logger.Log($"[Music] The scripts play {fileName}", LogCat.Audio);
            _oggPlayer.Play(bytes, fileName, 0, isInstant ? 0 : _scriptMusicFadeMs,
                isInstant ? _scriptMusicInstantFadeMs : _scriptMusicFadeMs);
        }

        /// <param name="volume">Like Gothic.ini's musicVolume (0..1), which is applied already.</param>
        public void SetScriptMusicVolume(float volume)
        {
            var iniVolume = _configService.Gothic.IniMusicVolume;
            if (_oggPlayer != null && iniVolume > 0f)
                _oggPlayer.Volume = volume / iniVolume;
        }

        /// <summary>
        /// What such scripts read from the engine: the zone the hero is in (any number, another one per zone and world
        /// visit, 0 without zones) and the situation (0 = normal, 1 = threatened, 2 = fight).
        /// </summary>
        public (int Zone, int Situation) GetScriptMusicState()
        {
            if (_currentZone == null && _defaultZone == null)
                return (0, 0);

            // Asked every frame: a loop, no closure.
            var index = -1;
            for (var i = 0; i < _zones.Count; i++)
            {
                if (_zones[i].Zone == _currentZone)
                {
                    index = i;
                    break;
                }
            }
            return (_worldCount * 1000 + index + 2, (int)ModeTag);
        }

        /// <summary>
        /// A new game or a loaded one starts: the scripts' own music of the last one is over, the zones' themes play
        /// until the scripts pick again (their next CMUSIC_PLAY).
        /// </summary>
        public void OnGameStart()
        {
            if (_source != MusicSource.Script)
                return;

            _oggPlayer?.Stop(0);
            SetSource(MusicSource.DirectMusic);
        }

        /// <summary>
        /// The one place the music source changes. Logged.
        /// </summary>
        private void SetSource(MusicSource source)
        {
            if (_source == source)
                return;

            Logger.Log($"[Music] Source {_source} -> {source}", LogCat.Audio);
            _source = source;
        }

        /// <summary>
        /// Set values based on Gothic.ini
        /// </summary>
        public void UpdateMusicValuesFromIni()
        {
            // If we disable the music component, we can't re-enable music again. It's better to mute it.
            if (!_configService.Gothic.IniMusicEnabled)
                _audioSourceComp.volume = 0f;
            else
                // A music sound of 1f is way too loud. We therefore turn it down based on some experience.
                _audioSourceComp.volume = _configService.Gothic.IniMusicVolume / 3;
        }

        private void InitializeUnity()
        {
            UpdateMusicValuesFromIni();

            var audioClip = AudioClip.Create("Music", _bufferSize * 2, 2, _frequencyRate, true, PCMReaderCallback);

            _audioSourceComp.priority = 0;
            _audioSourceComp.clip = audioClip;
            _audioSourceComp.loop = true;
            _audioSourceComp.Play();
        }

        private void InitializeDxMusic()
        {
            // Load the VM and initialize all music theme instances
            _vm = _resourceCacheService.TryGetDaedalusVm("MUSIC");
            _vm.GetInstanceSymbols("C_MUSICTHEME").ForEach(v =>
            {
                _themes[v.Name] = _vm.InitInstance<MusicThemeInstance>(v);
            });
        }

        private Timing ToTiming(MusicTransitionType type)
        {
            return type switch
            {
                MusicTransitionType.Measure or MusicTransitionType.Unknown => Timing.Measure,
                MusicTransitionType.Immediate => Timing.Instant,
                MusicTransitionType.Beat => Timing.Beat,
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
            };
        }

        private Embellishment ToEmbellishment(MusicTransitionEffect effect)
        {
            return effect switch
            {
                // None or Unknown needs to be set to End - otherwise normal transitions won't happen in G1 music.
                MusicTransitionEffect.Unknown or MusicTransitionEffect.None => Embellishment.End,
                MusicTransitionEffect.Groove => Embellishment.Groove,
                MusicTransitionEffect.Fill => Embellishment.Fill,
                MusicTransitionEffect.Break => Embellishment.Break,
                MusicTransitionEffect.Intro => Embellishment.Intro,
                MusicTransitionEffect.End => Embellishment.End,
                MusicTransitionEffect.EndAndInto => Embellishment.EndAndIntro,
                _ => throw new ArgumentOutOfRangeException(nameof(effect), effect, null)
            };
        }

        /// <summary>
        /// The player walked through a zone's border: the zone is picked again at once instead of with the next check.
        /// </summary>
        public void MusicZoneExited(GameObject go)
        {
            UpdateZone();
        }

        public void MusicZoneEntered(GameObject go)
        {
            UpdateZone();
        }

        private IZoneMusic FindZone(Vector3 position)
        {
            if (_currentZone != null && IsInside(_currentZone, position))
                return _currentZone;

            IZoneMusic found = null;
            foreach (var (zone, bounds) in _zones)
            {
                if (bounds.Contains(position))
                    found = zone;
            }

            return found;
        }

        private bool IsInside(IZoneMusic zone, Vector3 position)
        {
            foreach (var (candidate, bounds) in _zones)
            {
                if (candidate == zone && bounds.Contains(position))
                    return true;
            }

            return false;
        }

        private void ClearZones()
        {
            _zones.Clear();
            _defaultZone = null;
            _currentZone = null;
            _player = null;
        }

        /// <summary>
        /// A world's music starts on a fresh DirectMusic performance. dmusic crashes natively (DmPerformance_renderPcm on
        /// the audio thread, editor/game gone) once a world theme plays after gamestart.sgt (menu/loading music) on the
        /// same performance - found by BoroBongo, reproduced outside Unity. G2: leaving the pirate camp crashed the
        /// editor.
        /// </summary>
        private void ResetPerformance()
        {
            if (_source != MusicSource.DirectMusic)
                return;

            if (_dxPerformance == null)
                return;

            _retiredPerformance = _dxPerformance;
            _dxPerformance = Performance.Create(_frequencyRate);
            _currentTheme = null;
            Logger.Log("[Music] Fresh DirectMusic performance for the world's music", LogCat.Audio);
        }

        // Some mod compositions (e.g. Gothic II New Balance's EGE_DAY_Std.sgt) embed an automatic
        // segue to another segment (observed: "Endgegner") that dmusic triggers internally mid-render,
        // entirely inside native code we never see or get to pre-validate via TryGetSegment. If that
        // segment's referenced instruments/patches are incomplete, it hits the same native double-free
        // as a directly-requested broken segment (see ResourceCacheService.TryGetSegment), but this
        // time as a raw AccessViolationException with zero managed frames in between. Ordinarily that's
        // an unrecoverable Corrupted State Exception .NET won't let a try/catch see at all; ONLY the
        // Mono runtime backing the Editor/Player may behave differently, hence trying anyway.
        [HandleProcessCorruptedStateExceptions]
        private void PCMReaderCallback(float[] data)
        {
            // Once RenderPcm has faulted, _dxPerformance's native internals are potentially corrupted —
            // calling into it again next buffer (which this callback would otherwise do, regardless of
            // audio volume) risks repeating the crash. Stop touching it entirely, permanently, for the
            // rest of this session; silence is a fine trade-off for "the game keeps running".
            if (_isMusicRenderingDisabled)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            var source = _source;
            if (source != MusicSource.DirectMusic)
            {
                try
                {
                    _oggPlayer.Render(data);
                }
                catch (Exception e)
                {
                    _isMusicRenderingDisabled = true;
                    Array.Clear(data, 0, data.Length);
                    var tag = source == MusicSource.KmLib ? "[KmMusic]" : "[Music]";
                    Logger.LogError($"{tag} OGG rendering failed ({e.Message}) - music off for this session.",
                        LogCat.Audio);
                }
                return;
            }

            try
            {
                // Without a running segment nothing is written: the last buffer droned on and on.
                Array.Clear(data, 0, data.Length);
                _dxPerformance.RenderPcm(data, true);
            }
            catch (Exception e)
            {
                _isMusicRenderingDisabled = true;
                Logger.LogError($"RenderPcm threw ({e.GetType().Name}: {e.Message}). Music is disabled for the " +
                                "rest of this session.", LogCat.Audio);
                Array.Clear(data, 0, data.Length);
            }
        }

        /// <param name="time">The time of day now - the world's first theme matches it, not the last world's.</param>
        public void OnWorldLoaded(MusicTagsTime time)
        {
            ClearZones();
            ResetPerformance();
            _worldCount++;
            TimeTag = time;
            // A fight of the world before is over.
            ModeTag = MusicTagsMode.Standard;

            foreach (var container in _multiTypeCacheService.VobCache)
            {
                if (container?.Vob is not IZoneMusic zone)
                    continue;

                if (zone is ZoneMusicDefault)
                {
                    _defaultZone = zone;
                    continue;
                }

                var bounds = new Bounds(zone.BoundingBox.Min.ToUnityVector(), Vector3.zero);
                bounds.Encapsulate(zone.BoundingBox.Max.ToUnityVector());
                _zones.Add((zone, bounds));
            }

            _player = GameObject.FindWithTag(Constants.PlayerTag)?.transform;
            _currentZone = _player != null ? FindZone(_player.position) : null;
            Logger.Log($"[Music] World start: {_zones.Count} zones, default '{_defaultZone?.Name ?? "-"}', player " +
                       $"{(_player != null ? "found" : "not found yet")}, zone '{_currentZone?.Name ?? "-"}'",
                LogCat.Audio);
            RaiseZoneChanged();
            Play();
        }
    }
}

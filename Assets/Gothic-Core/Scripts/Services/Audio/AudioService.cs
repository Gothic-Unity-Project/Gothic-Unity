using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gothic.Core.Const;
using Gothic.Core.Domain.Audio;
using Gothic.Core.Logging;
using Gothic.Core.Models.Audio;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Audio;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.World;
using Gothic.Core.Extensions;
using JetBrains.Annotations;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.Audio;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;
using Object = UnityEngine.Object;

namespace Gothic.Core.Manager
{
    public class AudioService
    {
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;
        [Inject] private readonly GameTimeService _gameTimeService;
        [Inject] private readonly GroundSoundService _groundSoundService;
        [Inject] private readonly ContextSoundRangeService _contextSoundRangeService;

        // #503: the last music situation, logged when it changes.
        private MusicDomain.MusicTagsMode _lastMusicMode;
        private MusicDomain.MusicTagsTime _lastMusicTime;

        public const string NoSoundName = "nosound.wav";
        // Meters between the hero and his attacker up to which the threat/fight music plays.
        private const float _maxFightMusicDistance = 20f;

        private readonly MusicDomain _musicDomain = new MusicDomain().Inject();

        // Like the engine, day music plays from 4:00 to 21:00.
        private static readonly TimeSpan _musicDayStart = TimeSpan.FromHours(4);
        private static readonly TimeSpan _musicDayEnd = TimeSpan.FromHours(21);

        private readonly SoundDomain _soundDomain = new SoundDomain().Inject();

        private AudioSource _scriptSoundSource;
        // Sound names without a C_SFX_DEF, warned about once each (animations ask for them on every frame crossed).
        private readonly HashSet<string> _missingSfxNames = new(StringComparer.OrdinalIgnoreCase);

        // Resources/AudioMixer.mixer: its SoundEffects group gets every sound effect source, the options' sound effects
        // slider (Gothic.ini soundVolume) sets the group's exposed volume.
        private const string _mixerResourcePath = "AudioMixer";
        private const string _soundEffectsGroupName = "SoundEffects";
        private const string _soundEffectsVolumeParameter = "SoundEffectsVolume";
        // The slider at 0 is silent: -80 dB, the mixer's bottom (log10(0) has none).
        private const float _minSoundVolume = 0.0001f;
        private AudioMixer _mixer;
        private AudioMixerGroup _soundEffectsGroup;
        private bool _isMixerLoaded;

        public SoundEffectInstance InvOpen => _vmCacheService.TryGetSfxData("INV_OPEN").GetFirstSound();
        public SoundEffectInstance InvClose => _vmCacheService.TryGetSfxData("INV_CLOSE").GetFirstSound();

        public AudioService()
        {
            GlobalEventDispatcher.GothicInisInitialized.AddListener(ApplySoundVolume);
            GlobalEventDispatcher.PlayerPrefUpdated.AddListener(OnSoundOptionUpdated);
        }

        //
        // Music
        //

        public void SetBackgroundMusic(AudioSource audioSource, AudioReverbFilter reverbFilter)
        {
            _musicDomain.SetBackgroundMusic(audioSource, reverbFilter);
        }

        public void InitMusic()
        {
            // Skipping Init() leaves _themes empty, so every Play*/Zone* call below safely no-ops and
            // dmusic's native engine is never touched (see GothicModIniConfig.UnitySkipMusicPlayback).
            if (!_configService.GothicMod.UnitySkipMusicPlayback)
                _musicDomain.Init();

            GlobalEventDispatcher.MainMenuSceneLoaded.AddListener(OnMainMenuLoaded);
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(OnLoadingSceneLoaded);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(OnWorldLoaded);
            GlobalEventDispatcher.LoadGameStart.AddListener(_musicDomain.OnGameStart);

            GlobalEventDispatcher.MusicZoneEntered.AddListener(_musicDomain.MusicZoneEntered);
            GlobalEventDispatcher.MusicZoneExited.AddListener(_musicDomain.MusicZoneExited);
            
            GlobalEventDispatcher.PlayerPrefUpdated.AddListener((key, _) =>
            {
                if (key == "musicVolume" || key == "musicEnabled")
                {
                    _musicDomain.UpdateMusicValuesFromIni();
                }
            });
        }

        /// <summary>
        /// Like the engine (OpenGothic WorldSound::tickSoundZone), checked every few seconds (BackgroundMusic): night
        /// themes at night, and while an NPC attacks the hero the fight theme - the threat theme as long as he has no
        /// weapon drawn. Ends with the fight.
        /// </summary>
        public void UpdateMusicSituation()
        {
            var hero = _gameStateService.GothicVm.GetHeroContainer();
            if (hero?.Vob == null || hero.Props == null)
                return;

            var timeTag = GetMusicTime();
            var modeTag = MusicDomain.MusicTagsMode.Standard;
            if (hero.Props.IsDead || IsHeroAttacked(hero))
                modeTag = hero.Vob.FightMode == (int)VmGothicEnums.WeaponState.NoWeapon
                    ? MusicDomain.MusicTagsMode.Thrill
                    : MusicDomain.MusicTagsMode.Fight;

            // #503: which situation the music follows - logged when it changes.
            if (modeTag != _lastMusicMode || timeTag != _lastMusicTime)
            {
                Logger.Log($"[Music] {timeTag} {modeTag} (hero weapon state {hero.Vob.FightMode}, " +
                           $"dead {hero.Props.IsDead})", LogCat.Audio);
                _lastMusicMode = modeTag;
                _lastMusicTime = timeTag;
            }

            // Picks the zone too: a new zone and a new situation switch the theme once.
            _musicDomain.SetSituation(timeTag, modeTag);
        }

        private void OnWorldLoaded()
        {
            _musicDomain.OnWorldLoaded(GetMusicTime());
        }

        private MusicDomain.MusicTagsTime GetMusicTime()
        {
            var time = _gameTimeService.GetCurrentTime();
            return time >= _musicDayStart && time <= _musicDayEnd
                ? MusicDomain.MusicTagsTime.Day
                : MusicDomain.MusicTagsTime.Night;
        }

        /// <summary>
        /// The engine's check (OpenGothic WorldObjects::isTargetedBy): an NPC has the hero as its target, a weapon drawn
        /// and is in its attack state. Only awake NPCs count, like the engine's near ones (AiNormal): a culled attacker
        /// keeps ZS_ATTACK and its target until it wakes up again, and the fight music never ended after running away
        /// (#503).
        /// </summary>
        private bool IsHeroAttacked(NpcContainer hero)
        {
            foreach (var npc in _npcMeshCullingService.AwakeNpcs)
            {
                if (npc == hero || npc.Props?.TargetNpc == null ||
                    npc.Props.TargetNpc.Index != hero.Instance.Index || !npc.IsInAttackState())
                    continue;

                // Shaken off: he still runs after the hero somewhere back there (a horde of zombies did for minutes).
                if (npc.Go == null || hero.Go == null || (npc.Go.transform.position - hero.Go.transform.position)
                    .sqrMagnitude > _maxFightMusicDistance * _maxFightMusicDistance)
                    continue;

                return true;
            }

            return false;
        }

        public void PlayMusic(string musicInstanceName)
        {
            _musicDomain.Play(musicInstanceName);
        }

        public void PlayScriptMusic(string fileName, bool isInstant)
        {
            _musicDomain.PlayScriptTrack(fileName, isInstant);
        }

        public void SetScriptMusicVolume(float volume)
        {
            _musicDomain.SetScriptMusicVolume(volume);
        }

        /// <param name="trackName">A MUSICTRACK instance of The Chronicles Of Myrtana (KmLib music).</param>
        public void OverrideKmMusicTrack(string trackName)
        {
            _musicDomain.OverrideKmTrack(trackName);
        }

        public void DisableKmMusicTrackOverride()
        {
            _musicDomain.DisableKmTrackOverride();
        }

        public (int Zone, int Situation) GetScriptMusicState()
        {
            return _musicDomain.GetScriptMusicState();
        }

        private void OnMainMenuLoaded()
        {
            PlayMusic("SYS_MENU");
        }

        private void OnLoadingSceneLoaded()
        {
            PlayMusic("SYS_LOADING");
        }


        //
        // Sound
        //

        public void SetScriptSoundSource(AudioSource audioSource)
        {
            _scriptSoundSource = audioSource;
        }

        /// <summary>
        /// The mixer group every sound effect source plays through (prefab sources are routed in the prefab): the
        /// options' sound effects slider turns it up and down. A source's own volume stays Gothic's of the sound
        /// (C_SFX_DEF vol, a VOB's volume). Voices and music aren't in it. Null if the mixer is missing.
        /// </summary>
        [CanBeNull]
        public AudioMixerGroup SoundEffectsGroup
        {
            get
            {
                LoadMixer();
                return _soundEffectsGroup;
            }
        }

        /// <summary>
        /// Adds an AudioSource for sound effects to the GameObject, routed to SoundEffectsGroup.
        /// </summary>
        public AudioSource AddSfxSource(GameObject go)
        {
            var source = go.AddComponent<AudioSource>();
            source.outputAudioMixerGroup = SoundEffectsGroup;
            return source;
        }

        /// <summary>
        /// Like AudioSource.PlayClipAtPoint() (a 3D one-shot on a temporary GameObject), through SoundEffectsGroup.
        /// </summary>
        public void PlaySfxAtPoint(AudioClip clip, Vector3 position, float volume = 1f)
        {
            if (clip == null)
                return;

            var go = new GameObject("One shot audio");
            go.transform.position = position;
            var source = AddSfxSource(go);
            source.clip = clip;
            source.spatialBlend = 1f;
            source.volume = volume;
            source.Play();
            Object.Destroy(go, clip.length * (Time.timeScale < 0.01f ? 0.01f : Time.timeScale));
        }

        private void LoadMixer()
        {
            if (_isMixerLoaded)
                return;

            _isMixerLoaded = true;
            _mixer = Resources.Load<AudioMixer>(_mixerResourcePath);
            var groups = _mixer != null ? _mixer.FindMatchingGroups(_soundEffectsGroupName) : null;
            _soundEffectsGroup = groups is { Length: > 0 } ? groups[0] : null;
            if (_soundEffectsGroup == null)
                Logger.LogError($"[SoundVolume] Resources/{_mixerResourcePath} or its {_soundEffectsGroupName} group " +
                                "is missing: sound effects play without the sound effects slider.", LogCat.Audio);
        }

        private void OnSoundOptionUpdated(string key, object value)
        {
            if (key == Constants.IniNames.SoundVolume)
                ApplySoundVolume();
        }

        /// <summary>
        /// Sets the SoundEffects group's volume from Gothic.ini [SOUND] soundVolume (0..1, the options' slider): 1 is
        /// Gothic's own volume of each sound (0 dB) like the engine's default, 0 is silent.
        /// </summary>
        private void ApplySoundVolume()
        {
            LoadMixer();
            if (_mixer == null)
                return;

            var volume = Mathf.Clamp01(_configService.GetGothicOption(Constants.IniNames.SoundVolume,
                Constants.IniNames.SoundVolumeDefaultValue));
            var decibel = 20f * Mathf.Log10(Mathf.Max(volume, _minSoundVolume));
            _mixer.SetFloat(_soundEffectsVolumeParameter, decibel);
            Logger.Log($"[SoundVolume] Sound effects slider {volume:0.##} (Gothic.ini soundVolume): {decibel:0.#} dB.",
                LogCat.Audio);
        }

        /// <summary>
        /// Decides what an animation sound event plays with. A step (*eventSFXGrnd, name with
        /// GroundSoundDomain.GroundEventPrefix) takes its sound from the ground below stepOrigin (RUN_EARTH, RUN_STONE)
        /// and is silent if the player turned footsteps off (Gothic.ini footstepSounds). Any other sound brings
        /// Gothic's volume and Gothic's range (R:, in meters) - unless the game version module changes the range
        /// (ContextSoundRangeService). Clip is null if there is nothing to play.
        /// </summary>
        /// <param name="npcInstanceIndex">Daedalus instance index of the NPC playing the sound, -1 if none (a mob).
        /// </param>
        public AnimationSfx GetAnimationSfx(int npcInstanceIndex, string sfxName, float gothicRangeMeters,
            Vector3 stepOrigin)
        {
            if (sfxName.StartsWith(GroundSoundDomain.GroundEventPrefix, StringComparison.Ordinal))
            {
                if (!_groundSoundService.IsEnabled)
                    return default;

                var stepName = _groundSoundService.GetSoundName(
                    sfxName.Substring(GroundSoundDomain.GroundEventPrefix.Length), stepOrigin);
                var stepClip = GetRandomSoundClip(stepName, out var stepVolume);
                return new AnimationSfx(stepClip, stepVolume, gothicRangeMeters, true);
            }

            var clip = GetRandomSoundClip(sfxName, out var volume);
            var rangeMeters = _contextSoundRangeService.GetRangeMeters(npcInstanceIndex, sfxName, gothicRangeMeters);
            return new AnimationSfx(clip, volume, rangeMeters, false);
        }

        /// <summary>
        /// Non-positional sound, e.g. Daedalus Snd_Play("LogEntry").
        /// </summary>
        public void PlaySound2D(string soundName)
        {
            if (_scriptSoundSource == null)
                return;

            var clip = GetRandomSoundClip(soundName);
            if (clip != null)
                _scriptSoundSource.PlayOneShot(clip);
        }

        /// <summary>
        /// A sound at a place in the world with Gothic's volume, e.g. Daedalus Snd_Play3D(npc, "Geldbeutel").
        /// </summary>
        public void PlaySound3D(string soundName, Vector3 position)
        {
            var clip = GetRandomSoundClip(soundName, out var volume);
            if (clip == null)
            {
                Logger.LogWarningOnce($"Sound3D.{soundName}", $"[Audio] 3D sound '{soundName}' not found - not " +
                                      "played. Logged once.", LogCat.Audio);
                return;
            }
            PlaySfxAtPoint(clip, position, volume);
        }

        /// <summary>
        /// Ends all PlaySound2D() sounds, e.g. the speech of a skipped intro.
        /// </summary>
        public void StopSounds2D()
        {
            if (_scriptSoundSource != null)
                _scriptSoundSource.Stop();
        }

        [CanBeNull]
        public AudioClip CreateAudioClip(SoundEffectInstance soundEffectInstance)
        {
            return CreateSfxAudioClip(soundEffectInstance.File);
        }

        /// <summary>
        /// The file of a sound effect instance (C_SFX) - from _WORK/DATA/SOUND/SFX first like the engine (a speech file
        /// with the same name doesn't win).
        /// </summary>
        [CanBeNull]
        public AudioClip CreateSfxAudioClip(string fileName)
        {
            return _soundDomain.CreateAudioClip(fileName, _sfxFolder);
        }

        /// <summary>
        /// Like CreateSfxAudioClip(), but decodes on a worker thread (see SoundDomain.CreateAudioClipAsync()).
        /// </summary>
        public Task<AudioClip> CreateSfxAudioClipAsync(string fileName)
        {
            return _soundDomain.CreateAudioClipAsync(fileName, _sfxFolder);
        }

        private const string _sfxFolder = "SFX";

        /// <summary>
        /// Create AudioClip from a file inside .vdf containers.
        /// Usage: ToAudioClip("fileName"):
        /// </summary>
        [CanBeNull]
        public AudioClip CreateAudioClip(string fileName)
        {
            return _soundDomain.CreateAudioClip(fileName);
        }

        /// <summary>
        /// Like CreateAudioClip(), but decodes on a worker thread (see SoundDomain.CreateAudioClipAsync()).
        /// The result is null if the file is missing or broken.
        /// </summary>
        public Task<AudioClip> CreateAudioClipAsync(string fileName)
        {
            return _soundDomain.CreateAudioClipAsync(fileName);
        }
        
        /// <summary>
        /// Hint: If you want to fetch sounds randomly, do not cache them on e.g., MonoBehavior, but fetch them each time you want to run it.
        ///       This method caches the AudioClips itself automatically. No performance penalty when re-running this method.
        /// </summary>
        public AudioClip GetRandomSoundClip(string soundName)
        {
            return GetRandomSoundClip(soundName, out _);
        }

        /// <summary>
        /// Like GetRandomSoundClip(), with Gothic's volume of the picked sound (its C_SFX_DEF vol as 0..1 - a random
        /// variant _A1, _A2 has its own, Forge_Sharpen is quiet). A .wav file name has none: 1.
        /// </summary>
        public AudioClip GetRandomSoundClip(string soundName, out float volume)
        {
            AudioClip clip;
            volume = 1f;

            if (soundName.EqualsIgnoreCase(NoSoundName))
            {
                //instead of decoding nosound.wav which might be decoded incorrectly, just return null
                return null;
            }

            // Bugfix - Normally the data is to get C_SFX_DEF entries from VM. But sometimes there might be the real .wav file stored.
            if (soundName.EndsWithIgnoreCase(".wav"))
            {
                clip = CreateAudioClip(soundName);
            }
            else
            {
                var sfxContainer = _vmCacheService.TryGetSfxData(soundName);

                if (sfxContainer == null)
                    return null;

                // A name without C_SFX_DEF has no sound at all.
                if (sfxContainer.GetFirstSound() == null)
                {
                    WarnMissingSfxOnce(soundName);
                    return null;
                }

                // Instead of decoding nosound.wav which might be decoded incorrectly, just return null.
                if (sfxContainer.GetFirstSound()!.File.EqualsIgnoreCase(NoSoundName))
                    return null;

                clip = CreateAudioClip(sfxContainer.GetRandomSound(out volume));
            }

            return clip;
        }

        private void WarnMissingSfxOnce(string soundName)
        {
            if (_missingSfxNames.Add(soundName))
                Logger.LogWarning($"[Sfx] No sound effect {soundName} (C_SFX_DEF missing) - it stays silent.",
                    LogCat.Audio);
        }
    }
}

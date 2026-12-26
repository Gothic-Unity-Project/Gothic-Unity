using System.Linq;
using Gothic.Core.Adapters.Animations.Morph;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Npc;
using Gothic.Core.Extensions;
using Reflex.Attributes;
using ZenKit;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;
using Random = UnityEngine.Random;
using LogCat = Gothic.Core.Logging.LogCat;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class Output : AbstractAnimationAction
    {
        // Meters a line carries beyond the speaker's body (3 x the former 5 m dialog radius).
        private const float _voiceRange = 15f;

        [Inject] private readonly DialogService _dialogService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly Gothic.Core.Services.Config.ConfigService _configService;

        protected virtual string OutputName => Action.String0;

        private bool _isHeroSpeaking => Action.Int0 == 0;

        protected DialogService DialogService => _dialogService;

        // The line is heard but its subtitle isn't shown (OutputSvm: ambient smalltalk while the hero is in a scene).
        protected bool IsSubtitleHidden;

        /// <summary>
        /// The hero says it - his lines play on the NPC he talks to.
        /// </summary>
        public bool IsHeroSpeaking => _isHeroSpeaking;
        protected float _audioPlaySeconds;

        private string _randomDialogAnimationName;

        private static bool _hasLoggedMissingSubtitles;


        public Output(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        { }

        public override void Start()
        {
            _dialogService.Trialogue.OnLineStarted(NpcContainer, _isHeroSpeaking);

            if (_dialogService.SkipNextOutput)
            {
                _dialogService.SkipNextOutput = false;

                // If - for any reason - the first dialog entry after selecting dialog entry, then we don't skip it.
                if (_isHeroSpeaking)
                {
                    IsFinishedFlag = true;
                    return;
                }
            }

            var audioClip = _audioService.CreateAudioClip(OutputName);
            // No OU.BIN/CSL found at boot (e.g. a mod without them, see BootstrapDomain.LoadSubtitles).
            var cutsceneLibrary = _gameStateService.Dialogs.CutsceneLibrary;
            if (cutsceneLibrary == null && !_hasLoggedMissingSubtitles)
            {
                Logger.LogWarning("No cutscene library loaded. Dialogs play without subtitles.", LogCat.Dialog);
                _hasLoggedMissingSubtitles = true;
            }
            // FIXME - CutsceneLibrary.Blocks is uncached and will re-read all elements each time we call it! Cache and reuse!
            var block = cutsceneLibrary?.GetBlock(OutputName);
            // ZenKit gives a neighbour for a name that isn't there: a bloodfly (SVM_0_DieEnemy) said a citizen's line.
            if (block != null && !block.Name.EqualsIgnoreCase(OutputName))
                block = null;

            if (audioClip == null)
                Logger.LogWarning($"AudioClip >{OutputName}< not found. Using text-length fallback.", LogCat.Dialog);
            _audioPlaySeconds = Gothic.Core.Domain.Dialog.DialogLineDomain.GetSeconds(audioClip, block?.Message.Text);
            Logger.Log($"[Dialog] {(_isHeroSpeaking ? "hero" : NpcInstance.GetName(ZenKit.Daedalus.NpcNameSlot.Slot0))} says '{OutputName}' " +
                       $"({(audioClip != null ? "audio" : "no audio")}, {_audioPlaySeconds:F1} s)", LogCat.Dialog);
            GlobalEventDispatcher.NpcLineStarted.Invoke(NpcContainer, OutputName, _isHeroSpeaking);

            // Hero
            if (_isHeroSpeaking)
            {
                if (audioClip != null)
                    _npcService.GetHeroGameObject().GetComponent<AudioSource>().PlayOneShot(audioClip);

                PrintDialog(block);

                // He is spoken to by the hero: looks at him again after the script turned him to others.
                if (PrefabProps.AnimationHeadHandler != null)
                    PrefabProps.AnimationHeadHandler.ChangeDialogLookAt(
                        _npcService.GetHeroContainer().PrefabProps.Head);

                // His body is only seen by a cutscene camera.
                GlobalEventDispatcher.HeroAnimationRequested.Invoke(GetRandomGesture());
                GlobalEventDispatcher.HeroLineStarted.Invoke(_audioPlaySeconds);
            }
            // NPC
            else
            {
                // Overlay SVMs (Bool0=true) fire over existing animations — skip gesture and head morph.
                if (!Action.Bool0)
                {
                    _randomDialogAnimationName = GetRandomGesture();
                    PrefabProps.AnimationSystem.PlayAnimation(_randomDialogAnimationName);
                    PrefabProps.AnimationSystem.PlayHeadAnimation(HeadMorph.HeadMorphType.Viseme);
                }

                if (audioClip != null)
                    GetVoiceSource().PlayOneShot(audioClip);

                PrintDialog(block);
            }
        }

        /// <summary>
        /// Dialog lines get their own AudioSource next to NpcSound. NpcSound's
        /// maxDistance follows the last animation sound (AnimationSystem: a dragon's breath) - his lines were inaudible
        /// meters away, where his big head is. Full volume within the body, audible as far as the dialog reaches.
        /// </summary>
        private AudioSource GetVoiceSource()
        {
            return GetVoiceSource(NpcContainer);
        }

        /// <summary>
        /// The NPC's own source for dialog lines (also the co-op spectator's copy of the host's lines).
        /// </summary>
        public static AudioSource GetVoiceSource(NpcContainer npcContainer)
        {
            var npcSound = npcContainer.PrefabProps?.NpcSound;
            if (npcSound == null)
                return npcSound;

            const string voiceName = "_DialogVoice";
            var voiceTransform = npcSound.transform.Find(voiceName);
            AudioSource voice;
            if (voiceTransform == null)
            {
                var voiceGo = new GameObject(voiceName);
                voiceGo.transform.SetParent(npcSound.transform, false);
                voice = voiceGo.AddComponent<AudioSource>();
                // No mixer group: NpcSound plays through the sound effects group, a voice mustn't follow that slider.
                voice.outputAudioMixerGroup = null;
                voice.spatialBlend = npcSound.spatialBlend;
                voice.volume = npcSound.volume;
                voice.priority = npcSound.priority;
                voice.dopplerLevel = 0f;
                voice.rolloffMode = AudioRolloffMode.Linear;
                voice.playOnAwake = false;
            }
            else
            {
                voice = voiceTransform.GetComponent<AudioSource>();
            }

            var bodyRadius = Gothic.Core.Domain.Npc.NpcBodySize.GetRadius(npcContainer);
            voice.minDistance = bodyRadius;
            voice.maxDistance = bodyRadius + _voiceRange;
            return voice;
        }

        private void PrintDialog(ICutsceneBlock block)
        {
            if (IsSubtitleHidden)
                return;
            if (block == null)
            {
                Logger.LogWarning($"Dialog block '{OutputName}' not found in CutsceneLibrary.", LogCat.Dialog);
                return;
            }

            var text = block.Message.Text;
            if (_isHeroSpeaking)
                _npcService.GetHeroContainer().PrefabProps.NpcSubtitles.ShowSubtitles(text);
            else
                PrefabProps.NpcSubtitles.ShowSubtitles(text);
        }

        private string GetRandomGesture()
        {
            return $"{DaedalusConst.DialogGesturePrefix}{Random.Range(1, GetDialogGestureCount() + 1):00}";
        }

        /// <summary>
        /// Gothic1 and Gothic 2 have different amount of Gestures. As we cached all animation names, we iterate through them once and return its number.
        /// </summary>
        private int GetDialogGestureCount()
        {
            if (_gameStateService.Dialogs.GestureCount == 0)
            {
                // FIXME - We might need to check overlayMds and baseMds
                // FIXME - We might need to save amount of gestures based on mds names (if they differ for e.g. humans and orcs)
                var mds = _resourceCacheService.TryGetModelScript(Props.MdsNameBase);
                if (mds == null)
                {
                    Logger.LogError($"{Props.MdsNameBase}.mds failed to load or parse. Dialog gestures are " +
                                    "unavailable.",
                        LogCat.Dialog);
                    return 0;
                }

                _gameStateService.Dialogs.GestureCount = mds.Animations
                    .Count(anim => anim.Name.StartsWithIgnoreCase(DaedalusConst.DialogGesturePrefix));
            }

            return _gameStateService.Dialogs.GestureCount;
        }

        // Used by OutputSvm for hero greeting: audio plays fire-and-forget, subtitles auto-hide after clip ends.
        protected void StartHeroFireAndForget()
        {
            _npcService.GetHeroContainer().PrefabProps.NpcSubtitles.ScheduleHide(_audioPlaySeconds);
            IsFinishedFlag = true;
        }

        public override void StopImmediately()
        {
            _audioPlaySeconds = 0f;

            if (_isHeroSpeaking)
            {
                _npcService.GetHeroGameObject().GetComponent<AudioSource>().Stop();
                _npcService.GetHeroContainer().PrefabProps.NpcSubtitles?.HideSubtitles();
                GlobalEventDispatcher.HeroLineEnded.Invoke();
            }
            // NPC
            else
            {
                PrefabProps.NpcSound.Stop();
                // The line itself plays on the voice source.
                PrefabProps.NpcSound.transform.Find("_DialogVoice")?.GetComponent<AudioSource>()?.Stop();
                // Killed/knocked out while talking - the line stopped, so does its subtitle.
                PrefabProps.NpcSubtitles?.HideSubtitles();
                StopGestureAndMouth();
            }
        }

        public override bool HasEnded => IsFinishedFlag || _audioPlaySeconds <= 0f;
        /// <summary>
        /// Both ends of an NPC's line, finished or cut off: the mouth (VISEME) moves until it is stopped.
        /// </summary>
        private void StopGestureAndMouth()
        {
            if (_randomDialogAnimationName == null)
                return;

            PrefabProps.AnimationSystem.StopAnimation(_randomDialogAnimationName);
            PrefabProps.AnimationSystem.StopHeadAnimation(HeadMorph.HeadMorphType.Viseme);
        }

        public override bool IsFinished()
        {
            if (IsFinishedFlag) return true;

            _audioPlaySeconds -= Time.deltaTime;

            if (_audioPlaySeconds <= 0f)
            {
                // Hero
                if (_isHeroSpeaking)
                {
                    _npcService.GetHeroContainer().PrefabProps.NpcSubtitles.HideSubtitles();
                    GlobalEventDispatcher.HeroLineEnded.Invoke();
                }
                // NPC
                else
                {
                    StopGestureAndMouth();
                    PrefabProps.NpcSubtitles.HideSubtitles();
                }

                // Asked again every frame until the next action starts - the line ends only once.
                IsFinishedFlag = true;
                return true;
            }

            return false;
        }
    }
}

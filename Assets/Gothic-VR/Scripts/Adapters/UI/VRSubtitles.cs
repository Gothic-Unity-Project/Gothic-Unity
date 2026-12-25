using Gothic.Core.Adapters.Npc;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.UI;
using Gothic.Core;
using Gothic.VR.Services;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.UI
{
    /// <summary>
    /// Multiple subtitles can be shown at once.
    /// e.g. NPCs do ambient talks and Hero is talking to another NPC in parallel.
    /// We therefore attach this component to each NPC prefab separately.
    /// While the view is at a cutscene camera, or the hero talks to himself, nothing is drawn here: the line is in front of it (VrCutsceneSubtitles).
    /// </summary>
    public class VRSubtitles : BasePlayerBehaviour, INpcSubtitles
    {
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly FontService _fontService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly DialogService _dialogService;

        // Hero has different behaviour for NpcInstance handling within Awake() function.
        [SerializeField] private bool _isHero;

        [SerializeField] private TMP_Text _dialogNpcNameText;
        [SerializeField] private TMP_Text _dialogText;

        [SerializeField] private VRUiOnTop _onTop;

        // Fallback if nobody hides a line (its NPC died, the queue was cleared): long texts get a bit longer.
        private const float _maxVisibleSeconds = 10f;
        private const float _maxVisibleSecondsPerChar = 0.1f;

        private Vector3 _baseScale;
        private Canvas _canvas;
        // Whose line is shown right now, null without one.
        private NpcContainer _speaker;
        private string _ownName;
        private bool _isShowingOtherLine;

        protected override void Awake()
        {
            gameObject.SetActive(false); // The whole subtitle topic will be enabled later during gameplay.
            _baseScale = transform.localScale;
            _canvas = GetComponentInChildren<Canvas>(true);
            _dialogNpcNameText.spriteAsset = _fontService.HighlightSpriteAsset;

            if (_isHero)
            {
                // If it's our hero, then we have no LazyLoading component and also no NpcInstance when game boots.
                // We will set these values later when calling CacheHero().
            }
            // NPC
            else
            {
                base.Awake(); // Load NpcInstance from NpcLoader2.
                _dialogNpcNameText.text = NpcInstance.GetName(NpcNameSlot.Slot0);
                NpcData.PrefabProps.NpcSubtitles = this;
            }
        }

        public void ShowSubtitles(string text)
        {
            if (!_configService.Gothic.IniSubtitles)
                return;

            CancelInvoke(nameof(HideSubtitles));
            // The scripts can rename an NPC (C_NPC.name) in the middle of a dialog, e.g. once he introduced himself.
            if (!_isHero && !_isShowingOtherLine)
                RefreshName();
            gameObject.SetActive(true);
            transform.localScale = _baseScale * VRConstants.GetTextScale(
                _configService.Gothic.GetInt(VRConstants.IniNames.TextSize, VRConstants.TextSizeDefaultValue));
            _dialogText.text = text;
            Invoke(nameof(HideSubtitles), Mathf.Max(_maxVisibleSeconds, text.Length * _maxVisibleSecondsPerChar));

            _onTop.Apply();

            UpdateCanvas();
            _speaker = _isHero ? _npcService.GetHeroContainer() : NpcData;
            GlobalEventDispatcher.SubtitlesShown.Invoke(_speaker, text);
        }

        private void RefreshName()
        {
            var name = NpcInstance.GetName(NpcNameSlot.Slot0);
            if (name == _dialogNpcNameText.text)
                return;

            Logger.Log($"[Dialog] The scripts renamed '{_dialogNpcNameText.text}' to '{name}'.", LogCat.Dialog);
            _dialogNpcNameText.text = name;
        }

        /// <summary>
        /// Somebody else's line in these subtitles (co-op spectator: the host's lines in his own view), with the speaker's
        /// name. The hero's own name comes back with the next own line.
        /// </summary>
        public void ShowLine(string speakerName, string text)
        {
            _ownName ??= _dialogNpcNameText.text;
            _dialogNpcNameText.text = speakerName ?? "";
            _isShowingOtherLine = true;
            ShowSubtitles(text);
        }

        public void HideSubtitles()
        {
            if (_isShowingOtherLine)
            {
                _dialogNpcNameText.text = _ownName ?? "";
                _isShowingOtherLine = false;
            }
            gameObject.SetActive(false);
            EndLine();
        }

        private void EndLine()
        {
            if (_speaker == null)
                return;

            var speaker = _speaker;
            _speaker = null;
            GlobalEventDispatcher.SubtitlesHidden.Invoke(speaker);
        }

        /// <summary>
        /// Only runs while a line is shown: the view can come or go in the middle of it.
        /// </summary>
        private void LateUpdate()
        {
            UpdateCanvas();
        }

        private void UpdateCanvas()
        {
            if (_canvas != null)
                _canvas.enabled = !_vrPlayerService.IsViewAtCutsceneCamera &&
                                  !(_isHero && _dialogService.IsHeroInMonologue);
        }

        private void OnDestroy()
        {
            EndLine();
        }

        public void ScheduleHide(float delay)
        {
            CancelInvoke(nameof(HideSubtitles));
            Invoke(nameof(HideSubtitles), delay);
        }
    }
}

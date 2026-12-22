using Gothic.Core.Adapters.Npc;
using Gothic.Core.Logging;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.UI;
using Gothic.Core;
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
    /// </summary>
    public class VRSubtitles : BasePlayerBehaviour, INpcSubtitles
    {
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly FontService _fontService;

        // Hero has different behaviour for NpcInstance handling within Awake() function.
        [SerializeField] private bool _isHero;

        [SerializeField] private TMP_Text _dialogNpcNameText;
        [SerializeField] private TMP_Text _dialogText;

        [SerializeField] private VRUiOnTop _onTop;

        // Fallback if nobody hides a line (its NPC died, the queue was cleared): long texts get a bit longer.
        private const float _maxVisibleSeconds = 10f;
        private const float _maxVisibleSecondsPerChar = 0.1f;

        private Vector3 _baseScale;

        protected override void Awake()
        {
            gameObject.SetActive(false); // The whole subtitle topic will be enabled later during gameplay.
            _baseScale = transform.localScale;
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
        }

        private void RefreshName()
        {
            var name = NpcInstance.GetName(NpcNameSlot.Slot0);
            if (name == _dialogNpcNameText.text)
                return;

            Logger.Log($"[Dialog] The scripts renamed '{_dialogNpcNameText.text}' to '{name}'.", LogCat.Dialog);
            _dialogNpcNameText.text = name;
        }

        public void HideSubtitles()
        {
            gameObject.SetActive(false);
        }

        public void ScheduleHide(float delay)
        {
            CancelInvoke(nameof(HideSubtitles));
            Invoke(nameof(HideSubtitles), delay);
        }
    }
}

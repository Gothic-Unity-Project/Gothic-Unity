using Gothic.Services.UI;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Gothic.VR.Services
{
    /// <summary>
    /// Skipping what the player only watches - videos (VRCinema) and cutscene cameras (VrCutsceneView): the same
    /// buttons and the same hint for both.
    /// </summary>
    public class VrSkipService
    {
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly LocalizationService _localizationService;

        // It starts with the press that led here (a dialog option): not skipped by that one.
        private const float _inputDelay = 0.5f;
        private const float _hintAlpha = 0.6f;
        private const float _hintFadeDelay = 0.5f;
        private const float _hintFadeSeconds = 1f;
        // Gothic's font has no square brackets.
        private const string _hintButton = "(Trigger) ";
        private const string _hintFallback = "skip";
        private const string _hintKey = "cinema.skip";

        private static readonly VrHandSide[] _sides = { VrHandSide.Left, VrHandSide.Right };

        /// <summary>
        /// Any trigger or A/X (keyboard Space/Escape) was pressed this frame. startTime: unscaled time when it started.
        /// </summary>
        public bool IsSkipPressed(float startTime)
        {
            if (Time.unscaledTime - startTime < _inputDelay)
                return false;

            var keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.spaceKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame))
                return true;

            foreach (var side in _sides)
            {
                if (_vrInput.GetButton(side, VrButton.Trigger).IsJustActivated ||
                    _vrInput.GetButton(side, VrButton.Primary).IsJustActivated)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The word from the Gothic-UI table - it exists only after the boot.
        /// </summary>
        public string GetHintText()
        {
            var localized = _localizationService.GetText(_hintKey);
            return _hintButton + (string.IsNullOrEmpty(localized) || localized.Contains(_hintKey)
                ? _hintFallback
                : localized);
        }

        /// <summary>
        /// Fades in. Unscaled time, as a video pauses the world.
        /// </summary>
        public Color GetHintColor(float startTime)
        {
            var progress = Mathf.Clamp01((Time.unscaledTime - startTime - _hintFadeDelay) / _hintFadeSeconds);
            return new Color(1f, 1f, 1f, _hintAlpha * progress * progress);
        }
    }
}

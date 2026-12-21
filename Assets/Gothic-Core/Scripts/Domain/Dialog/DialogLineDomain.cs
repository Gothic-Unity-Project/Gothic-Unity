using Gothic.Core.Manager;
using Gothic.Core.Services;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.Core.Domain.Dialog
{
    /// <summary>
    /// One dialog line (AI_Output, SVM): its voice, its subtitle text and how long it lasts. The one place for that
    /// rule - an NPC's Output and the co-op spectator's copy of the host's lines use it.
    /// </summary>
    public class DialogLineDomain
    {
        // A line without voice lasts as long as reading its text takes (characters per second), at least this long.
        private const float _charactersPerSecond = 15f;
        private const float _minSecondsWithoutVoice = 2f;
        // Text length assumed when even the subtitle is missing.
        private const int _defaultTextLength = 30;

        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly GameStateService _gameStateService;

        /// <summary>
        /// clip null: no voice file. text null: no subtitle block (or no cutscene library).
        /// </summary>
        public void GetLine(string lineName, out AudioClip clip, out string text, out float seconds)
        {
            clip = _audioService.CreateAudioClip(lineName);
            text = GetText(lineName);
            seconds = GetSeconds(clip, text);
        }

        public string GetText(string lineName)
        {
            // FIXME - CutsceneLibrary.Blocks is uncached and will re-read all elements each time we call it!
            return _gameStateService.Dialogs.CutsceneLibrary?.GetBlock(lineName)?.Message.Text;
        }

        public static float GetSeconds(AudioClip clip, string text)
        {
            if (clip != null)
                return clip.length;

            return Mathf.Max(_minSecondsWithoutVoice, (text?.Length ?? _defaultTextLength) / _charactersPerSecond);
        }
    }
}

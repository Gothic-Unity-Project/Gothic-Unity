using System;
using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Npc;
using Gothic.VR.Adapters.UI;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using ZenKit.Daedalus;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// The line spoken right now in front of a cutscene camera, with the speaker's name, above the skip hint: the one who
    /// says it can be far away or out of the picture. Owned by VrCutsceneView. The subtitles above the heads (VRSubtitles)
    /// tell which lines there are, also those that started before the view came here.
    /// </summary>
    public class VrCutsceneSubtitles : IDisposable
    {
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcService _npcService;

        // Meters (at the skip hint's distance).
        private const float _width = 3f;
        private const float _gapAboveSkipHint = 0.25f;
        private const float _fontSize = 8f;

        // The last one is the newest.
        private readonly List<(NpcContainer Speaker, string Text)> _lines = new();

        private GameObject _root;
        private TMP_Text _nameText;
        private TMP_Text _lineText;
        private NpcContainer _shownSpeaker;
        private string _shownText;

        public void Initialize()
        {
            GlobalEventDispatcher.SubtitlesShown.AddListener(OnSubtitlesShown);
            GlobalEventDispatcher.SubtitlesHidden.AddListener(OnSubtitlesHidden);
            GlobalEventDispatcher.LoadGameStart.AddListener(OnLoadGameStart);
        }

        public void Dispose()
        {
            GlobalEventDispatcher.SubtitlesShown.RemoveListener(OnSubtitlesShown);
            GlobalEventDispatcher.SubtitlesHidden.RemoveListener(OnSubtitlesHidden);
            GlobalEventDispatcher.LoadGameStart.RemoveListener(OnLoadGameStart);
        }

        private void OnSubtitlesShown(NpcContainer speaker, string text)
        {
            OnSubtitlesHidden(speaker);
            _lines.Add((speaker, text));
        }

        private void OnSubtitlesHidden(NpcContainer speaker)
        {
            for (var i = _lines.Count - 1; i >= 0; i--)
            {
                if (_lines[i].Speaker == speaker)
                    _lines.RemoveAt(i);
            }
        }

        private void OnLoadGameStart()
        {
            _lines.Clear();
            Hide();
        }

        /// <param name="template">The on-top materials.</param>
        public void Show(VRCinema cinema, Transform head, VRUiOnTop template)
        {
            if (_root != null)
                return;

            _root = new GameObject("CutsceneSubtitles");
            _root.transform.SetParent(head, false);
            _lineText = CreateText(cinema, "Line", isHighlighted: false);
            _nameText = CreateText(cinema, "Name", isHighlighted: true);
            // People in the shot stand between the view and the text.
            VRUiOnTop.AddTo(_root, template);
        }

        public void Hide()
        {
            if (_root != null)
                UnityEngine.Object.Destroy(_root);
            _root = null;
            _shownSpeaker = null;
            _shownText = null;
        }

        private TMP_Text CreateText(VRCinema cinema, string name, bool isHighlighted)
        {
            var text = cinema.CreateSkipHint(_root.transform);
            text.gameObject.name = name;
            text.text = string.Empty;
            GothicText.Apply(text, isHighlighted);
            text.color = Color.white;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.horizontalAlignment = HorizontalAlignmentOptions.Center;
            text.verticalAlignment = VerticalAlignmentOptions.Bottom;

            var rect = text.rectTransform;
            var position = rect.localPosition;
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(_width / rect.localScale.x, rect.sizeDelta.y);
            rect.localPosition = new Vector3(0f, position.y + _gapAboveSkipHint, position.z);
            text.gameObject.SetActive(true);
            return text;
        }

        /// <param name="talker">The NPC whose line of the dialog runs, null without one.</param>
        public void Update(NpcContainer talker)
        {
            if (_root == null)
                return;

            NpcContainer speaker = null;
            string line = null;
            for (var i = _lines.Count - 1; i >= 0; i--)
            {
                // Others chatting nearby don't cover the dialog's lines.
                if (_gameStateService.Dialogs.IsInDialog && _lines[i].Speaker != talker &&
                    _lines[i].Speaker != _npcService.GetHeroContainer())
                    continue;

                (speaker, line) = _lines[i];
                break;
            }

            if (speaker == _shownSpeaker && line == _shownText)
                return;

            _shownSpeaker = speaker;
            _shownText = line;
            SetTexts(speaker == null ? string.Empty : speaker.Instance.GetName(NpcNameSlot.Slot0),
                line ?? string.Empty);
        }

        private void SetTexts(string speakerName, string line)
        {
            var fontSize = _fontSize * VRConstants.GetTextScale(
                _configService.Gothic.GetInt(VRConstants.IniNames.TextSize, VRConstants.TextSizeDefaultValue));
            _lineText.fontSize = fontSize;
            _nameText.fontSize = fontSize;
            _lineText.text = line;
            _nameText.text = speakerName;
            if (line.Length == 0)
                return;

            // The line grows upwards from the skip hint, the name is on top of it.
            var lineRect = _lineText.rectTransform;
            var height = _lineText.GetPreferredValues(line, lineRect.sizeDelta.x, 0f).y * lineRect.localScale.y;
            _nameText.rectTransform.localPosition = lineRect.localPosition + Vector3.up * height;
        }
    }
}

using System;
using System.Collections.Generic;
using Gothic.Core.Adapters.UI.Changelog;
using Gothic.Core.Models.Config;
using Gothic.Core.Models.Coop;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ZenKit;

namespace Gothic.Core.Adapters.UI.Menus
{
    /// <summary>
    /// World-space menu of the found game profiles (game + game ini) shown at start when there is more than one.
    /// One column per game (Gothic 1 left, Gothic 2 right) with its title and its profiles below. The layout lives in
    /// the prefab; one entry prefab per profile is created at runtime, the VR laser / flat mouse clicks it. The
    /// "What's new" button shows the Changelog beside the columns: a side wing turned towards the player (the
    /// prefab's ChangelogAnchor rotation), the menu moves left while it's open so both stay in view.
    /// </summary>
    public class GameProfileMenu : MonoBehaviour
    {
        [Tooltip("Created once per found game profile. Its child TMP_Text shows the profile's name.")]
        [SerializeField] private Button _entryPrefab;

        [Tooltip("Gothic 1 column (title + entries). Hidden when no Gothic 1 profile was found.")]
        [SerializeField] private GameObject _gothic1Column;

        [Tooltip("Parent of the Gothic 1 entries; its layout group stacks them.")]
        [SerializeField] private RectTransform _gothic1Entries;

        [Tooltip("Gothic 2 column (title + entries). Hidden when no Gothic 2 profile was found.")]
        [SerializeField] private GameObject _gothic2Column;

        [Tooltip("Parent of the Gothic 2 entries; its layout group stacks them.")]
        [SerializeField] private RectTransform _gothic2Entries;

        [Tooltip("Co-op column (title + entries): the co-op mode buttons and Apply (Docs/coop.md). Hidden without it.")]
        [SerializeField] private GameObject _coopColumn;

        [Tooltip("Parent of the co-op entries; its layout group stacks them.")]
        [SerializeField] private RectTransform _coopEntries;

        [Tooltip("\"What's new\" (changelog.whatsnew): shows or hides the Changelog page.")]
        [SerializeField] private Button _whatsNewButton;

        [Tooltip("Nested, inactive Changelog page beside the columns, toggled by the \"What's new\" button.")]
        [SerializeField] private ChangelogPage _changelogPage;

        [Tooltip("Distance in meters the menu is placed in front of the camera.")]
        [SerializeField] private float _distanceToCamera = 1.2f;

        [Tooltip("Meters the menu moves to the left while the Changelog is open, so columns and Changelog are " +
                 "centered in front of the player.")]
        [SerializeField] private float _changelogShift = 0.3f;

        // The scene's teleport lands a frame or more later (XRI) - the
        // menu was placed in front of the falling camera, below the floor. It follows the camera this long.
        private const float _followCameraSeconds = 0.5f;
        private float _followCameraUntil;

        private Action<GameProfile> _onSelected;
        private bool _isSelected;

        // Co-op mode: picked (pending) and confirmed (applied). Only Apply changes it - a click on a mode alone doesn't
        // connect anything. Every start of the game begins solo.
        private static readonly (CoopRole Role, string Label, bool IsAvailable)[] _coopModes =
        {
            (CoopRole.Off, "Solo", true),
            (CoopRole.Host, "Host", true),
            (CoopRole.Coop, "Co-op (wkrótce)", false),
            (CoopRole.Spectator, "Widz", true)
        };
        private readonly List<(CoopRole Role, string Label, TMP_Text Text)> _coopModeTexts = new();
        private Func<CoopRole, bool> _onCoopApplied;
        private CoopRole _pendingRole = CoopRole.Off;
        private CoopRole _appliedRole = CoopRole.Off;
        private TMP_Text _coopStatusText;

        // Placement in front of the camera without the Changelog shift. The shift is always applied on top of it,
        // so toggling repeatedly never accumulates an offset.
        private Vector3 _basePosition;
        private Quaternion _baseRotation = Quaternion.identity;

        /// <param name="onCoopApplied">The confirmed co-op role (false: it couldn't start). Null: no co-op column.
        /// </param>
        public void Build(IReadOnlyList<GameProfile> profiles, Action<GameProfile> onSelected,
            Func<CoopRole, bool> onCoopApplied = null)
        {
            _onSelected = onSelected;
            GetComponent<Canvas>().worldCamera = Camera.main;

            var hasGothic1 = false;
            var hasGothic2 = false;
            foreach (var profile in profiles)
            {
                var isGothic1 = profile.Version == GameVersion.Gothic1;
                hasGothic1 |= isGothic1;
                hasGothic2 |= !isGothic1;

                var entry = Instantiate(_entryPrefab, isGothic1 ? _gothic1Entries : _gothic2Entries);
                entry.name = $"Profile_{profile.Name}";
                entry.GetComponentInChildren<TMP_Text>().text = profile.Name;
                entry.onClick.AddListener(() => Select(profile));
            }

            _gothic1Column.SetActive(hasGothic1);
            _gothic2Column.SetActive(hasGothic2);
            BuildCoopColumn(onCoopApplied);

            _changelogPage.gameObject.SetActive(false);
            _whatsNewButton.onClick.AddListener(ToggleChangelog);

            PlaceInFrontOfCamera();
            _followCameraUntil = Time.unscaledTime + _followCameraSeconds;
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < _followCameraUntil)
                PlaceInFrontOfCamera();
        }

        /// <summary>
        /// No game is chosen yet: the Changelog is in English and without pictures here (Docs/changelog.md).
        /// </summary>
        private void ToggleChangelog()
        {
            var isOpen = !_changelogPage.gameObject.activeSelf;
            _changelogPage.gameObject.SetActive(isOpen);
            ApplyPlacement();
        }

        private void BuildCoopColumn(Func<CoopRole, bool> onCoopApplied)
        {
            var hasCoop = onCoopApplied != null && _coopColumn != null && _coopEntries != null;
            if (_coopColumn != null)
                _coopColumn.SetActive(hasCoop);
            if (!hasCoop)
                return;

            _onCoopApplied = onCoopApplied;
            foreach (var mode in _coopModes)
            {
                var entry = CreateCoopEntry($"Coop_{mode.Role}", mode.Label);
                entry.interactable = mode.IsAvailable;
                var role = mode.Role;
                entry.onClick.AddListener(() => PickCoopRole(role));
                _coopModeTexts.Add((role, mode.Label, entry.GetComponentInChildren<TMP_Text>()));
            }

            var apply = CreateCoopEntry("Coop_Apply", "Zatwierdź");
            apply.onClick.AddListener(ApplyCoopRole);

            var status = CreateCoopEntry("Coop_Status", "");
            status.interactable = false;
            _coopStatusText = status.GetComponentInChildren<TMP_Text>();
            RefreshCoopTexts();
        }

        private Button CreateCoopEntry(string entryName, string label)
        {
            var entry = Instantiate(_entryPrefab, _coopEntries);
            entry.name = entryName;
            entry.GetComponentInChildren<TMP_Text>().text = label;
            return entry;
        }

        private void PickCoopRole(CoopRole role)
        {
            _pendingRole = role;
            RefreshCoopTexts();
        }

        private void ApplyCoopRole()
        {
            if (_pendingRole == _appliedRole || _onCoopApplied == null)
                return;

            if (_onCoopApplied(_pendingRole))
                _appliedRole = _pendingRole;
            else
                _pendingRole = _appliedRole;
            RefreshCoopTexts();
        }

        private void RefreshCoopTexts()
        {
            foreach (var (role, label, text) in _coopModeTexts)
                text.text = role == _pendingRole ? $"> {label} <" : label;

            var appliedLabel = _coopModes[0].Label;
            foreach (var mode in _coopModes)
            {
                if (mode.Role == _appliedRole)
                    appliedLabel = mode.Label;
            }
            _coopStatusText.text = _pendingRole == _appliedRole
                ? $"Teraz: {appliedLabel}"
                : $"Teraz: {appliedLabel} - zatwierdź";
        }

        private void Select(GameProfile profile)
        {
            // A second click while the game boots would init everything twice.
            if (_isSelected)
                return;

            _isSelected = true;
            gameObject.SetActive(false);
            _onSelected?.Invoke(profile);
        }

        private void PlaceInFrontOfCamera()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                _basePosition = new Vector3(0f, 1.5f, _distanceToCamera);
                _baseRotation = Quaternion.identity;
                ApplyPlacement();
                return;
            }

            var forward = cam.transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude < 0.001f ? Vector3.forward : forward.normalized;

            // A world-space canvas is read along its +Z axis, so it looks away from the camera.
            _baseRotation = Quaternion.LookRotation(forward);
            _basePosition = cam.transform.position + forward * _distanceToCamera;
            ApplyPlacement();
        }

        private void ApplyPlacement()
        {
            var shift = _changelogPage.gameObject.activeSelf ? _changelogShift : 0f;
            transform.SetPositionAndRotation(_basePosition - _baseRotation * Vector3.right * shift, _baseRotation);
        }
    }
}

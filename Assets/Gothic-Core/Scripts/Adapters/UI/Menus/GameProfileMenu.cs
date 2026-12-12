using System;
using System.Collections.Generic;
using Gothic.Core.Adapters.UI.Chronicle;
using Gothic.Core.Models.Config;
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
    /// "What's new" button shows the Chronicle beside the columns: a side wing turned towards the player (the
    /// prefab's ChronicleAnchor rotation), the menu moves left while it's open so both stay in view.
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

        [Tooltip("\"What's new\" (chronicle.whatsnew): shows or hides the Chronicle page.")]
        [SerializeField] private Button _whatsNewButton;

        [Tooltip("Nested, inactive Chronicle page beside the columns, toggled by the \"What's new\" button.")]
        [SerializeField] private ChroniclePage _chroniclePage;

        [Tooltip("Distance in meters the menu is placed in front of the camera.")]
        [SerializeField] private float _distanceToCamera = 1.2f;

        [Tooltip("Meters the menu moves to the left while the Chronicle is open, so columns and Chronicle are " +
                 "centered in front of the player.")]
        [SerializeField] private float _chronicleShift = 0.3f;

        // The scene's teleport lands a frame or more later (XRI) - the
        // menu was placed in front of the falling camera, below the floor. It follows the camera this long.
        private const float _followCameraSeconds = 0.5f;
        private float _followCameraUntil;

        private Action<GameProfile> _onSelected;
        private bool _isSelected;

        // Placement in front of the camera without the Chronicle shift. The shift is always applied on top of it,
        // so toggling repeatedly never accumulates an offset.
        private Vector3 _basePosition;
        private Quaternion _baseRotation = Quaternion.identity;

        public void Build(IReadOnlyList<GameProfile> profiles, Action<GameProfile> onSelected)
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

            _chroniclePage.gameObject.SetActive(false);
            _whatsNewButton.onClick.AddListener(ToggleChronicle);

            PlaceInFrontOfCamera();
            _followCameraUntil = Time.unscaledTime + _followCameraSeconds;
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < _followCameraUntil)
                PlaceInFrontOfCamera();
        }

        /// <summary>
        /// No game is chosen yet: the Chronicle is in English and without pictures here (Docs/chronicle.md).
        /// </summary>
        private void ToggleChronicle()
        {
            var isOpen = !_chroniclePage.gameObject.activeSelf;
            _chroniclePage.gameObject.SetActive(isOpen);
            ApplyPlacement();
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
            var shift = _chroniclePage.gameObject.activeSelf ? _chronicleShift : 0f;
            transform.SetPositionAndRotation(_basePosition - _baseRotation * Vector3.right * shift, _baseRotation);
        }
    }
}

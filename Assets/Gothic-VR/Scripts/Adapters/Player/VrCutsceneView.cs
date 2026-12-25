using System.Collections;
using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Context;
using Gothic.Core.Services;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Vobs;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Adapters.UI;
using Gothic.VR.Services;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Shows Gothic's cutscene cameras (CutsceneCameraService) to the VR player: after a short fade his view is at the
    /// camera and goes along its path, then fades back to the hero.
    /// Comfort: the camera decides the position and the direction he faces (yaw). The horizon stays level - looking
    /// up and down and around is his own head, also leaning.
    /// Only the picture moves: the tracking space goes to the camera right before rendering and back right after it
    /// (LateUpdate in CutsceneCameraService.ViewOrder, end of the frame). The hero's body, physics, hands and what
    /// NPCs see of him stay where he stands; culling, sound, rain and the spectator camera are at the camera.
    /// While a script's animation moves the hero's body (VRPlayerService.IsHeroScriptPose), he keeps the view.
    /// </summary>
    [DefaultExecutionOrder(CutsceneCameraService.ViewOrder)]
    public class VrCutsceneView : MonoBehaviour
    {
        [Inject] private readonly CutsceneCameraService _cutsceneCameraService;
        [Inject] private readonly ContextInteractionService _contextInteractionService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VrSkipService _skipService;
        [Inject] private readonly DialogService _dialogService;

        // Alpha per second (about 0.3 s to black).
        private const float _fadeSpeed = 3f;
        // A rig whose screen fade doesn't work never turns black: the view changes without it.
        private const float _maxFadeSeconds = 1f;
        // Looking almost straight down, the direction has no usable yaw - the last one stays.
        private const float _minHorizontalLook = 0.05f;

        private static readonly WaitForEndOfFrame _endOfFrame = new();

        private IVrRig _rig;
        private bool _isMenuOpen;
        // A script's animation took the view back: this camera doesn't get it again.
        private bool _isLeftToHero;

        private bool _isAtCamera;
        private bool _isFading;
        // Somebody else keeps the view black (loading): the fade is his.
        private bool _isOwnFade;
        private float _fadeStartTime;

        // The head in the tracking space when the view came to the camera - this pose is the camera's place.
        private Vector3 _startHeadPosition;
        private float _startHeadYaw;
        // Where the hero looked then, on the ground plane (world).
        private Vector3 _heroLookDirection;
        private Vector3 _cameraPosition;
        private float _cameraYaw;

        // The player's own things that came along with the view: hands, pointer rays, backpack, holsters.
        private readonly List<Renderer> _hiddenRenderers = new();

        private bool _isPlayerHidden;

        private VrCutsceneSubtitles _subtitles;
        private bool _isMonologueShown;
        private TMP_Text _skipHint;
        private VRUiOnTop _uiOnTop;
        private float _skipHintStartTime;
        private int _skippedFrame = -1;

        private bool _isTrackingSpaceMoved;
        private bool _isRestoring;
        private Vector3 _savedLocalPosition;
        private Quaternion _savedLocalRotation;

        /// <summary>
        /// Escape skips the shot or the line - it must not open the menu too. With nothing to skip it does: the menu
        /// opens in front of the hero (IsCameraWanted).
        /// </summary>
        public bool IsBlockingInput =>
            (_isAtCamera && _cutsceneCameraService.GetSkipTarget() != CutsceneCameraService.SkipTarget.None) ||
            Time.frameCount == _skippedFrame;

        private void Awake()
        {
            this.Inject();
            _rig = GetComponent<IVrRig>();
            _subtitles = new VrCutsceneSubtitles().Inject();
            _subtitles.Initialize();
            GlobalEventDispatcher.CutsceneCameraStarted.AddListener(OnCutsceneCameraStarted);
            GlobalEventDispatcher.MenuOpened.AddListener(OnMenuOpened);
            GlobalEventDispatcher.MenuClosed.AddListener(OnMenuClosed);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.CutsceneCameraStarted.RemoveListener(OnCutsceneCameraStarted);
            GlobalEventDispatcher.MenuOpened.RemoveListener(OnMenuOpened);
            GlobalEventDispatcher.MenuClosed.RemoveListener(OnMenuClosed);
            _subtitles.Dispose();
        }

        private void OnDisable()
        {
            RestoreTrackingSpace();
            // Unity stops the coroutine with the component.
            _isRestoring = false;
            if (_isFading && _isOwnFade)
                _rig.Fade(0f, _fadeSpeed);
            _isFading = false;
            SetAtCamera(false);
            _isMonologueShown = false;
            UpdateLinesInFrontOfView();
            SetPlayerHidden(false);
            _contextInteractionService.UnlockPlayer(PlayerLocks.Cutscene);
        }

        private void OnCutsceneCameraStarted(string cameraName)
        {
            _isLeftToHero = false;
        }

        private void OnMenuOpened(GameObject menu)
        {
            _isMenuOpen = true;
        }

        private void OnMenuClosed()
        {
            _isMenuOpen = false;
        }

        private void Update()
        {
            if (!_isAtCamera)
            {
                UpdateMonologue();
                return;
            }

            _isMonologueShown = false;
            var talker = _dialogService.GetTalking();
            _subtitles.Update(talker);
            if (!_cutsceneCameraService.IsPlaying)
                return;

            // What skip does is Core's rule (CutsceneCameraService.GetSkipTarget): here only the input and the hint.
            var canSkip = _cutsceneCameraService.GetSkipTarget() != CutsceneCameraService.SkipTarget.None;
            if (_skipHint != null)
            {
                if (canSkip != _skipHint.gameObject.activeSelf)
                    SetSkipHintShown(canSkip);
                _skipHint.color = _skipService.GetHintColor(_skipHintStartTime);
            }
            if (canSkip && _skipService.IsSkipPressed(_skipHintStartTime) && _cutsceneCameraService.SkipPressed())
                _skippedFrame = Time.frameCount;
        }

        /// <summary>
        /// What the hero says to himself stands in front of the view like a cutscene's lines: there is nobody to look at.
        /// </summary>
        private void UpdateMonologue()
        {
            var isTalking = _dialogService.IsHeroInMonologue;
            if (isTalking != _isMonologueShown)
            {
                _isMonologueShown = isTalking;
                SetSubtitlesShown(isTalking);
                UpdateLinesInFrontOfView();
            }

            if (isTalking)
                _subtitles.Update(null);
        }

        /// <summary>
        /// "(Trigger) skip" like under a video (VRCinema), while the view is at the camera.
        /// </summary>
        private void SetSkipHintShown(bool isShown)
        {
            if (isShown && _skipHint == null)
            {
                var cinema = GetCinema();
                if (cinema == null)
                    return;
                _skipHint = cinema.CreateSkipHint(_rig.Camera.transform);
                GothicText.Apply(_skipHint);
                // People in the shot stand between the view and the text.
                _uiOnTop = VRUiOnTop.AddTo(_skipHint.gameObject, GetComponentInChildren<VRUiOnTop>(true));
            }
            if (_skipHint == null)
                return;

            _skipHint.text = _skipService.GetHintText();
            _skipHint.color = _skipService.GetHintColor(_skipHintStartTime);
            _skipHint.gameObject.SetActive(isShown);
            if (isShown && _uiOnTop != null)
                _uiOnTop.Apply();
        }

        private void SetSubtitlesShown(bool isShown)
        {
            if (!isShown)
            {
                _subtitles.Hide();
                return;
            }

            var cinema = GetCinema();
            if (cinema != null)
                _subtitles.Show(cinema, _rig.Camera.transform, GetComponentInChildren<VRUiOnTop>(true));
        }

        /// <summary>
        /// The one writer of where the lines stand: in front of the view at a camera (all of them) or while the hero
        /// talks to himself (his), else above the heads (VRSubtitles reads it).
        /// </summary>
        private void UpdateLinesInFrontOfView()
        {
            _vrPlayerService.AreLinesInFrontOfView = _isAtCamera;
            _vrPlayerService.IsHeroLineInFrontOfView = _isAtCamera || _isMonologueShown;
        }

        private VRCinema GetCinema()
        {
            var cinema = GetComponentInChildren<VRPlayer>(true)?.Cinema;
            if (cinema == null)
                Logger.LogWarning("[VrCutsceneView] No cinema on the player - no skip hint, no subtitles.", LogCat.VR);
            return cinema;
        }

        private void LateUpdate()
        {
            // Normally done at the end of the last frame already.
            RestoreTrackingSpace();

            var isWanted = IsCameraWanted();
            if (isWanted != _isAtCamera)
                FadeTo(isWanted);
            else if (_isFading)
                EndFade();

            SetPlayerHidden(_isAtCamera || _vrPlayerService.IsHeroScriptPose);

            if (_isAtCamera)
                MoveTrackingSpace();
            else if (_vrPlayerService.IsHeroScriptPose)
                TiltTrackingSpace();
        }

        /// <summary>
        /// Through the hero's eyes while a script's animation bends his head back or down (VRPlayerService
        /// .HeroScriptViewTilt). With a level horizon he saw his own headless body from outside. A view that tilts by
        /// itself can make players sick - to be tested in the headset.
        /// </summary>
        private void TiltTrackingSpace()
        {
            var pitch = _vrPlayerService.HeroScriptLookPitch * _vrPlayerService.HeroScriptViewTilt;
            if (Mathf.Abs(pitch) < 0.1f)
                return;

            var head = _rig.Camera.transform;
            var right = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(head.forward, Vector3.up)).normalized;
            SaveTrackingSpace();
            _rig.TrackingSpace.RotateAround(head.position, right, -pitch);
        }

        private void SaveTrackingSpace()
        {
            var trackingSpace = _rig.TrackingSpace;
            _savedLocalPosition = trackingSpace.localPosition;
            _savedLocalRotation = trackingSpace.localRotation;
            _isTrackingSpaceMoved = true;
            StartRestoring();
        }

        private void StartRestoring()
        {
            if (_isRestoring)
                return;

            _isRestoring = true;
            StartCoroutine(RestoreAfterRendering());
        }

        private bool IsCameraWanted()
        {
            if (!_cutsceneCameraService.IsPlaying)
                return false;

            if (_vrPlayerService.IsHeroScriptPose && !_isLeftToHero)
            {
                _isLeftToHero = true;
                Logger.Log("[VrCutsceneView] A script moves the hero - the view stays with his eyes.", LogCat.VR);
            }

            // The menu opens in front of the hero. Dead, he has his own view (VrKnockoutView).
            // He picks an answer with his own hands, the box is in front of the hero.
            return !_isLeftToHero && !_isMenuOpen && !_gameStateService.Dialogs.IsChoosing &&
                   _gameStateService.IsHeroAlive;
        }

        /// <summary>
        /// Fades to black, then the view changes its place and fades in again.
        /// </summary>
        private void FadeTo(bool isAtCamera)
        {
            if (!_isFading)
            {
                _isFading = true;
                _fadeStartTime = Time.unscaledTime;
                _isOwnFade = _rig.FadeAlpha < 1f;
                if (_isOwnFade)
                    _rig.Fade(1f, _fadeSpeed);
                // Until the view is back: he would walk around without seeing where.
                _contextInteractionService.LockPlayer(PlayerLocks.Cutscene, PlayerControls.InPlace);
            }

            if (_rig.FadeAlpha < 1f && Time.unscaledTime - _fadeStartTime < _maxFadeSeconds)
                return;

            SetAtCamera(isAtCamera);
            EndFade();
        }

        private void EndFade()
        {
            _isFading = false;
            if (_isOwnFade)
                _rig.Fade(0f, _fadeSpeed);
            if (!_isAtCamera)
                _contextInteractionService.UnlockPlayer(PlayerLocks.Cutscene);
        }

        private void SetAtCamera(bool isAtCamera)
        {
            if (_isAtCamera == isAtCamera)
                return;

            _isAtCamera = isAtCamera;
            Logger.Log(isAtCamera
                ? "[VrCutsceneView] The view is at the cutscene camera"
                : "[VrCutsceneView] The view is back at the hero", LogCat.VR);

            _vrPlayerService.IsViewAtCutsceneCamera = isAtCamera;
            if (isAtCamera)
                _isMonologueShown = false;
            UpdateLinesInFrontOfView();
            _skipHintStartTime = Time.unscaledTime;
            SetSkipHintShown(isAtCamera);
            SetSubtitlesShown(isAtCamera);
            if (!isAtCamera)
            {
                _cutsceneCameraService.ViewPosition = null;
                TurnBackToHeroLookDirection();
                return;
            }

            var trackingSpace = _rig.TrackingSpace;
            var head = _rig.Camera.transform;
            _heroLookDirection = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            _startHeadPosition = trackingSpace.InverseTransformPoint(head.position);
            _startHeadYaw = GetYaw(Quaternion.Inverse(trackingSpace.rotation) * head.forward, 0f);
            _cameraYaw = GetYaw(head.forward, 0f);
            StartRestoring();
        }

        /// <summary>
        /// He looked around during the shot, the hero's body stood still: turned like a snap turn (the screen is black),
        /// he looks again where the hero does. Otherwise he saw his own body from the front.
        /// </summary>
        private void TurnBackToHeroLookDirection()
        {
            var head = _rig.Camera.transform;
            var lookDirection = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (lookDirection.sqrMagnitude < _minHorizontalLook * _minHorizontalLook ||
                _heroLookDirection.sqrMagnitude < _minHorizontalLook * _minHorizontalLook)
                return;

            var angle = Vector3.SignedAngle(lookDirection, _heroLookDirection, Vector3.up);
            _rig.Root.RotateAround(head.position, Vector3.up, angle);
            Logger.Log($"[VrCutsceneView] Turned back by {angle:F0}° to where the hero looks", LogCat.VR);
        }

        /// <summary>
        /// Nothing of the player is in the shot - and while a script moves the hero, only his body is. forceRenderingOff
        /// leaves Renderer.enabled to its owners, who keep switching it (pointer rays every frame).
        /// </summary>
        private void SetPlayerHidden(bool isHidden)
        {
            if (_isPlayerHidden == isHidden)
                return;

            _isPlayerHidden = isHidden;
            if (isHidden)
            {
                var head = _rig.Camera.transform;
                foreach (var playerRenderer in _rig.TrackingSpace.GetComponentsInChildren<Renderer>(true))
                {
                    // At the head: the screen fade and veils. Particles: the weather's rain.
                    if (playerRenderer is ParticleSystemRenderer || playerRenderer.transform.IsChildOf(head) ||
                        playerRenderer.forceRenderingOff)
                        continue;

                    playerRenderer.forceRenderingOff = true;
                    _hiddenRenderers.Add(playerRenderer);
                }
                return;
            }

            foreach (var playerRenderer in _hiddenRenderers)
            {
                if (playerRenderer != null)
                    playerRenderer.forceRenderingOff = false;
            }
            _hiddenRenderers.Clear();
        }

        private void MoveTrackingSpace()
        {
            // While it fades back the camera has ended already: the last place stays.
            if (_cutsceneCameraService.TryGetPose(out var position, out var lookDirection))
            {
                _cameraPosition = position;
                _cameraYaw = GetYaw(lookDirection, _cameraYaw);
            }

            var trackingSpace = _rig.TrackingSpace;
            SaveTrackingSpace();

            var rotation = Quaternion.Euler(0f, _cameraYaw - _startHeadYaw, 0f);
            var startHeadOffset = rotation * Vector3.Scale(trackingSpace.lossyScale, _startHeadPosition);
            trackingSpace.SetPositionAndRotation(_cameraPosition - startHeadOffset, rotation);
            _cutsceneCameraService.ViewPosition = _cameraPosition;
        }

        private void RestoreTrackingSpace()
        {
            if (!_isTrackingSpaceMoved)
                return;

            _isTrackingSpaceMoved = false;
            _rig.TrackingSpace.SetLocalPositionAndRotation(_savedLocalPosition, _savedLocalRotation);
        }

        private IEnumerator RestoreAfterRendering()
        {
            while (_isAtCamera || _vrPlayerService.IsHeroScriptPose)
            {
                yield return _endOfFrame;
                RestoreTrackingSpace();
            }
            _isRestoring = false;
        }

        private static float GetYaw(Vector3 direction, float fallback)
        {
            return new Vector2(direction.x, direction.z).magnitude < _minHorizontalLook
                ? fallback
                : Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        }
    }
}

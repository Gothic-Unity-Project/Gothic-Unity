using System.Collections;
using Gothic.Core;
using Gothic.Core.Adapters.UI.Menus;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.VR.Adapters.UI;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Gothic side of the VR player prefab, next to the backend's IVrRig. Opens the in-game menu and provides the
    /// Gothic-specific inputs derived from IVrInput.
    /// </summary>
    public class VRPlayer : MonoBehaviour
    {
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly GameStateService _gameStateService;

        [Tooltip("In-game menu (skills, notepad, ...). Toggled with the menu button in game scenes.")]
        public MenuHandler MenuHandler;

        [Tooltip("Plays videos in front of the player.")]
        public VRCinema Cinema;
        private VrCutsceneView _cutsceneView;

        [Tooltip("Step height while in water. 1m means walking out of water in Xardas' old tower in G1.")]
        public float SwimDiveStepHeight = 1f;

        [Tooltip("Disabled during dialogs, videos, ...")]
        public bool IsMenuButtonEnabled = true;

        [Tooltip("Seconds after the hero's death until the menu opens to load a game.")]
        [SerializeField] private float _menuDelayAfterDeath = 4f;

        private Coroutine _openMenuAfterDeath;

        /// <summary>
        /// The menu button was pressed this frame (and isn't disabled).
        /// </summary>
        public bool IsMenuActivated
        {
            get
            {
                if (!IsMenuButtonEnabled)
                    return false;

                if (_vrInput.IsSimulator)
                    return Keyboard.current[Key.Escape].wasPressedThisFrame;

                return _vrInput.GetMenuButton().IsJustActivated;
            }
        }

        /// <summary>
        /// Both grips are held.
        /// </summary>
        public bool IsBothGripsActive
        {
            get
            {
                if (_vrInput.IsSimulator && _vrInput.UsesBothGripsSimulatorKey)
                    return Keyboard.current[Key.T].isPressed;

                return _vrInput.GetButton(VrHandSide.Left, VrButton.Grip).IsActive
                       && _vrInput.GetButton(VrHandSide.Right, VrButton.Grip).IsActive;
            }
        }

        private void Start()
        {
            // Enabled later via button press or other events
            MenuHandler?.gameObject.SetActive(false);
            StartCoroutine(KeepPlayerRenderersVisible());
            GlobalEventDispatcher.HeroDied.AddListener(OnHeroDied);
            GlobalEventDispatcher.LoadGameStart.AddListener(OnLoadGameStart);
        }

        // How often new renderers under the player (menus, held items, the hero body) are taken out of occlusion culling.
        private const float _occlusionCheckSeconds = 1f;
        private readonly System.Collections.Generic.List<Renderer> _playerRenderers = new();

        /// <summary>
        /// The world's baked occlusion data culled the player's own renderers at some places: the hands, the hero body
        /// and the menu panels (their meshes and texts) vanished or got cut with each degree the head turned. Everything
        /// under the player is never occlusion culled - checked once a second for new ones (menus, items in the hands).
        /// </summary>
        private IEnumerator KeepPlayerRenderersVisible()
        {
            var wait = new WaitForSeconds(_occlusionCheckSeconds);
            while (true)
            {
                GetComponentsInChildren(true, _playerRenderers);
                foreach (var playerRenderer in _playerRenderers)
                {
                    if (playerRenderer.allowOcclusionWhenDynamic)
                        playerRenderer.allowOcclusionWhenDynamic = false;
                }
                yield return wait;
            }
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.HeroDied.RemoveListener(OnHeroDied);
            GlobalEventDispatcher.LoadGameStart.RemoveListener(OnLoadGameStart);
        }

        private void Update()
        {
            if (_cutsceneView == null)
                _cutsceneView = GetComponentInChildren<VrCutsceneView>(true);
            if (IsMenuActivated && IsGameScene() && (Cinema == null || !Cinema.IsBlockingInput) &&
                (_cutsceneView == null || !_cutsceneView.IsBlockingInput))
            {
                MenuHandler.ToggleVisibility();
            }
        }

        /// <summary>
        /// Game over: once the player saw the hero fall, the menu opens to load a game - with or without the VR hero
        /// body.
        /// </summary>
        private void OnHeroDied(NpcContainer killer)
        {
            if (_openMenuAfterDeath != null)
                StopCoroutine(_openMenuAfterDeath);
            _openMenuAfterDeath = StartCoroutine(OpenMenuAfterDeath());
        }

        /// <summary>
        /// A game gets loaded: the death menu must not open over the loading screen.
        /// </summary>
        private void OnLoadGameStart()
        {
            if (_openMenuAfterDeath == null)
                return;

            StopCoroutine(_openMenuAfterDeath);
            _openMenuAfterDeath = null;
        }

        private IEnumerator OpenMenuAfterDeath()
        {
            yield return new WaitForSecondsRealtime(_menuDelayAfterDeath);

            _openMenuAfterDeath = null;

            // A game got loaded meanwhile (loading screen), or the player opened the menu himself.
            if (_gameStateService.IsHeroAlive || MenuHandler == null || MenuHandler.gameObject.activeSelf ||
                !IsGameScene())
                yield break;
            MenuHandler.ToggleVisibility();
            Logger.Log("[VRPlayer] The hero is dead - game menu opened", LogCat.VR);
        }

        /// <summary>
        /// Game scenes are all the ones where we play. Aka !=MainMenu, !=Loadings, !=Logo videos, ...
        /// </summary>
        private bool IsGameScene()
        {
            var activeSceneName = SceneManager.GetActiveScene().name;

            return activeSceneName switch
            {
                Constants.SceneBootstrap => false,
                Constants.ScenePlayer => false,
                Constants.SceneGameVersion => false,
                Constants.ScenePreCaching => false,
                Constants.SceneLogo => false,
                Constants.SceneMainMenu => false,
                Constants.SceneLoading => false,
                _ => true
            };
        }
    }
}

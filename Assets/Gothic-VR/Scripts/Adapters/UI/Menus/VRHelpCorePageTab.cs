using Gothic.Core.Logging;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.UI.Menus
{
    /// <summary>
    /// A help panel page that shows a Core page (achievements: AchievementsPage, Chronicle: ChroniclePage prefab,
    /// referenced directly in _pagePrefab): loads it into this page the first time it's shown. The page injects and
    /// refreshes itself whenever it's shown.
    /// The in-game menu is drawn on top of the world (VRUiOnTop), but its pass runs before this page exists: the page's
    /// pictures (icons, line backgrounds, page arrows) are lifted on every show, else the on-top background covers
    /// them.
    /// </summary>
    public class VRHelpCorePageTab : MonoBehaviour
    {
        [Tooltip("The Core page prefab to show (Gothic-Core Resources/Prefabs/UI: AchievementsPage, ChroniclePage).")]
        [SerializeField] private GameObject _pagePrefab;
        [Tooltip("Scale of the Core page (Canvas units) inside this help page.")]
        [SerializeField] private float _pageScale = 0.01f;

        private bool _isInjected;
        private bool _isCreated;
        private bool _isOnTopPending;

        [Inject]
        private void OnInjected()
        {
            _isInjected = true;
        }

        private void OnEnable()
        {
            // Not injected yet: the help panel's first enable, before the player prefab is injected (no page shown).
            if (!_isInjected)
                return;

            // In LateUpdate: after the page's own OnEnable, which may clone new lines.
            _isOnTopPending = true;

            if (_isCreated)
                return;
            _isCreated = true;

            if (_pagePrefab == null)
            {
                Logger.LogWarning($"[VRHelpCorePageTab] No page prefab set on {name}.", LogCat.VR);
                return;
            }

            // worldPositionStays=false: at the page's origin. The page injects itself in Awake.
            var page = Instantiate(_pagePrefab, transform, worldPositionStays: false);
            page.transform.localScale = new Vector3(_pageScale, _pageScale, 1f);
        }

        private void LateUpdate()
        {
            if (!_isOnTopPending)
                return;
            _isOnTopPending = false;

            // None in the main menu's help panel: it isn't drawn on top of a world.
            var onTop = GetComponentInParent<VRUiOnTop>();
            if (onTop != null)
                onTop.Apply();
        }
    }
}

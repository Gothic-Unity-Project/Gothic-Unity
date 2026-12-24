using Gothic.Core.Services.Changelog;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.Core.Adapters.UI.Changelog
{
    /// <summary>
    /// The red seal on the Gothic-Unity logo, the Changelog tab and the "What's new" button: shown while the newest
    /// Changelog release wasn't opened. Toggles its Graphic, not its GameObject: it's a prefab child, so the in-game
    /// menu's on-top pass (VRUiOnTop.Apply, inactive children included) gives it the on-top material. No Update: reads
    /// ChangelogService.HasUnseen on every enable, in Start (an enable before injection) and on ChangelogSeenChanged.
    /// </summary>
    public class ChangelogSeal : MonoBehaviour
    {
        [Tooltip("The seal's picture (red dot). Enabled while there is an unseen release.")]
        [SerializeField] private Graphic _seal;

        private ChangelogService _changelogService;

        // Resolved lazily: the seal may be enabled before its prefab or scene is injected (player prefab, menus).
        private ChangelogService ChangelogService =>
            _changelogService ??= ReflexProjectInstaller.DIContainer?.Resolve<ChangelogService>();

        private void OnEnable()
        {
            GlobalEventDispatcher.ChangelogSeenChanged.AddListener(Refresh);
            Refresh();
        }

        private void Start()
        {
            Refresh();
        }

        private void OnDisable()
        {
            GlobalEventDispatcher.ChangelogSeenChanged.RemoveListener(Refresh);
        }

        private void Refresh()
        {
            var service = ChangelogService;
            _seal.enabled = service != null && service.HasUnseen;
        }
    }
}

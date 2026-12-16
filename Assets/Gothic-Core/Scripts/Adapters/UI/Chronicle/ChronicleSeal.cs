using Gothic.Core.Services.Chronicle;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.Core.Adapters.UI.Chronicle
{
    /// <summary>
    /// The red seal on the Gothic-Unity logo, the Chronicle tab and the "What's new" button: shown while the newest
    /// Chronicle release wasn't opened. Toggles its Graphic, not its GameObject: it's a prefab child, so the in-game
    /// menu's on-top pass (VRUiOnTop.Apply, inactive children included) gives it the on-top material. No Update: reads
    /// ChronicleService.HasUnseen on every enable, in Start (an enable before injection) and on ChronicleSeenChanged.
    /// </summary>
    public class ChronicleSeal : MonoBehaviour
    {
        [Tooltip("The seal's picture (red dot). Enabled while there is an unseen release.")]
        [SerializeField] private Graphic _seal;

        private ChronicleService _chronicleService;

        // Resolved lazily: the seal may be enabled before its prefab or scene is injected (player prefab, menus).
        private ChronicleService ChronicleService =>
            _chronicleService ??= ReflexProjectInstaller.DIContainer?.Resolve<ChronicleService>();

        private void OnEnable()
        {
            GlobalEventDispatcher.ChronicleSeenChanged.AddListener(Refresh);
            Refresh();
        }

        private void Start()
        {
            Refresh();
        }

        private void OnDisable()
        {
            GlobalEventDispatcher.ChronicleSeenChanged.RemoveListener(Refresh);
        }

        private void Refresh()
        {
            var service = ChronicleService;
            _seal.enabled = service != null && service.HasUnseen;
        }
    }
}

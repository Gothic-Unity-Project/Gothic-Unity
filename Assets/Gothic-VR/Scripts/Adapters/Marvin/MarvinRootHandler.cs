using Gothic.Core.Adapters.UI;
using Gothic.Core.Manager;
using Gothic.VR.Adapters.UI;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// The Marvin panel: tabs (Logs, Marvin, Inspector, Dev), the grab bar and the hover ticks of all its buttons.
    /// </summary>
    public class MarvinRootHandler : MonoBehaviour
    {
        [Inject] private readonly MarvinService _marvinService;
        [Inject] private readonly IVrUiPointers _vrUiPointers;
        [Inject] private readonly VrHapticsService _vrHapticsService;

        [SerializeField, Tooltip("The tab buttons, in the order of Tab Contents.")]
        private ToggleButton[] _tabButtons;

        [SerializeField, Tooltip("What each tab shows, in the order of Tab Buttons.")]
        private GameObject[] _tabContents;

        [Tooltip("The bar at the panel's lower right corner, inactive until VRMarvinPanelService sets it up.")]
        [SerializeField]
        private VRGrabBar _grabBar;

        private MarvinHoverHaptics _hoverHaptics;

        public VRGrabBar GrabBar => _grabBar;

        /// <summary>
        /// Tabs that create elements at runtime add them (AddTo).
        /// </summary>
        public MarvinHoverHaptics HoverHaptics =>
            _hoverHaptics ??= new MarvinHoverHaptics(_vrUiPointers, _vrHapticsService);

        private void Awake()
        {
            for (var i = 0; i < _tabButtons.Length; i++)
            {
                var index = i;
                _tabButtons[i].onClick.AddListener(() => ShowTab(index));
            }
        }

        private void Start()
        {
            ResetTabs();
            HoverHaptics.AddTo(gameObject);

            if (!_marvinService.IsMarvinMode)
                gameObject.SetActive(false);
        }

        private void ShowTab(int index)
        {
            ResetTabs();
            _tabContents[index].SetActive(true);
            _tabButtons[index].SetActive();
        }

        private void ResetTabs()
        {
            foreach (var content in _tabContents)
                content.SetActive(false);
            foreach (var button in _tabButtons)
                button.SetInactive();
        }
    }
}

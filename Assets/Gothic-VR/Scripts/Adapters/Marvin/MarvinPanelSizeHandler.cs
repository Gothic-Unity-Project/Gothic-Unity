using Gothic.Core.Adapters.UI;
using Gothic.Core.Logging;
using TMPro;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// The size button of the Marvin panel: switches between the small panel docked under the hand and a big one.
    /// The big panel grows away from the hand - its top edge stays where it is, docked or floating. Docking it back
    /// makes it small again (VRMarvinPanelService resets the docked size). Runtime only, starts small.
    /// </summary>
    public class MarvinPanelSizeHandler : MonoBehaviour
    {
        private const string _growLabel = "+";
        private const string _shrinkLabel = "-";

        [SerializeField] private ToggleButton _sizeButton;

        [Tooltip("Size of the big panel, relative to the small docked one.")]
        [SerializeField] private float _bigScale = 2f;

        private Transform _dockParent;
        private bool _isBig;

        private void Awake()
        {
            _dockParent = transform.parent;
            _sizeButton.onClick.AddListener(ToggleSize);
        }

        // Not in Awake: the ToggleButton keeps its colors from its own Awake.
        private void Start()
        {
            UpdateButton();
        }

        // Docked back to the hand, the panel gets its small docked size and place again (VRMarvinPanelService).
        private void OnTransformParentChanged()
        {
            if (!_isBig || transform.parent != _dockParent)
                return;

            _isBig = false;
            UpdateButton();
        }

        private void ToggleSize()
        {
            _isBig = !_isBig;
            ScaleFromTopEdge(_isBig ? _bigScale : 1f / _bigScale);
            UpdateButton();
            Logger.Log($"[MarvinPanelSizeHandler] Panel {(_isBig ? "big" : "small")}", LogCat.Ui);
        }

        // A point p of the panel sits at localPosition + localRotation * Scale(p, localScale) in the parent. Scale,
        // then move back by what the top edge's center moved. Works in the hand and floating in the player space.
        private void ScaleFromTopEdge(float factor)
        {
            var rect = ((RectTransform)transform).rect;
            var topCenter = new Vector3(rect.center.x, rect.yMax, 0f);
            var oldScale = transform.localScale;
            var newScale = new Vector3(oldScale.x * factor, oldScale.y * factor, oldScale.z);
            var topMoved = transform.localRotation * (Vector3.Scale(topCenter, newScale) -
                                                      Vector3.Scale(topCenter, oldScale));
            transform.localScale = newScale;
            transform.localPosition -= topMoved;
        }

        private void UpdateButton()
        {
            if (_isBig)
                _sizeButton.SetActive();
            else
                _sizeButton.SetInactive();
            _sizeButton.GetComponentInChildren<TMP_Text>().text = _isBig ? _shrinkLabel : _growLabel;
        }
    }
}

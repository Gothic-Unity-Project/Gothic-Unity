using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// Added at runtime to every Selectable of the Marvin panel (MarvinHoverHaptics.AddTo): reports the pointer
    /// entering it.
    /// </summary>
    public class MarvinHoverHapticsTarget : MonoBehaviour, IPointerEnterHandler
    {
        private MarvinHoverHaptics _owner;
        private Selectable _selectable;

        public void Init(MarvinHoverHaptics owner, Selectable selectable)
        {
            _owner = owner;
            _selectable = selectable;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _owner?.OnHovered(_selectable, eventData);
        }
    }
}

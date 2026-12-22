using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Gothic.VR.Adapters.UI
{
    /// <summary>
    /// A line of the VR dialog box reports that a pointer came onto it (also onto its label: pointer enter bubbles up
    /// to the line). VRDialog sets what the line stands for on every fill.
    /// </summary>
    public class VRDialogItemHover : MonoBehaviour, IPointerEnterHandler
    {
        public Action OnHovered;

        public void OnPointerEnter(PointerEventData eventData)
        {
            OnHovered?.Invoke();
        }
    }
}

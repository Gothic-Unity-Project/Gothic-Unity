using System;
using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Services.UI;
using Gothic.Core.Extensions;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.UI
{
    /// <summary>
    /// Alter font of Text based on G1 default/highlight fonts.
    /// </summary>
    public class UIEvents : MonoBehaviour
    {
        [SerializeField] private List<GameObject> _elementsToFilter = new();
        [SerializeField] private AudioSource _audioSource;

        [Inject] private readonly UIEventsService _uiEventsService;
        [Inject] private readonly FontService _fontService;

        private static AudioClip _uiHover;
        private static AudioClip _uiClick;
        private static AudioClip _uiReturnClick;

        static UIEvents()
        {
            // We might have a first UIEvent being added to a scene before initializing ZenKit. Init later.
            GlobalEventDispatcher.ZenKitBootstrapped.AddListener(InitializeAudio);
        }
        
        private static void InitializeAudio()
        {
            // Hack: We need to initialize AudioService only once and in static context. Therefore doing it now.
            var audioService = ReflexProjectInstaller.DIContainer.Resolve<AudioService>();

            // Set sound files for button clicks initially.
            _uiHover = audioService.CreateAudioClip("inv_change");
            _uiClick = audioService.CreateAudioClip("inv_open");
            _uiReturnClick = audioService.CreateAudioClip("inv_close");
        }

        /// <summary>
        /// Add filter which elements should be marked "hovered" when pointed towards as
        /// HoverEvents can become quite eager to fire events for too many elements.
        /// </summary>
        /// <summary>
        /// An element of the filter list got pointed at (e.g. a dialog choice - co-op sends it to the spectators).
        /// </summary>
        public event System.Action<GameObject> ElementHovered;

        /// <summary>
        /// Shows the element as pointed at, without a pointer (co-op: the host's choice on a spectator's box).
        /// </summary>
        public void Highlight(GameObject element)
        {
            ResetHighlights();
            if (element != null)
                _uiEventsService.SetHighlightFont(element.GetComponentInChildren<TMP_Text>());
        }

        public void ResetHighlights()
        {
            _elementsToFilter?.ForEach(i => i.GetComponentInChildren<TMP_Text>().spriteAsset = _fontService.DefaultSpriteAsset);
        }

        public void SetElementsToHover(List<GameObject> elements, bool resetHover = false)
        {
            _elementsToFilter = elements;

            // Reset fonts of all items. Useful if previously hovered elements will be toggled in visibility and highlighted again when going "Back".
            if (resetHover)
            {
                _elementsToFilter.ForEach(i => i.GetComponentInChildren<TMP_Text>().spriteAsset = _fontService.DefaultSpriteAsset);
            }
        }
        
        public void OnPointerEnter(BaseEventData evt)
        {
            var elementFound = false;

            if (evt is not PointerEventData pointerEventData)
            {
                return;
            }
            
            foreach (var hoveredObj in pointerEventData.hovered)
            {
                if (!_elementsToFilter.IsEmpty() && !_elementsToFilter.Contains(hoveredObj))
                {
                    continue;
                }
                
                _uiEventsService.SetHighlightFont(hoveredObj.GetComponentInChildren<TMP_Text>());
                elementFound = true;
                ElementHovered?.Invoke(hoveredObj);
            }
            
            if (elementFound)
            {
                _audioSource.PlayOneShot(_uiHover);
            }
        }

        public void OnPointerExit(BaseEventData evt)
        {
            if (evt is not PointerEventData pointerEventData)
            {
                return;
            }
            
            foreach (var hoveredObj in pointerEventData.hovered)
            {
                if (!_elementsToFilter.IsEmpty() && !_elementsToFilter.Contains(hoveredObj))
                {
                    continue;
                }

                _uiEventsService.SetDefaultFont(hoveredObj.GetComponentInChildren<TMP_Text>());
            }
        }

        public void OnButtonClicked()
        {
            if (_audioSource == null)
            {
                Logger.LogWarning("AudioSource isn't set on UIEvents.cs - Therefore no menu button click could be played.", LogCat.Ui);
                return;
            }

            _audioSource.PlayOneShot(_uiClick);
            _uiEventsService.SetDefaultFont(GetComponentInChildren<TMP_Text>());
        }

        public void OnButtonBackClicked()
        {
            if (_audioSource == null)
            {
                Logger.LogWarning("AudioSource isn't set on UIEvents.cs - Therefore no menu button click could be played.", LogCat.Ui);
                return;
            }

            _audioSource.PlayOneShot(_uiReturnClick);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.ZenKitBootstrapped.RemoveListener(InitializeAudio);
        }
    }
}

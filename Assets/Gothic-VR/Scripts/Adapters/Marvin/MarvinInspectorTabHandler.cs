using System.Collections.Generic;
using Gothic.Core.Adapters.UI;
using Gothic.Core;
using Gothic.Core.Extensions;
using Gothic.Core.Manager;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Services.Caches;
using Gothic.VR.Services;
using Reflex.Attributes;
using TMPro;
using UnityEngine;

namespace Gothic.VR.Adapters.Marvin
{
    public class MarvinInspectorTabHandler : MonoBehaviour
    {
        [SerializeField] private TMP_Text _objectTextComp;
        [SerializeField] private RectTransform _contentTransform;
        [SerializeField] private ToggleButton _chooseVobButton;
        [SerializeField] private ToggleButton _selectHeroButton;


        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly MarvinService _marvinService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        private List<object> _marvinProperties;
        private MarvinPropertyListView _propertyListView;

        private void Update()
        {
            if (!_marvinService.IsMarvinSelectionMode)
                return;

            FillMarvinSelection();
        }

        /// <summary>
        /// Next Hand grab will be selecting the VOB to inspect.
        /// </summary>
        public void OnChooseVobClick()
        {
            _marvinService.IsMarvinSelectionMode = true;
            _marvinService.MarvinSelectionGO = null;

            _chooseVobButton.SetActive();
            _selectHeroButton.SetInactive();
        }

        /// <summary>
        /// Immediately "select" Hero
        /// </summary>
        public void OnSelectHeroClick()
        {
            _marvinService.IsMarvinSelectionMode = true;
            _marvinService.MarvinSelectionGO = _vrPlayerService.VRContextInteractionService.GetCurrentPlayerController();

            _selectHeroButton.SetActive();
            _chooseVobButton.SetInactive();
        }

        private void FillMarvinSelection()
        {
            var go = _marvinService.MarvinSelectionGO;

            // Wait until an object is selected.
            if (go == null)
                return;

            // Reset first. If we have errors below to ensure normal gameplay is reactivated.
            _marvinService.IsMarvinSelectionMode = false;
            _chooseVobButton.SetInactive();

            var propertyCollectors = go.GetComponentsInChildren<IMarvinPropertyCollector>();
            _marvinProperties = new();

            if (propertyCollectors.IsEmpty())
            {
                _marvinProperties.Add(new MarvinPropertyHeader("No property found!"));
            }

            foreach (var collector in propertyCollectors)
            {
                var properties = collector.CollectMarvinInspectorProperties();
                _marvinProperties.AddRange(properties);
            }

            CreateFields();
        }

        private void CreateFields()
        {
            _objectTextComp.text = _marvinService.MarvinSelectionGO.name;
            _propertyListView ??= new MarvinPropertyListView(_contentTransform, _resourceCacheService,
                GetComponentInParent<MarvinRootHandler>(true)?.HoverHaptics);
            var height = _propertyListView.Show(_marvinProperties);
            _contentTransform.sizeDelta = new Vector2(_contentTransform.sizeDelta.x, height);
        }
    }
}

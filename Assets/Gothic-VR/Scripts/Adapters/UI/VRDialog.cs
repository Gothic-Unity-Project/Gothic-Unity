using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core;
using Gothic.Core.Adapters.UI;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Dialog;
using Gothic.Core.Extensions;
using Gothic.Core.Services.Config;
using Gothic.VR.Services;
using MyBox;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.UI
{
    public class VRDialog : MonoBehaviour
    {
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly DialogService _dialogService;
        [Inject] private readonly VRUiOnTopService _uiOnTopService;

        [SerializeField] private GameObject _dialogRoot;
        [SerializeField] private List<GameObject> _dialogItems;
        [SerializeField] private UIEvents _uiEventsHandler;
        [SerializeField] private VRUiOnTop _onTop;

        [NonSerialized]
        public List<string> CurrentDialogOptionTexts;
        
        // Meters from the player's head; a box at a farther NPC is shown on the way to it.
        private const float _maxDistanceToPlayer = 4f;

        // Co-op: the NPC of the shown choices (sent to spectators); a mirror shows the host's box read only.
        private NpcContainer _currentNpc;
        private bool _isMirror;

        private float _dialogItemHeight;
        private int _dialogItemsInUse;
        private Vector3 _baseWorldScale;

        private void Awake()
        {
            // When prefab is loaded for the first time, we store the size of a dialog item.
            // It's needed to add more elements on top in the right position.
            if (_dialogItemHeight == 0f)
            {
                var rectTransform = _dialogItems.First().GetComponent<RectTransform>();
                _dialogItemHeight = rectTransform.rect.height;
            }

            _baseWorldScale = _dialogRoot.transform.lossyScale;

            _uiEventsHandler.ElementHovered += OnElementHovered;

            // The whole dialog topic will be enabled later during gameplay.
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            _uiEventsHandler.ElementHovered -= OnElementHovered;
        }

        private void OnElementHovered(GameObject element)
        {
            if (_isMirror)
                return;

            for (var i = 0; i < _dialogItemsInUse; i++)
            {
                if (_dialogItems[i] == element || element.transform.IsChildOf(_dialogItems[i].transform))
                {
                    GlobalEventDispatcher.DialogChoiceHovered.Invoke(i);
                    return;
                }
            }
        }

        /// <summary>
        /// Co-op spectator: the host's choices at the NPC. Nothing happens on a click.
        /// </summary>
        public void ShowMirror(GameObject npcGo, List<string> choices)
        {
            _isMirror = true;
            StartDialogInitially();
            CreateAdditionalDialogOptions(choices.Count);
            ClearDialogOptions();
            for (var i = 0; i < choices.Count; i++)
                _dialogItems[i].FindChildRecursively("Label").GetComponent<TMP_Text>().text = choices[i];
            CurrentDialogOptionTexts = new List<string>(choices);
            _dialogItemsInUse = choices.Count;
            ShowDialog(npcGo);
        }

        public void HighlightMirror(int index)
        {
            if (!_isMirror)
                return;

            _uiEventsHandler.Highlight(index >= 0 && index < _dialogItemsInUse ? _dialogItems[index] : null);
        }

        public void HideMirror()
        {
            if (!_isMirror)
                return;

            HideDialog();
            EndDialog();
            _isMirror = false;
        }

        public void StartDialogInitially()
        {
            gameObject.SetActive(true); // If we enable it earlier, Billboard Comp on this GO is calculating all the time.
        }

        public void EndDialog()
        {
            gameObject.SetActive(false); // Disable whole Dialog menu (Audio, UI, Billboard)
            _uiOnTopService.SetHandsOnTop(this, false);
            _dialogRoot.SetParent(SceneManager.GetSceneByName(Constants.ScenePlayer).GetRootGameObjects()[0], worldPositionStays: true);
        }

        public void ShowDialog(GameObject npcGo)
        {
            var npcDialog = npcGo.FindChildRecursively("DialogMenuRootPos");
            _dialogRoot.SetParent(npcDialog, true, true, true);
            ApplyTextSize();

            // An NPC can open a dialog up to 20 m away (DialogService): the box comes towards the player then, so it
            // stays readable. Placed when shown - the player is pinned during the dialog.
            var playerCamera = Camera.main;
            if (playerCamera == null)
            {
                Logger.LogWarning("[VRDialog] No main camera - the dialog box stays at the NPC.", LogCat.Dialog);
            }
            else
            {
                var cameraPosition = playerCamera.transform.position;
                var toBox = _dialogRoot.transform.position - cameraPosition;
                if (toBox.magnitude > _maxDistanceToPlayer)
                    _dialogRoot.transform.position = cameraPosition + toBox.normalized * _maxDistanceToPlayer;
            }

            var rootRectHeight = _dialogItemHeight * _dialogItemsInUse;
            _dialogRoot.GetComponent<RectTransform>().SetHeight(rootRectHeight);

            // Some HoverEnter events recognize the DialogItems itself, some recognize the Labels directly. We therefore need to add both to be checked.
            var hoverElements = new List<GameObject>();
            hoverElements.AddRange(_dialogItems);
            hoverElements.AddRange(_dialogItems.Select(i => i.GetComponentInChildren<TMP_Text>().gameObject).ToList());
            _uiEventsHandler.SetElementsToHover(hoverElements, true);

            // On every ShowDialog: FillDialog clones new options.
            _onTop.Apply();
            _uiOnTopService.SetHandsOnTop(this, true);

            StartCoroutine(ShowDialogWithDelay());

            if (!_isMirror)
                GlobalEventDispatcher.DialogChoicesShown.Invoke(_currentNpc, CurrentDialogOptionTexts);
        }

        /// <summary>
        /// Sizes the box by the text size option. Computed from the size it had at start, so it doesn't grow with every
        /// dialog, and divided by the NPC's scale, so a big or small NPC doesn't make the box bigger or smaller.
        /// </summary>
        private void ApplyTextSize()
        {
            var scale = VRConstants.GetTextScale(
                _configService.Gothic.GetInt(VRConstants.IniNames.TextSize, VRConstants.TextSizeDefaultValue));
            var rootTransform = _dialogRoot.transform;
            var parentScale = rootTransform.parent == null ? Vector3.one : rootTransform.parent.lossyScale;
            rootTransform.localScale = new Vector3(_baseWorldScale.x / parentScale.x, _baseWorldScale.y / parentScale.y,
                _baseWorldScale.z / parentScale.z) * scale;
        }

        private IEnumerator ShowDialogWithDelay()
        {
            // Skipping first frame of when dialog activates to let it fully rotate towards Player Camera
            yield return new WaitForEndOfFrame();
            _dialogRoot.SetActive(true);
        }

        /// <summary>
        /// Once we close the dialog, we need to move the dialog box back to the General scene
        /// (or something without any object which might be destroyed (like an NPC after dying)).
        /// </summary>
        public void HideDialog()
        {
            _dialogRoot.SetActive(false);
            if (!_isMirror)
                GlobalEventDispatcher.DialogChoicesHidden.Invoke();
        }
        
        public void FillDialog(NpcInstance instance, List<DialogOption> dialogOptions)
        {
            _currentNpc = instance.GetUserData();
            CreateAdditionalDialogOptions(dialogOptions.Count);
            ClearDialogOptions();

            // G1 handles DialogOptions added via (Info_AddChoice()) in reverse order.
            dialogOptions.Reverse();
            for (var i = 0; i < dialogOptions.Count; i++)
            {
                var dialogItem = _dialogItems[i];
                var dialogOption = dialogOptions[i];

                dialogItem.GetComponent<Button>().onClick.AddListener(
                    () => OnDialogClicked(instance, dialogOption.Function));
                dialogItem.FindChildRecursively("Label").GetComponent<TMP_Text>().text = dialogOption.Text;
            }

            CurrentDialogOptionTexts = dialogOptions.Select(i => i.Text).ToList();
            _dialogItemsInUse = dialogOptions.Count;
        }

        public void FillDialog(NpcInstance instance, List<InfoInstance> dialogOptions)
        {
            _currentNpc = instance.GetUserData();
            CreateAdditionalDialogOptions(dialogOptions.Count);
            ClearDialogOptions();
            
            for (var i = 0; i < dialogOptions.Count; i++)
            {
                var dialogItem = _dialogItems[i];
                var dialogOption = dialogOptions[i];

                dialogItem.GetComponent<Button>().onClick.AddListener(
                    () => OnDialogClicked(instance, dialogOption));
                dialogItem.FindChildRecursively("Label").GetComponent<TMP_Text>().text = dialogOption.Description;
            }
            
            CurrentDialogOptionTexts = dialogOptions.Select(i => i.Description).ToList();
            _dialogItemsInUse = dialogOptions.Count;
        }
        
        /// <summary>
        /// We won't know the maximum amount of element from the start of the game.
        /// But we don't want to show pagination or so but instead want to show them all in one spot.
        /// Therefore, we start with one entry as template and create more if needed now.
        /// </summary>
        private void CreateAdditionalDialogOptions(int currentItemsNeeded)
        {
            var newItemsToCreate = currentItemsNeeded - _dialogItems.Count;

            if (newItemsToCreate <= 0)
            {
                return;
            }

            var firstItem = _dialogItems.First();
            for (var i = 0; i < newItemsToCreate; i++)
            {
                var newItem = Instantiate(firstItem, firstItem.transform.parent, false);
                _dialogItems.Add(newItem);

                newItem.name = $"Item{_dialogItems.Count - 1:00}";
                
                var newYPos = -_dialogItemHeight/2 + -_dialogItemHeight * (_dialogItems.Count - 1);
                newItem.GetComponent<RectTransform>().SetPositionY(newYPos);
            }
        }

        private void ClearDialogOptions()
        {
            foreach (var item in _dialogItems)
            {
                item.GetComponent<Button>().onClick.RemoveAllListeners();
                item.FindChildRecursively("Label").GetComponent<TMP_Text>().text = "";
            }
        }

        public void DialogSelected(int index)
        {
            if (index < 0 || _dialogItems.Count < index)
                return;
            
            _dialogItems[index].GetComponent<Button>().onClick.Invoke();
        }
        
        private void OnDialogClicked(NpcInstance instance, InfoInstance infoInstance)
        {
            _dialogService.MainSelectionClicked(instance.GetUserData(), infoInstance);
        }

        private void OnDialogClicked(NpcInstance instance, int informationId)
        {
            _dialogService.SubSelectionClicked(instance.GetUserData(), informationId);
        }
    }
}

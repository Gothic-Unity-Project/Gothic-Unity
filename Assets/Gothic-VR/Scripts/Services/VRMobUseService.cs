using System;
using Gothic.Core;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Inventory;
using Gothic.Core.Services.Vobs;
using Gothic.VR.Adapters.Vob;
using Gothic.VR.Adapters.Vob.Container;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services
{
    /// <summary>
    /// What a VR grab on a mob does (VRMobInteraction is the only caller): use it (MobInteractionService), a
    /// bookstand's page, a lidless container's loot and the dialog anchor next to the mob.
    /// </summary>
    public class VRMobUseService
    {
        [Inject] private readonly MobInteractionService _mobInteractionService;
        [Inject] private readonly DocService _docService;
        [Inject] private readonly InventoryTransferService _inventoryTransferService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VrLootService _vrLootService;

        private const string _mobDocumentPrefabPath = "Prefabs/UI/MobDocument";

        /// <summary>
        /// The player's head, null before the VR rig is set up.
        /// </summary>
        private Transform Head => _vrPlayerService.Rig?.Head;

        /// <summary>
        /// The hero grabbed a mob (wheel, lever, ...). The logic is platform neutral (MobInteractionService),
        /// only the dialog anchor next to the mob is VR specific. A lidless container only toggles its loot.
        /// isQuickLoot: the trigger was held while grabbing (VrLootService.IsQuickLootGrab) - a lidless container gives
        /// everything at once instead.
        /// </summary>
        public void HandleMobGrab(VobLoader loader, bool isQuickLoot = false)
        {
            if (TryToggleStaticContainerLoot(loader, isQuickLoot))
                return;

            if (TryCloseMobDocument(loader))
                return;

            _mobInteractionService.HandleMobGrab(loader, () => CreateMobDialogAnchor(loader),
                () => BeginMobDocument(loader));
        }

        /// <summary>
        /// A container without a lid (mummy) is a plain mob: the click shows/hides a loot backpack like a corpse.
        /// Chests with a lid (VRVobContainer) open physically. Quick loot: everything at once, an open loot closes - a
        /// locked one stays locked.
        /// </summary>
        private bool TryToggleStaticContainerLoot(VobLoader loader, bool isQuickLoot)
        {
            if (loader.Container?.Vob is not IContainer container || !container.IsLidlessContainer())
                return false;

            if (!loader.TryGetComponent<VRStaticContainerLoot>(out var loot))
                loot = loader.gameObject.AddComponent<VRStaticContainerLoot>();

            if (!isQuickLoot)
            {
                loot.Toggle(container, _inventoryTransferService.GetOwner(container), Head);
                return true;
            }

            if (container.IsLocked)
            {
                Logger.Log($"[VrLoot] Quick loot: '{container.Name}' is locked - nothing taken.", LogCat.VR);
                return true;
            }

            loot.Close();
            _vrLootService.TakeAll(_inventoryTransferService.GetOwner(container), loader.transform.position,
                container.Name);
            return true;
        }

        /// <summary>
        /// An open page (bookstand) closes on the next touch.
        /// </summary>
        private bool TryCloseMobDocument(VobLoader loader)
        {
            VRMobDocument openDocument = null;
            foreach (var document in loader.GetComponentsInChildren<VRMobDocument>())
            {
                // A nested VOB (own loader) owns its page.
                if (document.GetComponentInParent<VobLoader>(true) != loader)
                    continue;

                openDocument = document;
                break;
            }
            if (openDocument == null)
                return false;

            UnityEngine.Object.Destroy(openDocument.gameObject);
            Logger.Log($"[MobDialog] Closed the page of '{loader.name}'.", LogCat.Dialog);
            return true;
        }

        /// <summary>
        /// A page next to the mob for a Doc_Show of its "[onStateFunc]_S1" (bookstands) or of a choice in the dialog it
        /// opens (The Chronicles Of Myrtana's notice board: "Show the village map"). Only created if the script shows
        /// something, a new one replaces the old. The target goes with the mob's dialog (MobDialogEnded) - right after
        /// _S1 if it opens none.
        /// </summary>
        private Action BeginMobDocument(VobLoader loader)
        {
            var isShown = false;
            Func<GameObject> targetFactory = () =>
            {
                TryCloseMobDocument(loader);

                // worldPositionStays: a scaled mob doesn't scale the page.
                var documentGo = _resourceCacheService.TryGetPrefabObject(_mobDocumentPrefabPath, "_MobDocument",
                    loader.gameObject);
                if (documentGo == null)
                    return null;

                documentGo.GetComponent<VRMobDocument>().Init(loader, Head);
                isShown = true;
                Logger.Log($"[MobDialog] '{loader.name}' shows a page (Doc_Show).", LogCat.Dialog);
                return documentGo;
            };
            _docService.SetDocumentTarget(targetFactory);

            // Called after _S1 (MobInteractionService). Its dialog ends later (MobDialogEnded), or right away if
            // there is none (ReleaseUnusedMobDialogAnchor). Another mob's dialog ends the old one first.
            return () =>
            {
                void OnMobDialogEnded()
                {
                    GlobalEventDispatcher.MobDialogEnded.RemoveListener(OnMobDialogEnded);
                    _docService.ClearDocumentTarget(targetFactory);
                    if (isShown)
                        Logger.Log($"[MobDialog] '{loader.name}': its dialog ended, no more pages from it.",
                            LogCat.Dialog);
                }

                GlobalEventDispatcher.MobDialogEnded.AddListener(OnMobDialogEnded);
            };
        }

        /// <summary>
        /// Next to the mob on the player's left (= the mob's right, where NPC dialogs are), at eye height.
        /// </summary>
        private GameObject CreateMobDialogAnchor(VobLoader loader)
        {
            var head = Head != null ? Head : loader.transform;

            var bounds = new Bounds(loader.transform.position, Vector3.one * 0.5f);
            var hasBounds = false;
            foreach (var mobRenderer in loader.GetComponentsInChildren<Renderer>())
            {
                // VOBs nested below the mob have their own loader. One of Mroczne Tajemnice's (a Gothic 1 mod) anvils
                // has three more below it - the anchor landed hundreds of meters away ("hero farther than 5 m").
                if (mobRenderer.GetComponentInParent<VobLoader>(true) != loader)
                    continue;

                if (!hasBounds)
                {
                    bounds = mobRenderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(mobRenderer.bounds);
                }
            }

            var right = Vector3.ProjectOnPlane(head.right, Vector3.up).normalized;
            var position = bounds.center - right * (Mathf.Max(bounds.extents.x, bounds.extents.z) + 0.4f);
            position.y = head.position.y - 0.2f;

            var anchor = new GameObject("MobDialogAnchor");
            anchor.transform.position = position;
            new GameObject("DialogMenuRootPos").transform.SetParent(anchor.transform, false);
            return anchor;
        }
    }
}

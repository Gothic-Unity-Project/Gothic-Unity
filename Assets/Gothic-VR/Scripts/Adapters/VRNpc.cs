using Gothic.Core.Adapters.Npc;
using Gothic.Core.Adapters.UI.StatusBars;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.World;
using Gothic.Core;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.VR.Adapters.Npc;
using Gothic.VR.Services;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters
{
    public class VRNpc : MonoBehaviour
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly DialogService _dialogService;
        [Inject] private readonly NpcAiService _npcAiService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly PhysicsService _physicsService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VRPickpocketService _vrPickpocketService;
        [Inject] private readonly VrLootService _vrLootService;

        private const string _reachLayer = "Grabbable";

        private NpcContainer _npcData;
        private VRNpcLoot _npcLoot;
        private VrInteractable _interactable;
        private StatusBarAdapter _healthBar;

        private void Awake()
        {
            _npcData = GetComponentInParent<NpcLoader>().Npc.GetUserData();
            _npcLoot = GetComponent<VRNpcLoot>();
            _healthBar = GetComponentInChildren<StatusBarAdapter>(true);

            _interactable = VrInteractable.Find(this);
            AddReachTrigger();
            _interactable.Grabbed += OnGrabbed;
            _interactable.HoverEntered += OnHoverEnter;
            _interactable.HoverExited += OnHoverExit;
        }

        /// <summary>
        /// Rats and the like are touched up to the waist (NpcBodyBounds). The trigger is on the layer the hands feel.
        /// </summary>
        private void AddReachTrigger()
        {
            var root = GetComponentInParent<NpcLoader>().transform;
            var hitbox = root.GetComponentInChildren<NpcHitboxColliderAdapter>(true);
            if (hitbox == null)
                return;

            // Below the hitbox: it moves under the NPC's root with it.
            var trigger = new GameObject("ReachTrigger") { layer = LayerMask.NameToLayer(_reachLayer) };
            trigger.transform.SetParent(hitbox.transform, false);
            hitbox.ReachTrigger = trigger.AddComponent<BoxCollider>();
            hitbox.ReachTrigger.isTrigger = true;
            hitbox.ReachTrigger.enabled = false;
            _interactable.SetGrabTrigger(hitbox.ReachTrigger);
        }

        private void OnDestroy()
        {
            if (_interactable == null)
                return;

            _interactable.Grabbed -= OnGrabbed;
            _interactable.HoverEntered -= OnHoverEnter;
            _interactable.HoverExited -= OnHoverExit;
        }

        /// <summary>
        /// The NPC's health bar is only visible while a hand hovers over the NPC.
        /// </summary>
        private void OnHoverEnter(VrGrabArgs _)
        {
            if (_healthBar != null)
                _healthBar.EnableBar();
        }

        private void OnHoverExit(VrGrabArgs _)
        {
            if (_healthBar != null)
                _healthBar.DisableBar();
        }

        private void OnGrabbed(VrGrabArgs args)
        {
            if (_vrPlayerService.IsSpellActive)
            {
                Logger.Log($"[VRNpc] Grab on '{_npcData.Instance.GetName(NpcNameSlot.Slot0)}' ignored - a spell is active " +
                           "(targeting or telekinesis)", LogCat.VR);
                args.Interactable.ForceRelease();
                return;
            }

            // Pickpocketing: the grip was for the purse on his hip (or his pockets are open) - a talk
            // made the pockets vanish from the hand.
            if (_vrPickpocketService.IsTalkBlocked(_npcData))
            {
                Logger.Log($"[VRNpc] Grab on '{_npcData.Instance.GetName(NpcNameSlot.Slot0)}' ignored - pickpocketing",
                    LogCat.VR);
                args.Interactable.ForceRelease();
                return;
            }
            // The dead and the knocked out can be robbed - not a magically frozen NPC (IsDown).
            var isDown = _npcData.IsDown();

            if (isDown && _configService.Dev.EnableNpcLooting && _npcLoot != null)
            {
                // Trigger held while grabbing: quick loot - everything at once, no loot shown.
                if (_vrLootService.IsQuickLootGrab(args))
                    _npcLoot.TakeAll(_npcData);
                else
                    _npcLoot.Toggle(_npcData);
                // Grabbing turns physics on (VRPlayerItemAdapter); release immediately and freeze the corpse.
                // Select-only interactables (XRI) neither move the NPC nor turn its physics on.
                if (!args.Interactable.IsSelectOnly)
                {
                    args.Interactable.ForceRelease();
                    _physicsService.DisablePhysicsForNpc(_npcData.PrefabProps);
                }

                return;
            }

            // In a dialog or a scene (a trialogue, a cutscene, a script's lines around the hero: a talk would break it,
            // logged there) a click skips the line being said - whoever says it.
            if (_gameStateService.Dialogs.IsInDialog || _dialogService.IsTalkRefused(_npcData))
            {
                _dialogService.SkipCurrentDialogLine((_dialogService.GetTalking() ?? _npcData).Props);
            }
            else
            {
                _gameStateService.Dialogs.WasPlayerInitiated = true;
                _npcAiService.ExecutePerception(VmGothicEnums.PerceptionType.AssessTalk, _npcData.Props, _npcData.Instance, null, (NpcInstance)_gameStateService.GothicVm.GlobalHero);
            }

            // Talking is a click, not a grab: release (grabbing turns physics on) and keep a seated NPC kinematic.
            // Select-only interactables (XRI) don't move the NPC, so there's nothing to undo.
            if (args.Interactable.IsSelectOnly)
                return;

            args.Interactable.ForceRelease();
            if (_npcData.IsUsingMob())
                _physicsService.DisablePhysicsForNpc(_npcData.PrefabProps);
        }
    }
}

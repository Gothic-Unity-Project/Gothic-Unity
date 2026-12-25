using System.Linq;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using JetBrains.Annotations;
using MyBox;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class UseMob : AbstractWalkAnimationAction2
    {
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly MobAnimationService _mobAnimationService;
        [Inject] private readonly MobLockService _mobLockService;

        private VobContainer _mobContainer;
        private GameObject _slotGo;
        private Vector3 _destination;
        private string _mobsiScheme;

        private string _schemeName => Action.String0;
        private int _desiredState => Action.Int0;
        public bool IsStopUsingMob => _desiredState <= -1;

        // -1 is the not-in-use state; scripts may send any negative value to stop.
        private int TargetState => IsStopUsingMob ? -1 : _desiredState;

        private bool _isMobFoundButNotYetInitialized;
        private string _currentMobAnimation;


        public UseMob(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        public override void Start()
        {
            // NPC is already interacting with a Mob, we therefore assume it's a change of state (e.g. -1 to stop Mob usage)
            if (Props.BodyState == VmGothicEnums.BodyState.BsMobinteract || IsAlreadySittingOnSameMob())
            {
                _mobContainer = PrefabProps.CurrentInteractable;
                _slotGo = PrefabProps.CurrentInteractableSlot;
                _mobsiScheme = _mobContainer.Props.GetVisualScheme();

                // We already stand at the slot. Without this, Tick() would treat the unset
                // _destination (0,0,0) as walk target and never reach TickMobUsage().
                _destination = _slotGo.transform.position;
                IsDestReached = true;

                // Something (ClearState, AI_StandUp) may have reset it - B_AssessTalk checks BS_SIT to talk seated.
                if (TargetState >= 0)
                    SetBodyState();

                StartMobUseAnimation();
                return;
            }

            // Like the engine, a state below 0 only leaves the mob in use. The _End of a state whose routine changed
            // before the NPC got onto its mob (ZS_Smith_Anvil_End: AI_UseMob(BSANVIL, -1)) walked to the nearest one.
            if (IsStopUsingMob && !NpcContainer.IsUsingMob())
            {
                IsFinishedFlag = true;
                return;
            }

            // Else: We have a new animation where we seek the Mob before walking towards and executing action.
            var container = GetNearestMob();
            _mobContainer = container;
            _mobsiScheme = _mobContainer?.Props.GetVisualScheme();

            // No free Mobsi of this scheme within reach (e.g. all occupied by other NPCs).
            if (container == null || !container.Go)
            {
                IsFinishedFlag = true;
                return;
            }

            // A door with a pick lock opens only with its key (MobLockService) - the NPC stays where it is.
            if (container.Vob.IsDoor() && !_mobLockService.CanNpcOpen(container.Vob, NpcContainer))
            {
                IsFinishedFlag = true;
                return;
            }

            // Taken right away - the walk (StartNow) can start frames later and
            // another NPC must not pick the same mob meanwhile.
            PrefabProps.CurrentInteractable = container;
            
            if (container.Go.GetComponent<VobLoader>().IsLoaded)
                StartNow();
            else
                StartDelayed();
        }

        /// <summary>
        /// Sitting sets BsSit (not BsMobinteract), so a repeated AI_UseMob of a seated NPC searched the mob again and
        /// walked back to the slot. Same scheme + already in a mob state = just a state change.
        /// </summary>
        private bool IsAlreadySittingOnSameMob()
        {
            var current = PrefabProps.CurrentInteractable;
            return current != null && PrefabProps.CurrentInteractableSlot != null &&
                   Props.CurrentInteractableStateId >= 0 &&
                   current.Props.GetVisualScheme().EqualsIgnoreCase(Action.String0);
        }

        private void StartNow()
        {
            _isMobFoundButNotYetInitialized = false;

            var slot = GetNearestMobSlot();

            if (slot == null)
            {
                if (_mobContainer.Vob.IsDoor())
                    Logger.LogWarningOnce($"UseMob.DoorSlot.{_mobContainer.Vob.Name}",
                        $"[NpcDoor] No free slot (ZS_POS*) at door '{_mobContainer.Vob.Name}' " +
                        $"({_mobContainer.Vob.Visual?.Name}) - it isn't opened.", LogCat.Ai);
                // The reservation from Start goes - no free slot. Not a usage yet (state -1), so no ReleaseMob.
                if (Props.CurrentInteractableStateId == -1 && PrefabProps.CurrentInteractable == _mobContainer)
                    PrefabProps.CurrentInteractable = null;
                IsFinishedFlag = true;
                return;
            }

            _slotGo = slot;
            _destination = _slotGo.transform.position;

            PrefabProps.CurrentInteractable = _mobContainer;
            PrefabProps.CurrentInteractableSlot = _slotGo;

            // base.Start() checks the walk destination and may start the walk loop - it must only
            // run once _destination is set, and not at all when no slot was found.
            base.Start();
        }

        /// <summary>
        /// The body state of using the mob (e.g. BS_SIT on a bench). Set once the NPC is at the mob: the walk there
        /// ends with BS_STAND. Routine loops check it (ZS_Sit_Bench_Loop: !C_BodyStateContains(self, BS_SIT) ->
        /// AI_UseMob again), so with BS_STAND every NPC at a mob used it again on each loop pass.
        /// </summary>
        private void SetBodyState()
        {
            if (VmService.MobSit.Contains(_mobsiScheme))
                Props.BodyState = VmGothicEnums.BodyState.BsSit;
            else if (VmService.MobLie.Contains(_mobsiScheme))
                Props.BodyState = VmGothicEnums.BodyState.BsLie;
            else if (VmService.MobClimb.Contains(_mobsiScheme))
                Props.BodyState = VmGothicEnums.BodyState.BsClimb;
            else if (VmService.MobNotInterruptable.Contains(_mobsiScheme))
                Props.BodyState = VmGothicEnums.BodyState.BsMobinteract;
            else
                Props.BodyState = VmGothicEnums.BodyState.BsMobinteractInterrupt;
        }

        /// <summary>
        /// We need to wait until it's there...
        /// </summary>
        private void StartDelayed()
        {
            _isMobFoundButNotYetInitialized = true;
        }
        
        public override void Tick()
        {
            if (_isMobFoundButNotYetInitialized)
            {
                if (!_mobContainer.Go.GetComponent<VobLoader>().IsLoaded)
                {
                    return;
                }
                else
                {
                    StartNow();
                }
            }

            
            if (IsDestReached)
            {
                TickMobUsage();
            }
            else
            {
                base.Tick();
            }
        }

        private void TickMobUsage()
        {
            if (PrefabProps.AnimationSystem.IsPlaying(_currentMobAnimation))
                return;

            // A finished transition moves the state one step toward the target (e.g. S1 -> S0 -> Stand when stopping).
            if (Props.CurrentInteractableStateId != TargetState)
                UpdateState();

            // If we arrived at the Mobsi, we will further execute the transitions step-by-step until demanded state is reached.
            if (Props.CurrentInteractableStateId != TargetState)
            {
                PlayTransitionAnimation();
                return;
            }

            // Mobsi isn't in use any longer
            if (Props.CurrentInteractableStateId == -1)
            {
                _npcService.ReleaseMob(NpcContainer);
                Props.CurrentItem = -1;

                PhysicsService.EnablePhysicsForNpc(PrefabProps);
            }
            // Loop Mobsi animation until the same UseMob with -1 is called.
            else
            {
                // Loop animations carry the slot position as well (e.g. s_Bed_Front_S1 vs. s_Cauldron_S1).
                var animName = GetMobAnimationName(tag => MobStateNames.GetUserLoopName(_mobsiScheme, tag, TargetState));
                PrefabProps.AnimationSystem.PlayAnimation(animName);
            }

            IsFinishedFlag = true;
        }

        /// <summary>
        /// The mob the NPC ran into (B_MoveMob: the door in its way), else the nearest free one of the scheme.
        /// </summary>
        [CanBeNull]
        private VobContainer GetNearestMob()
        {
            var detected = _npcHelperService.GetDetectedMob(NpcContainer, Action.String0);
            if (detected != null && detected.Vob.IsDoor())
                return detected;

            var pos = NpcGo.transform.position;
            return VobService.GetFreeInteractableWithin10M(pos, Action.String0, NpcContainer);
        }

        [CanBeNull]
        private GameObject GetNearestMobSlot()
        {
            if (_mobContainer == null)
                return null;

            var pos = NpcGo.transform.position;
            var slot = VobService.GetNearestFreeSlot(_mobContainer, pos, NpcContainer);

            return slot;
        }

        /// <summary>
        /// Only the walk to the mob stops. Once there, the NPC goes on using it, like in the engine.
        /// </summary>
        public override void StopImmediately()
        {
            if (!IsDestReached)
                base.StopImmediately();
        }

        protected override void OnDestinationReached()
        {
            base.OnDestinationReached();
            
            StartMobUseAnimation();
        }

        private void StartMobUseAnimation()
        {
            // Place item for Mobsi usage in hand - if needed. Will be "spawned" via animation >EventType.ItemInsert< later.
            var itemName = _mobContainer.VobAs<IInteractiveObject>().Item;
            if (itemName.NotNullOrEmpty())
            {
                var item = VmCacheService.TryGetItemData(itemName);
                Props.CurrentItem = item!.Index;
            }
            
            PhysicsService.DisablePhysicsForNpc(PrefabProps);

            // Stopping (-1) keeps the mob's body state until the NPC stands again (TickMobUsage()).
            if (!IsStopUsingMob)
                SetBodyState();

            // The slot is where the NPC stands in front of the mob - the transition animation's root motion moves it
            // onto the seat (OpenGothic: same). Routines call AI_UseMob(BENCH, 1) again and again: snapping back to
            // the slot then pulled the seated NPC off the bench into the air in front of it.
            if (Props.CurrentInteractableStateId == -1)
                NpcGo.transform.SetPositionAndRotation(_slotGo.transform.position, _slotGo.transform.rotation);

            // Already in the demanded state (e.g. a repeated AI_UseMob with the same state):
            // TickMobUsage() will replay the loop animation and finish without a transition.
            if (Props.CurrentInteractableStateId != TargetState)
                PlayTransitionAnimation();
        }

        /// <summary>
        /// Like OpenGothic, the slot position (FRONT/BACK) is only part
        /// of the name when the model has such an animation - beds have t_Bed_Back_S0_2_S1, the saw, repair spot and roast
        /// spit only t_BaumSaege_S0_2_S1. A pirate at the saw stood next to it (S_BAUMSAEGE_BACK_S1 not found).
        /// </summary>
        private string GetMobAnimationName(System.Func<string, string> format)
        {
            var positionTag = GetSlotPositionTag(_slotGo.name);
            var animName = format(positionTag);
            if (positionTag == "_" ||
                PrefabProps.AnimationSystem.HasAnimation(animName))
                return animName;

            var withoutPosition = format("_");
            return PrefabProps.AnimationSystem.HasAnimation(withoutPosition) ? withoutPosition : animName;
        }

        private string GetSlotPositionTag(string name)
        {
            if (name.EndsWithIgnoreCase("_FRONT"))
            {
                return "_FRONT_";
            }

            if (name.EndsWithIgnoreCase("_BACK"))
            {
                return "_BACK_";
            }

            return "_";
        }

        protected override Vector3 GetWalkDestination()
        {
            return _destination;
        }

        // The walk goes into the mob on purpose (its slot lies in the mob's collider, the root motion's wall slide is
        // off for it too) - being slowed down at the mob is no obstacle. The engine's GT_Point would climb.
        protected override bool IsBlockedByObstacles => false;

        protected override bool IsLeavingDoorFirst => false;

        /// <summary>
        /// One step towards the target state. Leaving a door (-1), the NPC steps out of its open state at once when its
        /// model has T_DOOR_FRONT_S1_2_STAND (OpenGothic canQuitAtState) - through S0 it would shut the door again
        /// (G2's B_MoveMob: "NSC muss sich am Mobsi abmelden, da sonst die Tuer wieder zu geht"). OpenGothic does it
        /// for every mob; ours keep stepping through each state (sitting, smithing) until that is played through.
        /// </summary>
        private int GetNextState(int current)
        {
            if (TargetState < 0 && current > 0 && _mobContainer != null && _mobContainer.Vob.IsDoor())
            {
                var quitName = GetMobAnimationName(tag =>
                    MobStateNames.GetUserTransitionName(_mobsiScheme, tag, current, TargetState));
                if (PrefabProps.AnimationSystem.HasAnimation(quitName))
                    return TargetState;

                var npcName = NpcContainer.Instance?.GetName(ZenKit.Daedalus.NpcNameSlot.Slot0);
                Logger.LogWarningOnce($"UseMob.DoorQuit.{quitName}",
                    $"[NpcDoor] No {quitName} ({npcName}): it steps back through the shut state.", LogCat.Ai);
            }

            return current + (TargetState > current ? +1 : -1);
        }

        /// <summary>
        /// The first step (-1 -> 0) of opening a door is the NPC's reach for the handle: it neither swings the leaf
        /// nor writes the state. A door already open (by the hero, another NPC at the same door) stays open instead of
        /// swinging shut and open again; a shut one reads 0 either way. AI_UseMob(DOOR, 0) still shuts an open door.
        /// </summary>
        private bool IsReachingToOpenDoor(int from, int to)
        {
            return from < 0 && to == 0 && TargetState > 0 && _mobContainer != null && _mobContainer.Vob.IsDoor();
        }

        private void UpdateState()
        {
            var previous = Props.CurrentInteractableStateId;
            Props.CurrentInteractableStateId = GetNextState(previous);
            var step = Props.CurrentInteractableStateId > previous ? +1 : -1;

            // Like Gothic, the mob keeps the state its user left it in (e.g. a wheel turned by a guard), for
            // Wld_GetMobState() and save games. -1 means the NPC isn't using it anymore. A door's reach for the
            // handle doesn't shut it (IsReachingToOpenDoor).
            if (IsReachingToOpenDoor(previous, Props.CurrentInteractableStateId))
            {
                if (_mobContainer.MobState > 0)
                    Logger.Log($"[NpcDoor] {NpcContainer.Instance?.GetName(ZenKit.Daedalus.NpcNameSlot.Slot0)} " +
                               $"uses door '{_mobContainer.Vob.Name}', already open - it stays open.", LogCat.Ai);
            }
            else if (Props.CurrentInteractableStateId >= 0 && _mobContainer != null)
                _mobContainer.MobState = Props.CurrentInteractableStateId;

            if (_mobContainer == null)
                return;

            // If this mob is linked to a mover (e.g. VWHEEL -> gate), activate it.
            var target = _mobContainer.VobAs<IInteractiveObject>()?.Target;
            if (!string.IsNullOrEmpty(target))
                TriggerLinkedMover(target, step > 0);
        }

        private void TriggerLinkedMover(string targetName, bool opening)
        {
            if (!VobService.TryGetMover(targetName, out var moverContainer) || moverContainer?.Go == null)
                return;

            var moverAdapter = moverContainer.Go.GetComponentInChildren<MoverAdapter>();
            if (moverAdapter == null)
                return;

            if (opening) moverAdapter.Open();
            else moverAdapter.Close();
        }

        private void PlayTransitionAnimation()
        {
            var current = Props.CurrentInteractableStateId;
            var next = GetNextState(current);

            // -1 is the not-in-use state and is named STAND inside the animations (MobStateNames, lookups ignore case).
            // Both directions exist as own animations (e.g. t_Cauldron_Stand_2_S0, t_Cauldron_S0_2_S1, t_Cauldron_S1_2_S0).
            var animName = GetMobAnimationName(tag => MobStateNames.GetUserTransitionName(_mobsiScheme, tag, current, next));

            _currentMobAnimation = animName;
            PrefabProps.AnimationSystem.PlayAnimation(animName);

            // Like the engine, the mob plays its own transition with the user's (the anvil's sparks, a turning wheel).
            if (!IsReachingToOpenDoor(current, next))
                _mobAnimationService.OnStateChanged(_mobContainer, NpcContainer, current, next);
        }
    }
}

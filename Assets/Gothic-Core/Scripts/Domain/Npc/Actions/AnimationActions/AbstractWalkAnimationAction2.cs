using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public abstract class AbstractWalkAnimationAction2 : AbstractAnimationAction
    {
        protected Transform NpcTransform => NpcGo.transform;
        protected bool IsDestReached;
        // Only NpcWaterService sets Chest for NPCs - and only for models with swim animations.
        private bool IsSwimming => Vob.AiHuman.WaterLevel == (int)ZenGineConst.WaterLevel.Chest;

        // Name of the animation StartWalk() actually played. StopWalk() must stop exactly this one:
        // recalculating the name would stop the wrong animation when walk/fight mode changed mid-walk
        // (e.g. via an immediately executed AI_SetWalkmode), leaving the walk loop sliding the NPC forever.
        private string _startedWalkAnimationName;
        // Water level the walk animation was picked for (wading/swimming loops differ, see NpcWaterService).
        private int _startedWaterLevel;

        // Ladders on the way: like the engine, a waypoint on another height is
        // reached over a ladder nearby - walk to its end, climb, walk on.
        [Inject] private readonly NpcNavMeshService _npcNavMeshService;
        [Inject] private readonly INpcJumpFallFactory _npcJumpFallFactory;
        [Inject] private readonly NpcAiService _npcAiService;
        [Inject] private readonly NpcService _npcService;
        private const float _ladderMinHeightDifference = 1.5f;
        private const float _ladderReachedDistance = 0.6f;
        private const float _ladderCheckInterval = 0.5f;
        private Vector3? _ladderStart;
        private Vector3 _ladderEnd;
        private float _nextLadderCheckTime;
        private bool _isPausedByJumpFall;
        // Can't get past an obstacle (NpcWalkObstacleDomain): standing while it still wants to go that way.
        private bool _isHeldByObstacle;

        protected AbstractWalkAnimationAction2(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        /// <summary>
        /// Falling, landing or climbing - the walk waits meanwhile.
        /// </summary>
        protected bool IsJumpingOrFalling => _npcJumpFallFactory.Get(NpcContainer)?.IsBusy == true;

        /// <summary>
        /// Height of the NPC's root above its feet while standing.
        /// </summary>
        protected float RestHeight => PrefabProps.AnimationSystem.RestRootHeight;

        protected virtual void OnDestinationReached()
        {
            StopWalk();
        }

        /// <summary>
        /// We need to define the final destination spot within overriding class.
        /// </summary>
        protected abstract Vector3 GetWalkDestination();

        /// <summary>
        /// What the engine calls this walk (its goto hint): decides whether an obstacle is climbed (NpcGoToHint).
        /// </summary>
        protected virtual NpcGoToHint GoToHint => NpcGoToHint.Way;

        /// <summary>
        /// False: the walk ignores obstacles (a mob is walked into on purpose).
        /// </summary>
        protected virtual bool IsBlockedByObstacles => true;

        /// <summary>
        /// The NPC can't get past an obstacle (NpcWalkObstacleDomain logged why). Default: it stands where it is
        /// while it still wants to go that way, then walks again - the action goes on, like the engine's.
        /// </summary>
        protected virtual void OnBlockedByObstacle()
        {
            StopWalk();
            _isHeldByObstacle = true;
        }

        /// <summary>
        /// False: the walk goes to the mob the NPC uses (UseMob), it doesn't leave it first.
        /// </summary>
        protected virtual bool IsLeavingDoorFirst => true;

        public override void Start()
        {
            base.Start();

            // Like the engine's goto (setInteraction(nullptr)), an NPC still at a door it opened leaves it: G1's
            // B_MoveMob never sends AI_UseMob(DOOR, -1). The door stays open.
            if (IsLeavingDoorFirst && NpcContainer.IsUsingMob() && PrefabProps.CurrentInteractable.Vob.IsDoor())
            {
                _npcService.ReleaseMob(NpcContainer);
                // Blends out the door's S_DOOR_*_S1 loop (like AI_StandUp).
                PrefabProps.AnimationSystem.PlayIdleAnimation();
            }

            // NPCs spawn on top of a WP. We need to inform the implementing class to act (e.g. alter destination WP)
            if (IsDestinationReached())
            {
                OnDestinationReached();

                // Already at the final destination (e.g. a FP_ROAM FreePoint right next to the NPC):
                // never start the walk loop - nobody would stop it again and its root motion
                // would slide the NPC around (visible e.g. on roaming Molerats).
                // IsDestReached covers subclasses which continue at the spot without finishing
                // (e.g. UseMob playing its transition animation) - the walk loop would blend
                // that animation out again. Only a multi-stop route (GoToWp) resets the flag
                // and walks on.
                if (IsFinishedFlag || IsDestReached)
                    return;
            }

            StartWalk();
        }

        public override void Tick()
        {
            base.Tick();

            if (IsFinishedFlag)
            {
                return;
            }

            RefreshWalkAnimationForWater();

            var jumpFall = _npcJumpFallFactory.Get(NpcContainer);
            if (HandleJumpFallAndLadders(jumpFall))
                return;

            // Do not rotate when a destination is reached this frame. Either rotate next frame (e.g. GoToWP.nextRoute)
            // or stop it fully.
            if (IsDestinationReached())
            {
                OnDestinationReached();
                return;
            }

            // GetWalkDestination isn't free (GoToNpc eases its approach direction on each call): once for both.
            var toDestination = (_ladderStart ?? GetWalkDestination()) - NpcTransform.position;
            if (!HandleObstacle(jumpFall, toDestination))
                TurnTowards(toDestination);
        }

        /// <summary>
        /// Gets past what blocks the walk (NpcWalkObstacleDomain): climbs it, walks along it, or stands. True while it
        /// steers or stands itself - no turn to the destination then.
        /// </summary>
        private bool HandleObstacle(INpcJumpFall jumpFall, Vector3 toDestination)
        {
            if (!IsBlockedByObstacles || _startedWalkAnimationName == null || jumpFall == null)
                return false;

            var block = Props.WalkBlock;
            var now = Time.time;
            var position = NpcTransform.position;
            if (_isHeldByObstacle)
            {
                if (NpcWalkObstacleDomain.IsHeld(block, GoToHint, position, toDestination, now))
                    return true;

                _isHeldByObstacle = false;
                StartWalk();
                return false;
            }

            var speed = NpcWalkObstacleDomain.IsSampleDue(block, now)
                ? PrefabProps.AnimationSystem.GetMovementSpeed(_startedWalkAnimationName)
                : 0f;
            switch (NpcWalkObstacleDomain.Tick(block, jumpFall, GoToHint, NpcContainer,
                        position, NpcTransform.forward, toDestination, speed, now))
            {
                case NpcWalkObstacleDomain.Step.Climbing:
                    _isPausedByJumpFall = true;
                    return true;
                case NpcWalkObstacleDomain.Step.Sliding:
                    TurnTowards(block.SlideDirection);
                    return true;
                case NpcWalkObstacleDomain.Step.Door:
                    // The scripts may take over (B_MoveMob clears the queue and opens the door): this walk is over.
                    _npcAiService.PerceiveDoorInTheWay(NpcContainer, block.StopDoor);
                    if (Props.CurrentAction != this)
                        return true;
                    OnBlockedByObstacle();
                    return true;
                case NpcWalkObstacleDomain.Step.Stopped:
                    OnBlockedByObstacle();
                    return true;
                default:
                    return false;
            }
        }

        protected virtual void StartWalk()
        {
            PhysicsService.EnablePhysicsForNpc(PrefabProps);

            var walkMode = (VmGothicEnums.WalkMode)Vob.AiHuman.WalkMode;
            Props.BodyState = walkMode == VmGothicEnums.WalkMode.Walk
                ? VmGothicEnums.BodyState.BsWalk
                : VmGothicEnums.BodyState.BsRun;
            if (IsSwimming)
                Props.BodyState = VmGothicEnums.BodyState.BsSwim;

            _startedWaterLevel = Vob.AiHuman.WaterLevel;
            _startedWalkAnimationName = AnimationService.GetAnimationName(VmGothicEnums.AnimationType.Move, NpcContainer);
            PrefabProps.AnimationSystem.PlayAnimation(_startedWalkAnimationName);
        }

        /// <summary>
        /// Npc_ClearAIQueue stops a walk like the engine: the walk animation ends, the NPC stands where it is.
        /// </summary>
        public override void StopImmediately()
        {
            StopWalk();
            base.StopImmediately();
        }

        protected virtual void StopWalk()
        {
            PhysicsService.EnablePhysicsForNpc(PrefabProps);
            Props.BodyState = IsSwimming ? VmGothicEnums.BodyState.BsSwim : VmGothicEnums.BodyState.BsStand;

            if (_startedWalkAnimationName != null)
            {
                PrefabProps.AnimationSystem.StopAnimation(_startedWalkAnimationName);
            }
        }

        /// <summary>
        /// Walked into (or out of) water mid-walk: wade/swim loop instead of the walk loop and back.
        /// </summary>
        private void RefreshWalkAnimationForWater()
        {
            if (_startedWalkAnimationName == null || IsDestReached || _isHeldByObstacle ||
                Vob.AiHuman.WaterLevel == _startedWaterLevel)
                return;

            PrefabProps.AnimationSystem.StopAnimation(_startedWalkAnimationName);
            StartWalk();
        }

        /// <summary>
        /// True while falling/climbing (the walk waits) or right when a ladder climb starts.
        /// </summary>
        private bool HandleJumpFallAndLadders(INpcJumpFall jumpFall)
        {
            if (jumpFall == null)
                return false;

            if (jumpFall.IsBusy)
            {
                _isPausedByJumpFall = true;
                return true;
            }
            if (_isPausedByJumpFall)
            {
                _isPausedByJumpFall = false;
                _isHeldByObstacle = false;
                _ladderStart = null;
                StartWalk();
            }

            if (_ladderStart == null && Time.time >= _nextLadderCheckTime)
            {
                _nextLadderCheckTime = Time.time + _ladderCheckInterval;
                var destination = GetWalkDestination();
                var feet = NpcTransform.position - Vector3.up * RestHeight;
                if (Mathf.Abs(destination.y - feet.y) > _ladderMinHeightDifference &&
                    _npcNavMeshService.TryFindLadderRoute(feet, destination, out var start, out var end))
                {
                    _ladderStart = start;
                    _ladderEnd = end;
                }
            }

            if (_ladderStart == null)
                return false;

            var toLadder = _ladderStart.Value - NpcTransform.position;
            toLadder.y = 0f;
            if (toLadder.magnitude > _ladderReachedDistance)
                return false; // walk on towards the ladder (HandleRotation steers there)

            var ladderStart = _ladderStart.Value;
            _ladderStart = null;
            if (!jumpFall.TryStartLadder(ladderStart, _ladderEnd))
                return false;

            _isPausedByJumpFall = true;
            return true;
        }

        private bool IsDestinationReached()
        {
            // On the way to a ladder the waypoint above/below isn't reached yet, even if it's right overhead.
            if (_ladderStart != null)
                return false;

            var npcPos = NpcTransform.position;
            var walkPos = GetWalkDestination();
            var npcDistPos = new Vector3(npcPos.x, walkPos.y, npcPos.z);

            var distance = Vector3.Distance(npcDistPos, walkPos);

            // FIXME - Scorpio is above FP, but values don't represent it.
            if (distance < Constants.NpcDestinationReachedThreshold)
            {
                IsDestReached = true;
            }

            return IsDestReached;
        }

        protected void HandleRotation()
        {
            TurnTowards((_ladderStart ?? GetWalkDestination()) - NpcTransform.position);
        }

        private void TurnTowards(Vector3 direction)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return;

            var destinationRotation = Quaternion.LookRotation(direction);
            NpcTransform.rotation = Quaternion.RotateTowards(NpcTransform.rotation, destinationRotation,
                Time.deltaTime * Constants.NpcRotationSpeed);
        }
    }
}

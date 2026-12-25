using Gothic.Core.Const;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Npc
{
    /// <summary>
    /// V1: NPCs fall off ledges, climb onto ledges and slide down steep slopes like the engine.
    /// - Falling: no ground within STEP_HEIGHT below the feet -> S_FALLDN (S_FALL when deeper), the direction and speed
    ///   of the run are kept (no steering in the air), landing T_FALLDN_2_STAND or T_FALL_2_FALLEN + T_FALLEN_2_STAND.
    ///   Fall damage like the engine: FALLDOWN_DAMAGE per meter above FALLDOWN_HEIGHT (Species.d), minus PROT_FALL.
    /// - Climbing (NpcLedgeClimb): a chasing NPC climbs a ledge in front between STEP_HEIGHT and JUMPMID_HEIGHT with
    ///   the JumpUpLow/JumpUpMid animations (only if the model has them), a NavMesh ladder link with the ladder ones.
    /// - Sliding (NpcSlopeSlide, the guild's SLIDE_ANGLE): down or across steep ground with S_SLIDE / S_SLIDEB, until
    ///   walkable ground (it walks on), a block, or an edge (it falls).
    /// Can't move any more (dead, unconscious, swimming - NpcFallDomain.CanMove): a fall still lands and a climb still
    /// reaches its end (nobody hangs in the air), a slide ends at once (it's on the ground) - with no more of our
    /// animations, the death or the swimming takes over. Dead and unconscious bodies stay kinematic (their domains
    /// made them so), all others get their physics back.
    /// Lives on the NPC (added on demand), not in an AI action: ZS_Attack_Loop clears the AI queue every ~2 s, an action
    /// would leave the NPC hanging in the air.
    /// - Ground without physics: an animation's root motion on a kinematic body (every action but a walk, a fight's
    ///   strafe or jump back too) follows the ground within STEP_HEIGHT and stops at higher ground, like the engine
    ///   (OpenGothic MoveAlgo::tick: tryMove, then the ground under the new position).
    /// Not saved - a loaded NPC stands on the ground anyway. Falling 100 m without ground or with no ground within the
    /// rest of those 100 m below (through the world), it returns to its waypoint (NpcService.ReturnLostNpcToWayPoint).
    /// Culled while falling (out of the hero's range), the fall ends: the NPC shows up at its waypoint again.
    /// The rules live elsewhere: climbing values and the ledge probe in LedgeService, falling in NpcFallDomain, sliding
    /// in SlopeSlideDomain. This class keeps the state switch, the fall and the landing; its workers do the rest: the
    /// slide NpcSlopeSlide, the climbs NpcLedgeClimb, the landing's and climbs' animations NpcAnimationSequence, what
    /// they all ask of the body (rest height, guild values, ground below, physics) NpcMoveBody.
    /// Disabled while nothing happens (standing, far from the hero); Get/Wake enable it again when the NPC walks, attacks,
    /// is hit or pushed.
    /// </summary>
    public class NpcJumpFall : MonoBehaviour, INpcJumpFall
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly NpcService _npcService;

        private const float _maxFallSpeedH = 6f;
        private const float _outOfWorldFallHeight = 100f;
        // While falling, every this often one ray looks for ground within the rest of _outOfWorldFallHeight below: none
        // is below the world. Without it the NPC was culled (NpcCullingDistance 50 m) long before it fell 100 m.
        private const float _lostCheckSeconds = 0.25f;
        // A thin ray slips through the seam between two floor meshes (NpcMoveBody.TryGetGround): a sphere doesn't.
        private const float _lostProbeRadius = 0.15f;
        // At most one "[NpcJumpFall] ... stops at higher ground" line per NPC this often.
        private const float _groundBlockLogSeconds = 8f;
        // Unloaded vobs (bridges, platforms) far from the hero have no colliders yet - nobody falls through them there.
        private const float _fallCheckMaxHeroDistance = 40f;
        // Standing (or far from the hero) this long: the component sleeps until Get/Wake.
        private const float _sleepAfterIdleSeconds = 1f;
        // Moved further than this in one frame: placed (a re-enable, a return to the waypoint), no root motion - the
        // ground follow doesn't move it back.
        private const float _placedMinDistance = 1f;

        private enum State
        {
            None,
            Falling,
            Landing,
            Climbing,
            Sliding
        }

        private NpcContainer _npc;
        private NpcMoveBody _body;
        private NpcSlopeSlide _slide;
        private NpcAnimationSequence _sequence;
        private NpcLedgeClimb _climb;
        private State _state;
        private Vector3 _previousPosition;
        private bool _hasPreviousPosition;
        private float _idleTime;

        // Falling
        private Vector3 _fallVelocityH;
        private float _fallVelocityY;
        private float _fallStartFeetY;
        private Vector3 _fallStartPosition;
        private string _fallAnimName;
        private float _lostCheckTimer;
        private float _nextGroundBlockLogTime;
        // Thrown by a spell - lands lying and gets up.
        private bool _isThrown;

        public bool IsBusy => _state != State.None;

        public static NpcJumpFall Get(NpcContainer npc)
        {
            if (npc?.Go == null)
                return null;

            if (!npc.Go.TryGetComponent<NpcJumpFall>(out var jumpFall))
                jumpFall = npc.Go.AddComponent<NpcJumpFall>();
            if (jumpFall._npc != npc)
                jumpFall.Bind(npc);
            jumpFall.WakeUp();
            return jumpFall;
        }

        /// <summary>
        /// Something moved the NPC (a hit, a push): check for a fall again. Never adds the component.
        /// </summary>
        public static void Wake(GameObject npcGo)
        {
            if (npcGo != null && npcGo.TryGetComponent<NpcJumpFall>(out var jumpFall))
                jumpFall.WakeUp();
        }

        private void WakeUp()
        {
            _idleTime = 0f;
            if (enabled)
                return;

            // Its last position is from before it slept: the NPC may have been placed elsewhere since.
            _hasPreviousPosition = false;
            enabled = true;
        }

        private void Awake()
        {
            this.Inject();
        }

        /// <summary>
        /// Culled (NpcMeshCullingDomain deactivates the NPC) while falling, sliding or climbing: the move ends without
        /// animations - the NPC shows up at its waypoint again (AiHandler.ReEnableNpc) or, without a routine, where it
        /// was, with its physics back. Sleeping (enabled = false) keeps the object active: nothing ends then.
        /// </summary>
        private void OnDisable()
        {
            if (_state == State.None || gameObject.activeInHierarchy || _npc?.PrefabProps?.AnimationSystem == null)
                return;

            Logger.Log($"[NpcJumpFall] {_body.Name} culled while {_state} - the move ends.", LogCat.Ai);
            Finish(isIdlePlayed: false);
        }

        private void Bind(NpcContainer npc)
        {
            _npc = npc;
            _body = new NpcMoveBody(npc, transform).Inject();
            _slide = new NpcSlopeSlide(_body);
            _sequence = new NpcAnimationSequence(_body);
            _climb = new NpcLedgeClimb(_body, _sequence).Inject();
        }

        private void Update()
        {
            if (_npc?.PrefabProps?.AnimationSystem == null)
                return;

            switch (_state)
            {
                case State.None:
                    if (CheckFall())
                        _idleTime = 0f;
                    else if ((_idleTime += Time.deltaTime) >= _sleepAfterIdleSeconds)
                        enabled = false;
                    break;
                case State.Falling:
                    TickFall();
                    break;
                case State.Landing:
                    _sequence.Tick(Time.deltaTime);
                    if (_sequence.IsDone)
                        Finish();
                    break;
                case State.Climbing:
                    if (_climb.Tick())
                        Finish();
                    break;
                case State.Sliding:
                    TickSlide();
                    break;
            }

            _previousPosition = transform.position;
            _hasPreviousPosition = true;
        }

        private float RestHeight => _body.RestHeight;

        private bool CanMove() => _body.CanMove();

        /// <summary>
        /// Walked off a ledge: start falling. False if the NPC stands still or isn't checked (far from the hero,
        /// swimming, dead...) - then the component may go to sleep.
        /// </summary>
        private bool CheckFall()
        {
            if (!_hasPreviousPosition || RestHeight <= 0f)
                return false;

            // The slide's steep time counts only while it moves over steep ground - not in bursts with breaks between.
            if (!CanMove() || !IsNearHero())
            {
                _slide.Hold();
                return false;
            }

            // Only NPCs that move walk off a ledge (an idle NPC on a vob that isn't loaded yet must not drop).
            var moved = transform.position - _previousPosition;
            moved.y = 0f;
            if (moved.sqrMagnitude < 0.0001f)
            {
                _slide.Rest();
                return false;
            }

            if (_body.TryGetGround(transform.position, out var ground))
            {
                if (_body.IsKinematic && !FollowGround(ground, moved))
                    return true;
                if (_slide.TryStart(ground, moved))
                    Enter(State.Sliding);
                return true;
            }

            StartFall(moved / Mathf.Max(Time.deltaTime, 0.001f));
            return true;
        }

        /// <summary>
        /// A kinematic body (AbstractAnimationAction.Start: every action but a walk - a fight's strafe, jump back,
        /// attack or run) has no capsule that steps it up or keeps it out of the ground: the move keeps to the ground
        /// within STEP_HEIGHT, up or down; ground higher than a step under it (a ledge, a rock) stops the move where it
        /// was - like the engine (OpenGothic MoveAlgo::tick: the ground under the new position, else onMoveFailed). A
        /// bandit's strafe went into a rising cliff until his hips were below it: the ground ray found nothing, and he
        /// fell through the world. False when the move was stopped. Mob interactions walk into their mob on purpose.
        /// </summary>
        private bool FollowGround(RaycastHit ground, Vector3 moved)
        {
            if (_npc.PrefabProps.CurrentInteractable != null)
                return true;

            // Placed this frame (AiHandler.ReEnableNpc, NpcService.ReturnLostNpcToWayPoint): x/z back to where it was
            // would undo that.
            if (moved.magnitude > _placedMinDistance)
            {
                Logger.Log($"[NpcJumpFall] {_body.Name} placed {moved.magnitude:F1} m away - no ground follow this " +
                           "frame.", LogCat.Ai);
                return true;
            }

            var rise = ground.point.y - _body.Feet.y;
            var stepHeight = _body.Rules.StepHeight;
            if (rise > stepHeight)
            {
                transform.position = new Vector3(_previousPosition.x, transform.position.y, _previousPosition.z);
                if (Time.time >= _nextGroundBlockLogTime)
                {
                    _nextGroundBlockLogTime = Time.time + _groundBlockLogSeconds;
                    Logger.Log($"[NpcJumpFall] {_body.Name} stops at higher ground ({rise:F2} m, step " +
                               $"{stepHeight:F2} m) - no physics move climbs it.", LogCat.Ai);
                }
                return false;
            }

            if (Mathf.Abs(rise) > 0.001f)
                transform.position += Vector3.up * rise;
            return true;
        }

        private void Enter(State state)
        {
            enabled = true;
            _state = state;
        }

        /// <summary>
        /// Can't move any more: the slide ends at once (it's on the ground). Off an edge it falls on with the slide's
        /// speed.
        /// </summary>
        private void TickSlide()
        {
            if (!CanMove())
            {
                _slide.Stop("can't move");
                Finish();
                return;
            }

            switch (_slide.Tick(out var fallVelocity))
            {
                case SlopeSlideEvent.LostGround:
                    StartFall(new Vector3(fallVelocity.x, 0f, fallVelocity.z));
                    _fallVelocityY = Mathf.Min(fallVelocity.y, 0f);
                    break;
                case SlopeSlideEvent.Stopped:
                case SlopeSlideEvent.Blocked:
                    Finish();
                    break;
            }
        }

        private bool IsNearHero()
        {
            var hero = _gameStateService.GothicVm?.GlobalHero as ZenKit.Daedalus.NpcInstance;
            var heroGo = hero?.GetUserData()?.Go;
            return heroGo != null &&
                   Vector3.Distance(heroGo.transform.position, transform.position) < _fallCheckMaxHeroDistance;
        }

        private void StartFall(Vector3 velocityH)
        {
            Enter(State.Falling);
            _fallVelocityH = Vector3.ClampMagnitude(velocityH, _maxFallSpeedH);
            _fallVelocityY = 0f;
            _fallStartFeetY = transform.position.y - RestHeight;
            _fallStartPosition = transform.position;
            _lostCheckTimer = 0f;
            _npc.Props.BodyState = VmGothicEnums.BodyState.BsFall;

            _body.TakeOver();
            _fallAnimName = FallPose.FallDown;
            _body.PlayIfExists(_fallAnimName);

            Logger.Log($"[NpcJumpFall] {_body.Name} falls (speed {_fallVelocityH.magnitude:F1} m/s) at " +
                       $"{_fallStartPosition}.", LogCat.Ai);
        }

        /// <summary>
        /// Windfist/Stormfist (DAM_FLY, OpenGothic MoveAlgo::accessDamFly) throw the
        /// NPC away - it flies with the given speed, lands lying (T_FALL_2_FALLEN) and gets up (T_FALLEN_2_STAND).
        /// Landing lower than it started hurts like any fall (off a ledge into the depth).
        /// </summary>
        public bool TryThrow(Vector3 velocityH, float velocityY)
        {
            if (_state != State.None || !CanMove() || RestHeight <= 0f)
                return false;

            StartFall(Vector3.zero);
            _fallVelocityH = velocityH;
            _fallVelocityY = velocityY;
            _isThrown = true;
            Logger.Log($"[NpcJumpFall] {_body.Name} thrown ({velocityH.magnitude:F1} m/s, up {velocityY:F1} m/s).",
                LogCat.Ai);
            return true;
        }

        private void TickFall()
        {
            var dt = Time.deltaTime;
            _fallVelocityY -= NpcMoveBody.Gravity * dt;

            var position = transform.position;
            var moveH = _fallVelocityH * dt;
            if (_body.IsWallAhead(position, moveH))
            {
                // Against a wall: slide down it. A slope rising ahead is no wall - the fall lands on it.
                _fallVelocityH = Vector3.zero;
                moveH = Vector3.zero;
            }

            var moveY = _fallVelocityY * dt;
            var probe = RestHeight - moveY + 0.05f;
            if (Physics.Raycast(position + moveH, Vector3.down, out var hit, probe, 1 << Constants.DefaultLayer,
                    QueryTriggerInteraction.Ignore))
            {
                transform.position = new Vector3(position.x + moveH.x, hit.point.y + RestHeight, position.z + moveH.z);
                Land(_fallStartFeetY - hit.point.y);
                return;
            }

            transform.position = position + moveH + Vector3.up * moveY;

            var fallen = _fallStartFeetY - (transform.position.y - RestHeight);
            if (fallen > NpcFallDomain.LyingFallHeight && _fallAnimName != FallPose.Front.Flight)
            {
                _npc.PrefabProps.AnimationSystem.StopAnimation(_fallAnimName);
                _fallAnimName = FallPose.Front.Flight;
                _body.PlayIfExists(_fallAnimName);
            }
            else if (!_npc.PrefabProps.AnimationSystem.IsPlaying(_fallAnimName) && CanMove())
            {
                // Npc_ClearAIQueue stops all animations every ~2 s (a death's animation stays).
                _body.PlayIfExists(_fallAnimName);
            }

            var reason = fallen > _outOfWorldFallHeight ? $"fell {fallen:F0} m without ground"
                : IsBelowTheWorld(fallen, dt) ? $"fell through the world (no ground within {_outOfWorldFallHeight:F0} m)"
                : null;
            if (reason != null)
            {
                // Through the world: back to its waypoint like in Gothic - it doesn't hang below the world.
                Finish();
                _npcService.ReturnLostNpcToWayPoint(_npc, _fallStartPosition, reason);
            }
        }

        /// <summary>
        /// No ground (world, solid vobs) within the rest of _outOfWorldFallHeight below: the NPC is below the world -
        /// e.g. it fell from inside a cliff, whose faces a ray from behind doesn't hit. One ray every _lostCheckSeconds.
        /// </summary>
        private bool IsBelowTheWorld(float fallen, float dt)
        {
            if ((_lostCheckTimer -= dt) > 0f)
                return false;

            _lostCheckTimer = _lostCheckSeconds;
            var depth = RestHeight + _outOfWorldFallHeight - Mathf.Max(fallen, 0f);
            return !Physics.SphereCast(transform.position, _lostProbeRadius, Vector3.down, out _, depth,
                1 << Constants.DefaultLayer, QueryTriggerInteraction.Ignore);
        }

        private void Land(float height)
        {
            _npc.PrefabProps.AnimationSystem.StopAnimation(_fallAnimName);
            var isDeep = height > NpcFallDomain.LyingFallHeight || _isThrown;
            _isThrown = false;
            var canMove = CanMove();
            // Can't move (died in the air, landed in water): no landing animations.
            if (canMove)
            {
                _sequence.Start(isDeep
                    ? new[] { FallPose.Front.Landing, FallPose.Front.StandUp }
                    : new[] { FallPose.FallDownToStand });
                Enter(State.Landing);
            }

            // NPCs' fall damage comes with the combat system, the hero's always (HeroFallService).
            var damage = NpcFallDomain.GetFallDamage(_gameStateService.GuildValues, _npc, height);
            var isDamageOn = _configService.Dev.EnableCombatSystem;
            if (isDamageOn && damage > 0)
                GlobalEventDispatcher.FallDamage.Invoke(_npc, damage);
            Logger.Log($"[NpcJumpFall] {_body.Name} landed after {height:F1} m, fall damage {damage}" +
                       (isDamageOn || damage <= 0 ? "" : " - not applied (EnableCombatSystem off)") +
                       (canMove ? "" : $" ({_npc.Props.BodyState}, no landing)"), LogCat.Ai);
            if (!canMove)
                Finish();
        }

        /// <summary>
        /// A walking or chasing NPC runs into a ledge: climb it if it's higher than a step and not higher than
        /// JUMPMID_HEIGHT.
        /// </summary>
        public bool TryStartClimb(Vector3 direction, out float height)
        {
            height = 0f;
            if (IsBusy || RestHeight <= 0f || !CanMove() || !_climb.TryStartLedge(direction, out height))
                return false;

            Enter(State.Climbing);
            return true;
        }

        public bool TryGetObstacleAhead(Vector3 direction, float distance, out Vector3 normal)
        {
            return _body.TryGetObstacleAhead(direction, distance, out normal);
        }

        public bool TryGetDoorAhead(Vector3 direction, float distance, out VobContainer door, out Vector3 point)
        {
            return _body.TryGetDoorAhead(direction, distance, out door, out point);
        }

        /// <summary>
        /// The NavMesh path goes over a ladder link: climb it from start to end (up or down).
        /// </summary>
        public bool TryStartLadder(Vector3 ladderStart, Vector3 ladderEnd)
        {
            if (IsBusy || RestHeight <= 0f || !CanMove())
                return false;

            _climb.StartLadder(ladderStart, ladderEnd);
            Enter(State.Climbing);
            return true;
        }

        /// <summary>
        /// Ground below the next meter in that direction, not deeper than FALLDOWN_HEIGHT: a chasing NPC may jump down
        /// to a target below instead of stopping at the edge.
        /// </summary>
        public bool IsSafeDropAhead(Vector3 direction)
        {
            return NpcFallDomain.IsSafeDropAhead(_gameStateService.GuildValues, _npc, transform.position, RestHeight,
                direction);
        }

        private void Finish(bool isIdlePlayed = true)
        {
            if (_state == State.Climbing)
                _climb.End();

            _sequence.Stop();
            if (_fallAnimName != null)
                _npc.PrefabProps.AnimationSystem.StopAnimation(_fallAnimName);
            _slide.StopAnimation();

            _state = State.None;
            _fallAnimName = null;
            if (_npc.Props.BodyState is VmGothicEnums.BodyState.BsFall or VmGothicEnums.BodyState.BsJump
                or VmGothicEnums.BodyState.BsClimb)
                _npc.Props.BodyState = VmGothicEnums.BodyState.BsStand;
            _body.Release();
            if (isIdlePlayed && CanMove())
                _npc.PrefabProps.AnimationSystem.PlayIdleAnimation();
        }
    }
}

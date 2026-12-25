using Gothic.Core.Adapters.Animations;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Movement;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;

namespace Gothic.Core.Adapters.Npc
{
    /// <summary>
    /// The NPC's body as NpcJumpFall and its workers (NpcSlopeSlide, NpcLedgeClimb, NpcAnimationSequence) move it:
    /// its rest height, its guild's ledge and slide values, whether it can move, its animations, the ground below.
    /// Created by NpcJumpFall per NPC (new().Inject()) and shared with its workers - one place for what they all ask.
    /// </summary>
    internal class NpcMoveBody : INpcWalkProbe
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly PhysicsService _physicsService;
        [Inject] private readonly LedgeService _ledgeService;

        /// <summary>
        /// m/s^2 of a fall and a slide.
        /// </summary>
        public const float Gravity = 9.81f;

        /// <summary>
        /// m the wall ray of a fall or slide reaches beyond this frame's move.
        /// </summary>
        public const float WallLookAhead = 0.3f;

        private const float _groundProbeExtra = 0.1f;
        // A wall ray hit of a fall or slide with a normal.y above this (~80 deg) is a slope rising ahead or beside, not
        // a wall. Not the walk's wall (Constants.NpcWallMaxNormalY): a falling body lands on steeper ground.
        private const float _wallMaxNormalY = 0.17f;
        private const float _kneeClearance = 0.05f;

        public readonly NpcContainer Npc;
        public readonly Transform Transform;

        private Rigidbody _rigidbody;

        public NpcMoveBody(NpcContainer npc, Transform transform)
        {
            Npc = npc;
            Transform = transform;
        }

        // The NPC's object is named "Root" - its Daedalus name says who it is.
        public string Name => Npc.Instance.GetName(NpcNameSlot.Slot0);

        public AnimationSystem Animations => Npc.PrefabProps.AnimationSystem;

        public float RestHeight => Animations.RestRootHeight;

        public Vector3 Feet => Transform.position - Vector3.up * RestHeight;

        public LedgeRules Rules => _ledgeService.GetRules(Npc.Instance.GetValuesGuild());

        public bool CanMove() => NpcFallDomain.CanMove(_gameStateService.GuildValues, Npc);

        /// <summary>
        /// No physics moves the body: every animation but a walk (AbstractAnimationAction.Start) - a fight move, too.
        /// Then nothing keeps it on the ground but NpcJumpFall.
        /// </summary>
        public bool IsKinematic
        {
            get
            {
                if (_rigidbody == null && Npc.PrefabProps.ColliderRootMotion != null)
                    _rigidbody = Npc.PrefabProps.ColliderRootMotion.GetComponent<Rigidbody>();
                return _rigidbody != null && _rigidbody.isKinematic;
            }
        }

        /// <summary>
        /// NpcDeathDomain / NpcKnockoutDomain made the body kinematic: it stays so.
        /// </summary>
        public bool IsDown => Npc.Props.BodyState is VmGothicEnums.BodyState.BsDead
            or VmGothicEnums.BodyState.BsUnconscious;

        /// <summary>
        /// Ground within STEP_HEIGHT under the feet of a root at position - a ray straight down, so stair risers and
        /// walls beside the NPC don't count.
        /// </summary>
        public bool TryGetGround(Vector3 position, out RaycastHit hit)
        {
            var probe = RestHeight + Rules.StepHeight + _groundProbeExtra;
            if (Physics.Raycast(position, Vector3.down, out hit, probe, 1 << Constants.DefaultLayer,
                    QueryTriggerInteraction.Ignore))
                return true;

            // The seam between two floor meshes is no ledge: a thin ray goes through (Fabio on the Chronicles' ship).
            var radius = Constants.NpcGroundSeamProbeRadius;
            return Physics.SphereCast(position, radius, Vector3.down, out hit, probe - radius,
                       1 << Constants.DefaultLayer, QueryTriggerInteraction.Ignore) && hit.normal.y > _wallMaxNormalY;
        }

        /// <summary>
        /// A wall in the way of this frame's horizontal move from a root at position (WallLookAhead beyond it) - for a
        /// fall and a slide alike. Only near-vertical hits are walls: a slope rising ahead or beside is no wall, the
        /// move goes on until the ground ray finds it.
        /// </summary>
        public bool IsWallAhead(Vector3 position, Vector3 moveH)
        {
            return moveH.sqrMagnitude > 0f && Physics.Raycast(position, moveH.normalized, out var hit,
                    moveH.magnitude + WallLookAhead, 1 << Constants.DefaultLayer, QueryTriggerInteraction.Ignore) &&
                hit.normal.y <= _wallMaxNormalY;
        }

        /// <summary>
        /// Something the NPC can't walk through within distance along direction: a near-vertical hit of the world or a
        /// solid vob (Default layer) at hip height - a sphere like the root motion's wall slide
        /// (AnimationSystem.SlideAlongWalls) - or at knee height, just above STEP_HEIGHT (a low trunk or crate under
        /// the sphere); distance is the sphere's way, the rays reach as far as its front. normal: flattened, pointing
        /// back at the NPC. Probes only when a walk is blocked.
        /// </summary>
        public bool TryGetObstacleAhead(Vector3 direction, float distance, out Vector3 normal)
        {
            normal = Vector3.zero;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f || RestHeight <= 0f)
                return false;
            direction.Normalize();

            var radius = Constants.GetNpcWallProbeRadius(RestHeight);
            var position = Transform.position;
            // A sphere already touching the obstacle doesn't see it: the plain rays reach as far as the sphere's front.
            var rayDistance = distance + radius;
            if ((Physics.SphereCast(position, radius, direction, out var hit, distance, 1 << Constants.DefaultLayer,
                     QueryTriggerInteraction.Ignore) && hit.normal.y < Constants.NpcWallMaxNormalY) ||
                IsObstacleRay(position, direction, rayDistance, out hit) ||
                IsObstacleRay(Feet + Vector3.up * (Rules.StepHeight + _kneeClearance), direction, rayDistance, out hit))
            {
                normal = Flatten(hit.normal, direction);
                return true;
            }

            return false;
        }

        /// <summary>
        /// One ray at hip height on the world and the solid colliders of doors and chests (the door leaf isn't on the
        /// Default layer, the walk passes through it): the first hit is a door's.
        /// </summary>
        public bool TryGetDoorAhead(Vector3 direction, float distance, out VobContainer door, out Vector3 point)
        {
            door = null;
            point = Vector3.zero;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return false;

            if (!Physics.Raycast(Transform.position, direction.normalized, out var hit, distance,
                    Constants.MobLockableMask, QueryTriggerInteraction.Ignore))
                return false;

            var mob = hit.collider.GetComponentInParent<VobLoader>()?.Container;
            if (mob == null || !mob.Vob.IsDoor())
                return false;

            door = mob;
            point = hit.point;
            return true;
        }

        private static bool IsObstacleRay(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit)
        {
            return Physics.Raycast(origin, direction, out hit, distance, 1 << Constants.DefaultLayer,
                QueryTriggerInteraction.Ignore) && hit.normal.y < Constants.NpcWallMaxNormalY;
        }

        private static Vector3 Flatten(Vector3 normal, Vector3 direction)
        {
            normal.y = 0f;
            return normal.sqrMagnitude > 0.0001f ? normal.normalized : -direction;
        }

        /// <summary>
        /// A fall, climb or slide takes the body: no physics, none of the other animations.
        /// </summary>
        public void TakeOver()
        {
            _physicsService.DisablePhysicsForNpc(Npc.PrefabProps);
            Animations.StopAllAnimations();
        }

        /// <summary>
        /// The move is over: physics again - unless dead or unconscious (kinematic, as their domains left it).
        /// </summary>
        public void Release()
        {
            if (!IsDown)
                _physicsService.EnablePhysicsForNpc(Npc.PrefabProps);
        }

        public void PlayIfExists(string animationName)
        {
            if (HasTrack(animationName))
                Animations.PlayAnimation(animationName);
        }

        public bool HasTrack(string animationName)
        {
            return _animationService.GetTrack(animationName, Npc.Props.MdsNameBase, Npc.Props.MdsNameOverlay) != null;
        }
    }
}

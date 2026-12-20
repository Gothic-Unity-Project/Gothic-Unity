using Gothic.Core.Adapters.Animations;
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

namespace Gothic.Core.Adapters.Npc
{
    /// <summary>
    /// The NPC's body as NpcJumpFall and its workers (NpcSlopeSlide, NpcLedgeClimb, NpcAnimationSequence) move it:
    /// its rest height, its guild's ledge and slide values, whether it can move, its animations, the ground below.
    /// Created by NpcJumpFall per NPC (new().Inject()) and shared with its workers - one place for what they all ask.
    /// </summary>
    internal class NpcMoveBody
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
        // A wall ray hit with a normal.y above this (~80 deg) is a slope rising ahead or beside, not a wall.
        private const float _wallMaxNormalY = 0.17f;

        public readonly NpcContainer Npc;
        public readonly Transform Transform;

        public NpcMoveBody(NpcContainer npc, Transform transform)
        {
            Npc = npc;
            Transform = transform;
        }

        public string Name => Npc.Go.name;

        public AnimationSystem Animations => Npc.PrefabProps.AnimationSystem;

        public float RestHeight => Animations.RestRootHeight;

        public Vector3 Feet => Transform.position - Vector3.up * RestHeight;

        public LedgeRules Rules => _ledgeService.GetRules(Npc.Instance.GetValuesGuild());

        public bool CanMove() => NpcFallDomain.CanMove(_gameStateService.GuildValues, Npc);

        /// <summary>
        /// NpcDeathDomain / NpcKnockoutDomain made the body kinematic: it stays so.
        /// </summary>
        public bool IsDown => Npc.Props.BodyState is VmGothicEnums.BodyState.BsDead
            or VmGothicEnums.BodyState.BsUnconscious;

        private const float _seamRadius = 0.15f;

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
            return Physics.SphereCast(position, _seamRadius, Vector3.down, out hit, probe - _seamRadius,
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

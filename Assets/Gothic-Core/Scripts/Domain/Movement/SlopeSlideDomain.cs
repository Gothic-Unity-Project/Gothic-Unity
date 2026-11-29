using Gothic.Core.Const;
using Gothic.Core.Models.Movement;
using UnityEngine;

namespace Gothic.Core.Domain.Movement
{
    /// <summary>
    /// Gothic's sliding down slopes (OpenGothic MoveAlgo::testSlide and the Slide state of MoveAlgo::tick), for the
    /// hero and NPCs alike. Pure rules on a SlopeSlideState - the platform measures the ground under the feet (a ray
    /// straight down, so stair risers and walls beside the body don't count) and moves the body.
    /// - Ground slides when it's steeper than the guild's SLIDE_ANGLE and not steeper than 90 - SLIDE_ANGLE2 (a wall).
    /// - The slide is gravity along the slope: g * sin(angle) downhill, capped at MaxSpeed (ours - Gothic has no cap).
    /// - Ours, against single steep triangles (rocks, mesh seams): the ground must be steep for StartSeconds before a
    ///   slide begins, and walkable for StopSeconds before it ends.
    /// - A slide that gets nowhere (a wall, a crevice) ends as Blocked - OpenGothic only slides when the body can move
    ///   downhill. No new slide then until the body moved BlockedReleaseDistance away or stood on walkable ground.
    /// - No ground under the feet ends the slide as LostGround: the fall rules take over.
    /// Sliding plays S_SLIDE when the body faces downhill, S_SLIDEB when it slides backwards (GetAnimation).
    /// </summary>
    public static class SlopeSlideDomain
    {
        /// <summary>
        /// Seconds the ground must be steep in a row before the slide begins.
        /// </summary>
        public const float StartSeconds = 0.2f;

        /// <summary>
        /// Seconds of walkable ground in a row that end a slide.
        /// </summary>
        public const float StopSeconds = 0.1f;

        /// <summary>
        /// m/s - the slide gets no faster.
        /// </summary>
        public const float MaxSpeed = 6f;

        // A slide slower than this (m/s) for StuckSeconds gets nowhere: Blocked.
        private const float _stuckSpeed = 0.3f;
        private const float _stuckSeconds = 0.3f;

        /// <summary>
        /// m (horizontal) a blocked body moves away before it can slide again.
        /// </summary>
        public const float BlockedReleaseDistance = 0.5f;

        // normal.y below this is a wall (about 89.4 deg), never slide ground.
        private const float _wallNormalY = 0.01f;

        /// <summary>
        /// OpenGothic MoveAlgo::testSlide: slideBegin = sin(90 - SLIDE_ANGLE), slideEnd = sin(SLIDE_ANGLE2), the ground
        /// slides when slideEnd &lt; normal.y &lt; slideBegin.
        /// </summary>
        public static bool IsSlideGround(Vector3 normal, LedgeRules rules)
        {
            var slideBegin = Mathf.Min(Mathf.Cos(rules.SlideAngle * Mathf.Deg2Rad), 1f);
            // SLIDE_ANGLE2 0 (Species.d never sets it): at least a wall, also for a float 90 deg normal (y ~ 1e-8).
            var slideEnd = Mathf.Max(Mathf.Sin(rules.SlideAngle2 * Mathf.Deg2Rad), _wallNormalY);
            return slideEnd < normal.y && normal.y < slideBegin;
        }

        /// <summary>
        /// m/s^2 along the slope, downhill: normal * normal.y - up, times gravity (OpenGothic: cross(n, cross(n, up))).
        /// Its length is gravity * sin(angle).
        /// </summary>
        public static Vector3 GetAcceleration(Vector3 normal, float gravity)
        {
            return (normal * normal.y - Vector3.up) * gravity;
        }

        /// <summary>
        /// Horizontal downhill direction of the ground, zero on flat ground.
        /// </summary>
        public static Vector3 GetDownhill(Vector3 normal)
        {
            var downhill = new Vector3(normal.x, 0f, normal.z);
            return downhill.sqrMagnitude < 0.000001f ? Vector3.zero : downhill.normalized;
        }

        /// <summary>
        /// moved (horizontal) goes up the slope - walking up a steep slope is no slide start for NPCs (ours: their
        /// waypoint routes stay as they are, see NpcJumpFall).
        /// </summary>
        public static bool IsMovingUphill(Vector3 moved, Vector3 normal)
        {
            moved.y = 0f;
            return Vector3.Dot(moved, GetDownhill(normal)) < 0f;
        }

        /// <summary>
        /// While the hero slides the stick can't walk him up the slope, sideways and downhill stay free (ours, Gothic
        /// gives no control at all). moved: what the player's own movement moved the body this frame, slideVelocity:
        /// the slide's. Returns the correction to add to the slide's move - zero when he didn't step uphill.
        /// </summary>
        public static Vector3 RemoveUphill(Vector3 moved, Vector3 slideVelocity)
        {
            var downhill = new Vector3(slideVelocity.x, 0f, slideVelocity.z);
            if (downhill.sqrMagnitude < 0.000001f)
                return Vector3.zero;

            downhill.Normalize();
            moved.y = 0f;
            var uphill = -Vector3.Dot(moved, downhill);
            return uphill > 0f ? downhill * uphill : Vector3.zero;
        }

        /// <summary>
        /// S_SLIDE when the body faces where it slides, S_SLIDEB when it slides backwards (OpenGothic
        /// MoveAlgo::slideDir) - S_SLIDE if the model has no S_SLIDEB, null if it has neither (its normal animations
        /// play). The caller says which of them its model has (the hero's animator, an NPC's MDS).
        /// </summary>
        public static string GetAnimation(Vector3 velocity, Vector3 facing, bool hasBackwards, bool hasForward)
        {
            velocity.y = 0f;
            facing.y = 0f;
            if (hasBackwards && Vector3.Dot(velocity, facing) < 0f)
                return DaedalusConst.AniSlideBack;
            return hasForward ? DaedalusConst.AniSlide : null;
        }

        /// <summary>
        /// One frame. feet: where the body stands now, hasGround/normal: the ground straight under it, gravity in m/s^2
        /// (0: no slide, e.g. swimming).
        /// </summary>
        public static SlopeSlideEvent Tick(SlopeSlideState state, Vector3 feet, bool hasGround, Vector3 normal,
            LedgeRules rules, float gravity, float deltaTime)
        {
            var measured = state.HasPreviousFeet && deltaTime > 0f
                ? (feet - state.PreviousFeet) / deltaTime
                : Vector3.zero;
            state.PreviousFeet = feet;
            state.HasPreviousFeet = true;
            state.GroundAngle = hasGround ? Vector3.Angle(normal, Vector3.up) : 0f;
            state.IsSteepGround = hasGround && gravity > 0f && IsSlideGround(normal, rules);

            if (state.IsBlocked && (!state.IsSteepGround || GetFlatDistance(feet, state.BlockedFeet) >
                    BlockedReleaseDistance))
                state.IsBlocked = false;

            if (!state.IsSliding)
                return TickStanding(state, feet, normal, gravity, deltaTime);

            if (!hasGround || gravity <= 0f)
            {
                Stop(state);
                return SlopeSlideEvent.LostGround;
            }

            if (!state.IsSteepGround)
            {
                state.WalkableSeconds += deltaTime;
                if (state.WalkableSeconds < StopSeconds)
                    return SlopeSlideEvent.None;
                Stop(state);
                return SlopeSlideEvent.Stopped;
            }
            state.WalkableSeconds = 0f;

            Accelerate(state, measured, normal, gravity, deltaTime);
            state.StuckSeconds = state.Velocity.magnitude < _stuckSpeed ? state.StuckSeconds + deltaTime : 0f;
            if (state.StuckSeconds < _stuckSeconds)
                return SlopeSlideEvent.None;

            Stop(state);
            state.IsBlocked = true;
            state.BlockedFeet = feet;
            return SlopeSlideEvent.Blocked;
        }

        /// <summary>
        /// Not checked right now (climbing, swimming, lying, in the air, teleported...): any slide ends at once, the
        /// steep time starts again. true if a slide was running.
        /// </summary>
        public static bool Hold(SlopeSlideState state, Vector3 feet)
        {
            var wasSliding = state.IsSliding;
            Stop(state);
            state.IsSteepGround = false;
            state.IsBlocked = false;
            state.PreviousFeet = feet;
            state.HasPreviousFeet = true;
            return wasSliding;
        }

        /// <summary>
        /// The body stands still and isn't sliding (NPCs: no slide starts from standing): the steep time starts again
        /// and the next speed is measured from here. A block stays - only moving away or walkable ground ends it, else
        /// standing still at a wall would let the slide into it start again and again.
        /// </summary>
        public static void Rest(SlopeSlideState state, Vector3 feet)
        {
            state.SteepSeconds = 0f;
            state.PreviousFeet = feet;
            state.HasPreviousFeet = true;
        }

        /// <summary>
        /// Horizontal m between the feet and where the slide began.
        /// </summary>
        public static float GetSlidDistance(SlopeSlideState state, Vector3 feet)
        {
            return GetFlatDistance(feet, state.StartFeet);
        }

        private static SlopeSlideEvent TickStanding(SlopeSlideState state, Vector3 feet, Vector3 normal,
            float gravity, float deltaTime)
        {
            state.SteepSeconds = state.IsSteepGround && !state.IsBlocked ? state.SteepSeconds + deltaTime : 0f;
            if (state.SteepSeconds < StartSeconds)
                return SlopeSlideEvent.None;

            state.IsSliding = true;
            state.WalkableSeconds = 0f;
            state.StuckSeconds = 0f;
            state.StartFeet = feet;
            state.Velocity = Vector3.ClampMagnitude(GetAcceleration(normal, gravity) * deltaTime, MaxSpeed);
            return SlopeSlideEvent.Started;
        }

        /// <summary>
        /// The speed kept along the ground under the feet, never more than the body really moved along it (a wall or
        /// a rock holds it back - like a physics body, without adding the player's own walking), plus this frame's
        /// gravity along the slope.
        /// </summary>
        private static void Accelerate(SlopeSlideState state, Vector3 measured, Vector3 normal, float gravity,
            float deltaTime)
        {
            var velocity = Vector3.ProjectOnPlane(state.Velocity, normal);
            var speed = velocity.magnitude;
            if (speed > 0.0001f)
            {
                var direction = velocity / speed;
                speed = Mathf.Clamp(Vector3.Dot(measured, direction), 0f, speed);
                velocity = direction * speed;
            }

            state.Velocity = Vector3.ClampMagnitude(velocity + GetAcceleration(normal, gravity) * deltaTime, MaxSpeed);
        }

        private static void Stop(SlopeSlideState state)
        {
            state.IsSliding = false;
            state.Velocity = Vector3.zero;
            state.SteepSeconds = 0f;
            state.WalkableSeconds = 0f;
            state.StuckSeconds = 0f;
        }

        private static float GetFlatDistance(Vector3 a, Vector3 b)
        {
            return new Vector2(a.x - b.x, a.z - b.z).magnitude;
        }
    }
}

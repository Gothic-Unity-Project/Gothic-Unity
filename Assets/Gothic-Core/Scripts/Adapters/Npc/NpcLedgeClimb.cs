using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Movement;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Npc
{
    /// <summary>
    /// An NPC's climbs, worker of NpcJumpFall (new().Inject()) - NpcJumpFall decides the state, this moves the body
    /// along the climb's animations (NpcAnimationSequence).
    /// - Ledges (a walking or chasing NPC blocked by one, NpcWalkObstacleDomain; a chasing NPC below its target): a
    ///   ledge in front between STEP_HEIGHT and JUMPMID_HEIGHT (LedgeService.ProbeNpcClimb) is climbed with the
    ///   JumpUpLow/JumpUpMid animations - only if the model has them (most monsters don't). Up first, then forward
    ///   onto the ledge.
    /// - Ladders (a NavMesh ladder link): onto the ladder, as many climb cycles as its height takes, off it - the
    ///   animations' own root lift carries the body where they have one, else a plain climb.
    /// </summary>
    internal class NpcLedgeClimb
    {
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly LedgeService _ledgeService;
        [Inject] private readonly NpcNavMeshService _npcNavMeshService;

        private const float _climbMinSeconds = 0.6f;
        private const float _climbMaxSeconds = 2f;
        private const float _climbRisePart = 0.65f;
        private const float _ladderSpeed = 1.5f;
        private const float _ladderExtraSeconds = 0.6f;
        // HUMANS.MDS: one climb cycle t_Ladder_S0_2_S1 (frames 15-45), down = the same played backwards (aliases R).
        private static readonly string[] _ladderUp =
            { "T_LADDER_STAND_2_S0", "T_LADDER_S0_2_S1", "T_LADDER_S1_2_STAND" };
        private static readonly string[] _ladderDown =
            { "T_LADDER_STAND_2_S1", "T_LADDER_S1_2_S0", "T_LADDER_S0_2_STAND" };
        // Fallback if the climb cycle doesn't lift the root bone itself (0.9 climbed a few cycles too many).
        private const float _ladderMetersPerCycle = 1.2f;
        private const float _ladderMaxEndError = 1.5f;

        private static bool _hasLoggedLadderCycle;

        private readonly NpcMoveBody _body;
        private readonly NpcAnimationSequence _sequence;

        private Vector3 _climbFrom;
        private Vector3 _climbTo;
        // Ladders: step to the ladder during the first animation, change height only during the climb cycles, step off
        // during the last one (start/end as parts of the whole climb).
        private bool _isLadder;
        private Vector3 _ladderColumn;
        private float _ladderRiseStart;
        private float _ladderRiseEnd;
        // The climb animations lift the root bone themselves (pose offset): per animation the NPC's base height, so each
        // one starts where the previous one ended - no double lift ("hiccup"). Null: no usable root lift (plain lerp).
        private float[] _ladderBases;
        private float[] _ladderBlendIns;
        // What's left to the ladder's end after the last animation - spread over the whole climb.
        private float _ladderEndError;

        public NpcLedgeClimb(NpcMoveBody body, NpcAnimationSequence sequence)
        {
            _body = body;
            _sequence = sequence;
        }

        private Transform Transform => _body.Transform;

        /// <summary>
        /// A walking or chasing NPC runs into a ledge: climb it if it's higher than a step and not higher than
        /// JUMPMID_HEIGHT. true: the climb began, height is the ledge above the feet.
        /// </summary>
        public bool TryStartLedge(Vector3 direction, out float height)
        {
            height = 0f;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return false;
            direction.Normalize();

            var position = Transform.position;
            var restHeight = _body.RestHeight;
            var ledge = _ledgeService.ProbeNpcClimb(position, restHeight, direction, _body.Rules);
            if (ledge.Band is not (LedgeBand.Low or LedgeBand.Mid))
                return false;

            var animations = ledge.Band == LedgeBand.Low
                ? new[] { "T_STAND_2_JUMPUPLOW", "S_JUMPUPLOW", "T_JUMPUPLOW_2_STAND" }
                : new[] { "T_STAND_2_JUMPUPMID", "S_JUMPUPMID", "T_JUMPUPMID_2_STAND" };
            if (!_body.HasTrack(animations[0]))
                return false;

            height = ledge.Height;
            _climbFrom = position;
            _climbTo = ledge.StandPoint + Vector3.up * restHeight;
            _body.TakeOver();
            Transform.rotation = Quaternion.LookRotation(direction);
            _body.Npc.Props.BodyState = VmGothicEnums.BodyState.BsJump;
            _isLadder = false;
            _sequence.Start(animations);
            // Ledges are short.
            _sequence.Duration = Mathf.Clamp(_sequence.Duration, _climbMinSeconds, _climbMaxSeconds);

            Logger.Log($"[NpcJumpFall] {_body.Name} climbs a {ledge.Height:F2} m ledge.", LogCat.Ai);
            return true;
        }

        /// <summary>
        /// The NavMesh path goes over a ladder link: climb it from start to end (up or down).
        /// </summary>
        public void StartLadder(Vector3 ladderStart, Vector3 ladderEnd)
        {
            var isUp = ladderEnd.y > ladderStart.y;
            var names = isUp ? _ladderUp : _ladderDown;
            var cycles = Mathf.Max(1, Mathf.RoundToInt(GetLadderClimbHeight(ladderStart, ladderEnd) /
                                                       GetLadderMetersPerCycle()));
            var animations = new List<string> { names[0] };
            for (var i = 0; i < cycles; i++)
                animations.Add(names[1]);
            animations.Add(names[2]);

            _climbFrom = Transform.position;
            _climbTo = ladderEnd + Vector3.up * _body.RestHeight;
            _isLadder = true;
            Vector3 flat;
            if (_npcNavMeshService.TryGetLadderStance(ladderStart, ladderEnd, out var column, out var facing))
            {
                // In front of the rungs, looking at them - up and down at the same spot (like the engine).
                _ladderColumn = new Vector3(column.x, 0f, column.z);
                flat = facing;
            }
            else
            {
                var middle = (ladderStart + ladderEnd) * 0.5f;
                _ladderColumn = new Vector3(middle.x, 0f, middle.z);
                var bottom = isUp ? ladderStart : ladderEnd;
                var top = isUp ? ladderEnd : ladderStart;
                flat = top - bottom;
            }
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.0001f)
                Transform.rotation = Quaternion.LookRotation(flat);

            _body.TakeOver();
            _body.Npc.Props.BodyState = VmGothicEnums.BodyState.BsClimb;
            _sequence.Start(animations.ToArray());
            // Ladders take as long as their climb cycles - one of a single cycle (three animations) is timed like a
            // ledge.
            if (animations.Count <= 3)
                _sequence.Duration = Mathf.Clamp(_sequence.Duration, _climbMinSeconds, _climbMaxSeconds);
            // Without the animations (other models): a plain climb at ladder speed.
            if (_sequence.Duration <= _climbMinSeconds)
            {
                _sequence.Duration = Mathf.Abs(ladderEnd.y - ladderStart.y) / _ladderSpeed + _ladderExtraSeconds;
                _ladderRiseStart = 0.1f;
                _ladderRiseEnd = 0.9f;
            }
            else
            {
                var durations = _sequence.Durations;
                _ladderRiseStart = Mathf.Clamp01(durations[0] / _sequence.Duration);
                _ladderRiseEnd = Mathf.Clamp(1f - durations[^1] / _sequence.Duration, _ladderRiseStart + 0.01f, 1f);
            }
            PrepareLadderBases();

            Logger.Log($"[NpcJumpFall] {_body.Name} takes a ladder ({ladderStart.y:F1} -> {ladderEnd.y:F1}).",
                LogCat.Ai);
        }

        /// <summary>
        /// One frame of the climb. true: it's over (NpcJumpFall finishes it).
        /// </summary>
        public bool Tick()
        {
            _sequence.Tick(Time.deltaTime);

            var t = _sequence.Progress;
            if (_isLadder)
            {
                TickLadder(t);
                return t >= 1f;
            }

            // Up first, then forward onto the ledge.
            var rise = Mathf.Clamp01(t / _climbRisePart);
            var forward = Mathf.Clamp01((t - _climbRisePart * 0.5f) / (1f - _climbRisePart * 0.5f));
            var horizontal = Vector3.Lerp(new Vector3(_climbFrom.x, 0f, _climbFrom.z),
                new Vector3(_climbTo.x, 0f, _climbTo.z), forward);
            Transform.position = new Vector3(horizontal.x, Mathf.Lerp(_climbFrom.y, _climbTo.y, rise), horizontal.z);
            return t >= 1f;
        }

        /// <summary>
        /// The climb is over (or cut short): a ladder leaves the body exactly at its end point (the base height + last
        /// pose offset left it mid-air/inside).
        /// </summary>
        public void End()
        {
            if (_isLadder)
                Transform.position = _climbTo;
            _isLadder = false;
        }

        /// <summary>
        /// Height the climb cycles have to cover: the whole ladder minus what getting on and off lift already.
        /// </summary>
        private float GetLadderClimbHeight(Vector3 ladderStart, Vector3 ladderEnd)
        {
            var height = Mathf.Abs(ladderEnd.y - ladderStart.y);
            var transitions = Mathf.Abs(RootHeightChange(_ladderUp[0])) + Mathf.Abs(RootHeightChange(_ladderUp[2]));
            return transitions < height * 0.5f ? height - transitions : height;
        }

        /// <summary>
        /// One t_Ladder_S0_2_S1 cycle lifts the root this far in HUMANS.MDS (fallback if the track has no root lift).
        /// </summary>
        private float GetLadderMetersPerCycle()
        {
            var perCycle = Mathf.Abs(RootHeightChange(_ladderUp[1]));
            if (!_hasLoggedLadderCycle)
            {
                _hasLoggedLadderCycle = true;
                Logger.Log($"[NpcJumpFall] Ladder cycle lifts {perCycle:F2} m (getting on " +
                           $"{RootHeightChange(_ladderUp[0]):F2}, off {RootHeightChange(_ladderUp[2]):F2}).", LogCat.Ai);
            }
            return perCycle > 0.2f ? perCycle : _ladderMetersPerCycle;
        }

        private float RootHeightChange(string animation)
        {
            var props = _body.Npc.Props;
            return _animationService.GetRootHeightChange(animation, props.MdsNameBase, props.MdsNameOverlay);
        }

        /// <summary>
        /// base[i] + firstOffset[i] = base[i-1] + lastOffset[i-1]: every animation continues at the height the previous
        /// one left the body. Starts at the NPC's own height.
        /// </summary>
        private void PrepareLadderBases()
        {
            _ladderBases = null;
            var animations = _sequence.Animations;
            if (animations == null || animations.Length == 0)
                return;

            var props = _body.Npc.Props;
            var durations = _sequence.Durations;
            var bases = new float[animations.Length];
            var blendIns = new float[animations.Length];
            var baseY = _climbFrom.y;
            float? previousLast = null;
            for (var i = 0; i < animations.Length; i++)
            {
                if (durations[i] <= 0f ||
                    !_animationService.TryGetRootHeightOffsets(animations[i], props.MdsNameBase, props.MdsNameOverlay,
                        out var first, out var last))
                {
                    bases[i] = baseY;
                    continue;
                }

                if (previousLast != null)
                    baseY += previousLast.Value - first;
                bases[i] = baseY;
                blendIns[i] = _animationService.GetTrack(animations[i], props.MdsNameBase, props.MdsNameOverlay)
                    ?.BlendIn ?? 0f;
                previousLast = last;
            }

            if (previousLast == null)
                return;
            var endError = _climbTo.y - (baseY + previousLast.Value);
            if (Mathf.Abs(endError) > _ladderMaxEndError)
            {
                Logger.LogWarning($"[NpcJumpFall] Ladder root lift doesn't fit ({endError:F2} m off) - plain climb.",
                    LogCat.Ai);
                return;
            }

            _ladderBases = bases;
            _ladderBlendIns = blendIns;
            _ladderEndError = endError;
        }

        /// <summary>
        /// Base height of the running animation. While it blends in, the pose offset still blends from the previous
        /// animation's - the base moves along, so the body doesn't hop.
        /// </summary>
        private float GetLadderBaseY(float t)
        {
            var index = Mathf.Clamp(_sequence.Index, 0, _ladderBases.Length - 1);
            var baseY = _ladderBases[index];
            if (index > 0 && _ladderBlendIns[index] > 0f)
                baseY = Mathf.Lerp(_ladderBases[index - 1], baseY,
                    Mathf.Clamp01(_sequence.AnimationTime / _ladderBlendIns[index]));
            return baseY + _ladderEndError * t;
        }

        /// <summary>
        /// Onto the ladder (first animation), up/down along it (climb cycles), off it (last animation).
        /// </summary>
        private void TickLadder(float t)
        {
            var fromFlat = new Vector3(_climbFrom.x, 0f, _climbFrom.z);
            var toFlat = new Vector3(_climbTo.x, 0f, _climbTo.z);
            Vector3 horizontal;
            if (t < _ladderRiseStart)
                horizontal = Vector3.Lerp(fromFlat, _ladderColumn, t / _ladderRiseStart);
            else if (t <= _ladderRiseEnd)
                horizontal = _ladderColumn;
            else
                horizontal = Vector3.Lerp(_ladderColumn, toFlat,
                    (t - _ladderRiseEnd) / Mathf.Max(1f - _ladderRiseEnd, 0.001f));

            var rise = Mathf.Clamp01((t - _ladderRiseStart) / (_ladderRiseEnd - _ladderRiseStart));
            var y = _ladderBases != null ? GetLadderBaseY(t) : Mathf.Lerp(_climbFrom.y, _climbTo.y, rise);
            Transform.position = new Vector3(horizontal.x, y, horizontal.z);
        }
    }
}

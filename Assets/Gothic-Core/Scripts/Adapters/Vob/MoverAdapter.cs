using System;
using System.Collections;
using Gothic.Core.Domain.Vobs;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Vobs;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Vob
{
    /// <summary>
    /// Drives zCMover movement along its ZenKit keyframes (gates, drawbridges, lifts), segment by segment.
    /// Open() moves to the last keyframe, Close() back to the first one, Toggle() switches between both.
    /// Loop movers (windmills, mill wheels, rocking boats) run through their keys endlessly once triggered.
    /// Triggered by mobs (wheels, levers) via VRMobUseService.HandleMobGrab and by the trigger system
    /// (VobService.DispatchTrigger). When it arrives, it opens/closes its chained target mover(s) as well,
    /// or sends a trigger event if the target isn't a mover.
    /// The VOB tells the scripts what the mover does (moverState: opening/closing while it moves, open/closed when
    /// it stands - Ikarus' zCMover, VmIkarusMoverDomain). A speed the scripts write into the VOB counts from the next
    /// frame on, also inside a move. OpenTime movers close again after their stay-open time.
    /// Timing follows OpenGothic (common/world/triggers/movetrigger.cpp).
    /// </summary>
    public class MoverAdapter : MonoBehaviour, IDamageable
    {
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly VobService _vobService;

        // Below this distance (in cm, like Gothic) a segment counts as rotation-only (OpenGothic threshold).
        private const float _rotationOnlyThresholdCm = 0.01f;

        // OpenGothic: rotation speeds of slow movers are scaled up, otherwise e.g. temple doors take minutes.
        private const float _lowRotationSpeed = 0.006f;
        private const float _lowRotationSpeedFactor = 300f;

        // OpenGothic: G2's rocking harbour boats keep their slow speed (factor 7, measured) - with 300 they shook.
        // Like them The Chronicles Of Myrtana's (Gothic 2 mod) boats in its harbour and at the coast.
        private const float _boatRotationSpeedFactor = 7f;
        private static readonly string[] _boatNamePrefixes =
        {
            "NW_HARBOUR_BOAT_", "HARBOURBOAT", "Q308_MOVER_BOAT_", "P17_BOAT_"
        };

        private IMover _mover;
        private string _chainTarget;

        private (Vector3 pos, Quaternion rot)[] _keyframes;

        // Seconds from keyframe i to keyframe i + 1 (cyclic) at _segmentSpeed, the VOB's speed when they were computed.
        private float[] _segmentSeconds;
        private float _segmentSpeed;
        private bool _isOpen;
        private bool _isMoving;
        // A triggered loop mover: it runs while its GO is active (culling stops the coroutine, OnEnable resumes).
        private bool _isLooping;
        private int _currentKeyIndex;

        // Key restored from a save game, applied in Start() (after the child VOBs are created).
        private int _savedKeyIndex;

        // The running move (MoveTo()): segment, its progress (0...1 of its time), direction and destination key.
        private int _segmentStart;
        private int _segmentEnd;
        private float _segmentProgress;
        private int _moveStep;
        private int _moveDestination;

        // A move stopped by culling (OnDisable): its segment and progress are in the VOB, OnEnable continues it.
        private bool _isMoveSuspended;

        // An OpenTime mover waits to close (StayOpen()). The wait is a coroutine: culling ends it, OnEnable restarts it.
        private bool _isStayingOpen;
        private Coroutine _stayOpen;

        // The nearest mover above this one (SetPose()), looked up once - "none" is a valid answer, hence the flag.
        private MoverAdapter _parentMover;
        private bool _isParentMoverResolved;

        /// <summary>
        /// The VOB keeps the current key for save games (zCMover actKeyframe).
        /// </summary>
        private int CurrentKeyIndex
        {
            get => _currentKeyIndex;
            set
            {
                _currentKeyIndex = value;
                _mover.ActKeyframe = value;
            }
        }

        private void Awake()
        {
            this.Inject();
            GlobalEventDispatcher.StoreWorldStateStart.AddListener(StoreMoveState);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.StoreWorldStateStart.RemoveListener(StoreMoveState);
            DamageTargets.Unregister(transform);
        }

        // Moved to another parent: the parent mover is looked up again.
        private void OnTransformParentChanged() => _isParentMoverResolved = false;

        // Culling deactivates the GO and stops its coroutines: a loop or a move goes on where it stopped once it's back,
        // an open OpenTime mover waits its whole stay-open time again.
        private void OnEnable()
        {
            if (_isLooping && !_isMoving)
                StartCoroutine(Loop(_segmentProgress));
            if (_isMoveSuspended)
            {
                _isMoveSuspended = false;
                ResumeSavedMove();
            }
            if (_isStayingOpen && _stayOpen == null && !_isMoving)
                StayOpen();
        }

        private void OnDisable()
        {
            _stayOpen = null;
            if (_isLooping)
            {
                _isMoving = false;
            }
            else if (_isMoving)
            {
                // Without it the mover stood still forever (_isMoving) and the scripts saw it moving (moverState).
                StoreRunningMove();
                _isMoving = false;
                _isMoveSuspended = true;
            }
        }

        private void Start()
        {
            if (_keyframes == null || _savedKeyIndex < 0 || _savedKeyIndex >= _keyframes.Length)
                return;

            // Chained movers restore their own key and move. No trigger is sent.
            if (_savedKeyIndex > 0)
            {
                SetPose(_keyframes[_savedKeyIndex].pos, _keyframes[_savedKeyIndex].rot);
                _currentKeyIndex = _savedKeyIndex;
                _isOpen = true;
                Logger.Log($"[MoverAdapter] {_mover.Name} restored at key {_savedKeyIndex}.", LogCat.Vob);
            }

            ResumeSavedMove();
            if (!_isMoving)
                StayOpen();
        }

        /// <summary>
        /// Like Gothic, a save game stores a running move in the mover's save fields: the segment (actKeyframe ->
        /// nextKeyframe), the position inside it (actKeyframeF), the direction (advanceDir) and opening/closing
        /// (moverState). Written when the world is saved or left.
        /// </summary>
        private void StoreMoveState(bool isSaving)
        {
            // A move suspended by culling is in the VOB already.
            if (_mover == null || _isMoveSuspended)
                return;

            if (_isLooping)
            {
                _mover.SetLoopRunning(_currentKeyIndex, _segmentProgress);
                return;
            }

            if (_isMoving)
            {
                StoreRunningMove();
                return;
            }

            _mover.ActKeyframe = _currentKeyIndex;
            _mover.NextKeyframe = _currentKeyIndex;
            _mover.ActKeyframeF = _currentKeyIndex;
            _mover.AdvanceDir = 0;
            _mover.MoverState = (int)(_isOpen ? VmGothicEnums.MoverState.Open : VmGothicEnums.MoverState.Closed);
        }

        private void StoreRunningMove()
        {
            _mover.ActKeyframe = _segmentStart;
            _mover.NextKeyframe = _segmentEnd;
            _mover.ActKeyframeF = _segmentStart + _moveStep * _segmentProgress;
            _mover.AdvanceDir = _moveStep;
            SetMoverState(true, _moveDestination != 0);
        }

        /// <summary>
        /// The scripts read it (Ikarus' zCMover.moverState): opening/closing while moving (towards a key other than the
        /// first / the first), open/closed once there. Loop movers keep theirs: "opening" means their loop runs
        /// (IsLoopRunning).
        /// </summary>
        private void SetMoverState(bool isMoving, bool isOpen)
        {
            if (_mover.Behavior == MoverBehavior.Loop)
                return;

            _mover.MoverState = (int)(isMoving
                ? isOpen ? VmGothicEnums.MoverState.Opening : VmGothicEnums.MoverState.Closing
                : isOpen ? VmGothicEnums.MoverState.Open : VmGothicEnums.MoverState.Closed);
        }

        /// <summary>
        /// A move saved while running (StoreMoveState()) continues inside its segment, without start sound. It ends
        /// like the original move: opening at the last key, closing at the first. SingleKeys movers (goto messages)
        /// stop at the segment's end key.
        /// </summary>
        private void ResumeSavedMove()
        {
            // A running loop (saved, or triggered before this GO was created) goes on inside its segment.
            if (_mover.IsLoopRunning())
            {
                if (_isLooping)
                    return;

                _currentKeyIndex = Mathf.Clamp(_mover.ActKeyframe, 0, _keyframes.Length - 1);
                StartLoop(Mathf.Clamp01(_mover.ActKeyframeF - _currentKeyIndex));
                return;
            }

            var state = (VmGothicEnums.MoverState)_mover.MoverState;
            var step = Mathf.RoundToInt(_mover.AdvanceDir);
            var from = _mover.ActKeyframe;
            var next = _mover.NextKeyframe;
            if (state is not (VmGothicEnums.MoverState.Opening or VmGothicEnums.MoverState.Closing) ||
                Mathf.Abs(step) != 1 || _keyframes.Length < 2 || from < 0 || from >= _keyframes.Length ||
                next != (from + step + _keyframes.Length) % _keyframes.Length)
                return;

            var isOpening = state == VmGothicEnums.MoverState.Opening;
            var destination = _mover.Behavior == MoverBehavior.SingleKeys
                ? next
                : isOpening ? _keyframes.Length - 1 : 0;
            var progress = Mathf.Clamp01(Mathf.Abs(_mover.ActKeyframeF - from));
            Logger.Log($"[MoverAdapter] {_mover.Name} continues its move [{from}]->[{next}] ({progress:P0}) " +
                       $"to key {destination}.", LogCat.Vob);

            _currentKeyIndex = from;
            StartCoroutine(MoveTo(from, destination, step, null, isOpening ? _mover.SfxOpenEnd : _mover.SfxCloseEnd,
                () =>
                {
                    CurrentKeyIndex = destination;
                    _isOpen = destination != 0;
                    TriggerChainedMover(opening: _isOpen);
                    StayOpen();
                }, progress));
        }

        public void Init(IMover mover, string chainTarget = "")
        {
            _mover = mover;
            _chainTarget = chainTarget;
            DamageTargets.RegisterIf(_mover.ReactToOnDamage, transform);

            var raw = mover.Keyframes;
            _keyframes = new (Vector3, Quaternion)[raw.Count];
            for (var i = 0; i < raw.Count; i++)
            {
                var pos = raw[i].Position.ToUnityVector();
                var r = raw[i].Rotation;
                var rot = new Quaternion(r.X, r.Y, r.Z, -r.W); // Gothic→Unity: negate W, same as AnimationService
                _keyframes[i] = (pos, rot);
            }

            MakeKeyframesRelativeToVob(mover);

            _segmentSeconds = new float[_keyframes.Length];
            CalculateAllSegmentSeconds();

            if (_keyframes.Length > 0)
                SetPose(_keyframes[0].pos, _keyframes[0].rot);

            // A save game (or a world we left) stores the reached key.
            _savedKeyIndex = mover.ActKeyframe;

            Logger.Log($"[MoverAdapter] {mover.Name} init - {_keyframes.Length} keyframes, speed={mover.Speed}",
                LogCat.Vob);
        }

        /// <summary>
        /// Keyframes count from where the VOB stands (G2 Irdorath's gates stand away from their keyframes).
        /// </summary>
        private void MakeKeyframesRelativeToVob(IMover mover)
        {
            if (!MoverKeyframeDomain.RelativeToVob(_keyframes, mover.Position.ToUnityVector(),
                    mover.Rotation.ToUnityQuaternion(), mover.ActKeyframe, mover.ActKeyframeF,
                    out var positionOffset, out var rotationAngle))
                return;

            Logger.Log($"[MoverAdapter] {mover.Name} keyframes relative to the VOB - offset {positionOffset} " +
                       $"({positionOffset.magnitude:F2} m), {rotationAngle:F1} deg", LogCat.Vob);
        }

        /// <summary>
        /// Hit by an arrow, bolt or spell: a mover with reactToOnDamage acts like it was triggered.
        /// </summary>
        public void OnDamage(NpcContainer attacker)
        {
            if (_mover == null || !_mover.ReactToOnDamage)
                return;

            Logger.Log($"[MoverAdapter] {_mover.Name} hit by a projectile", LogCat.Vob);
            OnTrigger();
        }

        /// <summary>
        /// Like the engine (OpenGothic MoveTrigger moves the local transform), a mover below another mover moves along
        /// with it - its keyframes count from where the parent mover started. G2's Jharkendar portal: the petals are
        /// movers below movers; set in world space they ignored their parent. Found on BoroBongo's branch.
        /// </summary>
        private void SetPose(Vector3 position, Quaternion rotation)
        {
            if (!_isParentMoverResolved)
            {
                _parentMover = transform.parent != null ? transform.parent.GetComponentInParent<MoverAdapter>() : null;
                _isParentMoverResolved = true;
            }

            if (_parentMover != null)
                _parentMover.MapFromStartPose(ref position, ref rotation);
            transform.SetPositionAndRotation(position, rotation);
        }

        /// <summary>
        /// A pose given relative to this mover's start (keyframe 0), moved along with this mover's current pose.
        /// </summary>
        private void MapFromStartPose(ref Vector3 position, ref Quaternion rotation)
        {
            if (_keyframes == null || _keyframes.Length == 0)
                return;

            var (startPos, startRot) = _keyframes[0];
            var delta = transform.rotation * Quaternion.Inverse(startRot);
            position = transform.position + delta * (position - startPos);
            rotation = delta * rotation;
        }

        private void CalculateAllSegmentSeconds()
        {
            _segmentSpeed = _mover.Speed;
            for (var i = 0; i < _keyframes.Length; i++)
                _segmentSeconds[i] = CalculateSegmentSeconds(i, (i + 1) % _keyframes.Length, _segmentSpeed);
        }

        /// <summary>
        /// The scripts changed the VOB's speed (Ikarus' zCMover.moveSpeed: The Chronicles Of Myrtana slows gates and
        /// platforms down): the segments take the new time. A running segment keeps its progress.
        /// </summary>
        /// <returns>True if the speed changed.</returns>
        private bool UpdateSegmentSpeed()
        {
            // Exactly the value it was computed for: any write counts.
            // ReSharper disable once CompareOfFloatsByEqualityOperator
            if (_mover.Speed == _segmentSpeed)
                return false;

            Logger.Log($"[MoverAdapter] {_mover.Name} speed {_segmentSpeed} -> {_mover.Speed}", LogCat.Vob);
            CalculateAllSegmentSeconds();
            return true;
        }

        /// <summary>
        /// Gothic's mover speed is cm per millisecond for moving segments (OpenGothic: ticks = length / speed).
        /// Rotation-only segments treat it as rotations per second (slow ones scaled up, see OpenGothic
        /// scaleRotSpeed - boats less, IsBoat()).
        /// </summary>
        private float CalculateSegmentSeconds(int from, int to, float speed)
        {
            if (speed <= 0f)
                return 0f;

            var lengthCm = Vector3.Distance(_keyframes[from].pos, _keyframes[to].pos) * 100f;
            float milliseconds;
            if (lengthCm > _rotationOnlyThresholdCm)
            {
                milliseconds = lengthCm / speed;
            }
            else
            {
                var angle = Quaternion.Angle(_keyframes[from].rot, _keyframes[to].rot);
                var rotationSpeed = IsBoat() ? speed * _boatRotationSpeedFactor
                    : speed < _lowRotationSpeed ? speed * _lowRotationSpeedFactor
                    : speed;
                milliseconds = angle / 360f * 1000f / rotationSpeed;
            }

            return Mathf.Max(1f, milliseconds) / 1000f;
        }

        private bool IsBoat()
        {
            var name = _mover.Name ?? string.Empty;
            foreach (var prefix in _boatNamePrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Trigger event, behaves per zCMover behavior (OpenGothic MoveTrigger::onTrigger).
        /// SingleKeys movers ignore it - they are driven by goto messages only (GoToKey*).
        /// Loop movers start their endless loop (StartLoop).
        /// A culled mover (inactive GO) only takes a loop start - the other moves need it active.
        /// </summary>
        public void OnTrigger()
        {
            // Switched off by a message filter (VobService.DispatchEnable), like the engine's disabled trigger.
            if (!_mover.IsEnabled)
                return;

            if (_mover.Behavior == MoverBehavior.Loop)
            {
                StartLoop(0f);
                return;
            }

            if (!isActiveAndEnabled)
                return;

            switch (_mover.Behavior)
            {
                case MoverBehavior.TriggerControl:
                    Open();
                    break;
                case MoverBehavior.OpenTime:
                    // Triggered again while it stays open: it waits the whole time again (OpenGothic OpenTimed).
                    if (_isStayingOpen)
                        StayOpen();
                    else
                        Open();
                    break;
                case MoverBehavior.SingleKeys:
                    break;
                default: // Toggle
                    Toggle();
                    break;
            }
        }

        /// <summary>
        /// OpenGothic's Loop state: once triggered, a loop mover never stops (further triggers change nothing).
        /// Without two keys or speed it can't move, like there.
        /// </summary>
        private void StartLoop(float startProgress)
        {
            if (_isLooping || _keyframes == null || _keyframes.Length < 2 || _segmentSeconds[0] <= 0f)
                return;

            _isLooping = true;
            _segmentProgress = startProgress;
            Logger.Log($"[MoverAdapter] {_mover.Name} loops from key {_currentKeyIndex} ({startProgress:P0}).",
                LogCat.Vob);
            if (isActiveAndEnabled)
                StartCoroutine(Loop(startProgress));
        }

        /// <summary>
        /// Key after key, the last one back to the first, without an end: no start/end sounds, and only the
        /// Segment* speed types ease (OpenGothic calcProgress: a loop has no first or last segment).
        /// startProgress (0...1) continues inside the current segment.
        /// </summary>
        private IEnumerator Loop(float startProgress)
        {
            _isMoving = true;
            _moveStep = 1;
            var count = _keyframes.Length;
            var progress = startProgress;
            while (true)
            {
                var segmentStart = _currentKeyIndex;
                var segmentEnd = (segmentStart + 1) % count;
                UpdateSegmentSpeed();
                var duration = _segmentSeconds[segmentStart];
                // The scripts stopped it (speed 0): it stands until they give it a speed again.
                if (duration <= 0f)
                {
                    yield return null;
                    continue;
                }

                _segmentStart = segmentStart;
                _segmentEnd = segmentEnd;
                _moveDestination = segmentEnd;

                var (startPos, startRot) = _keyframes[segmentStart];
                var (endPos, endRot) = _keyframes[segmentEnd];
                var elapsed = progress * duration;
                while (elapsed < duration)
                {
                    if (UpdateSegmentSpeed())
                        (elapsed, duration) = KeepProgress(elapsed, duration, _segmentSeconds[segmentStart]);
                    elapsed += Time.deltaTime;
                    _segmentProgress = Mathf.Clamp01(elapsed / duration);
                    var t = ApplySpeedCurve(_segmentProgress, false, false);
                    SetPose(Vector3.Lerp(startPos, endPos, t), Quaternion.Slerp(startRot, endRot, t));
                    yield return null;
                }

                progress = 0f;
                _segmentProgress = 0f;
                CurrentKeyIndex = segmentEnd;
            }
        }

        /// <summary>
        /// Untrigger event: only trigger-controlled movers close again (OpenGothic MoveTrigger::onUntrigger).
        /// </summary>
        public void OnUntrigger()
        {
            if (_mover.IsEnabled && _mover.Behavior == MoverBehavior.TriggerControl)
                Close();
        }

        public void Toggle()
        {
            if (_isMoving)
                return;

            if (_isOpen)
                Close();
            else
                Open();
        }

        public void Open()
        {
            if (_isMoving || _isOpen)
                return;

            Logger.Log($"[MoverAdapter] {_mover.Name} Open(), chainTarget='{_chainTarget}'", LogCat.Vob);
            if (_keyframes != null && _keyframes.Length >= 2)
            {
                var lastIndex = _keyframes.Length - 1;
                StartCoroutine(MoveTo(_currentKeyIndex, lastIndex, 1, _mover.SfxOpenStart, _mover.SfxOpenEnd, () =>
                {
                    CurrentKeyIndex = lastIndex;
                    _isOpen = true;
                    TriggerChainedMover(opening: true);
                    StayOpen();
                }));
            }
            else
            {
                CurrentKeyIndex = _keyframes != null ? _keyframes.Length - 1 : 0;
                _isOpen = true;
                SetMoverState(false, true);
                TriggerChainedMover(opening: true);
            }
        }

        public void Close()
        {
            if (_isMoving || !_isOpen)
                return;

            Logger.Log($"[MoverAdapter] {_mover.Name} Close(), chainTarget='{_chainTarget}'", LogCat.Vob);
            StopStayingOpen();
            if (_keyframes != null && _keyframes.Length >= 2)
            {
                StartCoroutine(MoveTo(_currentKeyIndex, 0, -1, _mover.SfxCloseStart, _mover.SfxCloseEnd, () =>
                {
                    CurrentKeyIndex = 0;
                    _isOpen = false;
                    TriggerChainedMover(opening: false);
                }));
            }
            else
            {
                CurrentKeyIndex = 0;
                _isOpen = false;
                SetMoverState(false, false);
                TriggerChainedMover(opening: false);
            }
        }

        /// <summary>
        /// An open OpenTime mover closes after its stay-open time, like the engine (OpenGothic MoveTrigger OpenTimed).
        /// Called again, the time starts over. Other movers, or a closed one: nothing.
        /// </summary>
        private void StayOpen()
        {
            if (_mover.Behavior != MoverBehavior.OpenTime || !_isOpen)
                return;

            StopStayingOpen();
            _isStayingOpen = true;
            if (!isActiveAndEnabled)
                return;

            var seconds = Mathf.Max(0f, (float)_mover.StayOpenTime.TotalSeconds);
            Logger.Log($"[MoverAdapter] {_mover.Name} stays open for {seconds:0.#} s.", LogCat.Vob);
            _stayOpen = StartCoroutine(CloseAfter(seconds));
        }

        private void StopStayingOpen()
        {
            _isStayingOpen = false;
            if (_stayOpen != null)
                StopCoroutine(_stayOpen);
            _stayOpen = null;
        }

        private IEnumerator CloseAfter(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            _stayOpen = null;
            _isStayingOpen = false;
            Close();
        }

        public void GoToKeyNext()
        {
            if (_isMoving || _keyframes == null || _keyframes.Length < 2)
                return;

            var from = _currentKeyIndex;
            var to = (_currentKeyIndex + 1) % _keyframes.Length;
            Logger.Log($"[MoverAdapter] {_mover.Name} GoToKeyNext() [{from}]->[{to}]", LogCat.Vob);
            StartCoroutine(MoveTo(from, to, 1, _mover.SfxOpenStart, _mover.SfxOpenEnd, () =>
            {
                CurrentKeyIndex = to;
                _isOpen = to != 0;
                TriggerChainedMover(opening: _isOpen);
            }));
        }

        public void GoToKeyPrev()
        {
            if (_isMoving || _keyframes == null || _keyframes.Length < 2)
                return;

            var from = _currentKeyIndex;
            var to = (_currentKeyIndex - 1 + _keyframes.Length) % _keyframes.Length;
            Logger.Log($"[MoverAdapter] {_mover.Name} GoToKeyPrev() [{from}]->[{to}]", LogCat.Vob);
            StartCoroutine(MoveTo(from, to, -1, _mover.SfxCloseStart, _mover.SfxCloseEnd, () =>
            {
                CurrentKeyIndex = to;
                _isOpen = to != 0;
                TriggerChainedMover(opening: _isOpen);
            }));
        }

        public void GoToKeyFixed(int key, bool direct)
        {
            if (_isMoving || _keyframes == null || _keyframes.Length == 0)
                return;

            key = Mathf.Clamp(key, 0, _keyframes.Length - 1);
            if (key == _currentKeyIndex)
                return;

            Logger.Log($"[MoverAdapter] {_mover.Name} GoToKeyFixed(key={key}, direct={direct}) from={_currentKeyIndex}",
                LogCat.Vob);

            if (direct)
            {
                SetPose(_keyframes[key].pos, _keyframes[key].rot);
                CurrentKeyIndex = key;
                _isOpen = key != 0;
                SetMoverState(false, _isOpen);
                TriggerChainedMover(opening: _isOpen);
            }
            else
            {
                var isForward = key > _currentKeyIndex;
                var sfxStart = isForward ? _mover.SfxOpenStart : _mover.SfxCloseStart;
                var sfxEnd = isForward ? _mover.SfxOpenEnd : _mover.SfxCloseEnd;
                var targetKey = key;
                StartCoroutine(MoveTo(_currentKeyIndex, targetKey, isForward ? 1 : -1, sfxStart, sfxEnd, () =>
                {
                    CurrentKeyIndex = targetKey;
                    _isOpen = targetKey != 0;
                    TriggerChainedMover(opening: _isOpen);
                }));
            }
        }

        private void TriggerChainedMover(bool opening)
        {
            if (string.IsNullOrEmpty(_chainTarget))
                return;

            if (!_vobService.TryGetMovers(_chainTarget, out var containers))
            {
                // Target isn't a mover (trigger list, script, ...): OpenGothic sends it a trigger event whenever
                // a move ends (MoveTrigger::postProcessTrigger), for opening and closing alike.
                _vobService.DispatchTrigger(_chainTarget, _mover.Name);
                return;
            }

            foreach (var container in containers)
            {
                if (container?.Go == null)
                    continue;

                var chained = container.Go.GetComponentInChildren<MoverAdapter>();
                if (chained == null)
                    continue;

                if (opening)
                    chained.Open();
                else
                    chained.Close();
            }
        }

        /// <summary>
        /// Moves keyframe by keyframe from fromIdx to toIdx (step +1 or -1, cyclic), each segment with its own
        /// duration. startProgress (0...1) skips the beginning of the first segment (a move continued from a save).
        /// </summary>
        private IEnumerator MoveTo(int fromIdx, int toIdx, int step, string sfxStart, string sfxEnd, Action onDone,
            float startProgress = 0f)
        {
            _isMoving = true;
            _moveStep = step;
            _moveDestination = toIdx;
            SetMoverState(true, toIdx != 0);
            PlaySfx(sfxStart);

            var count = _keyframes.Length;
            var segmentStart = fromIdx;
            while (segmentStart != toIdx)
            {
                var segmentEnd = (segmentStart + step + count) % count;
                // Moving backwards runs the segment that starts at the lower keyframe in reverse.
                var segmentIndex = step > 0 ? segmentStart : segmentEnd;
                var duration = _segmentSeconds[segmentIndex];
                var isFirstSegment = segmentStart == fromIdx;
                var isLastSegment = segmentEnd == toIdx;
                _segmentStart = segmentStart;
                _segmentEnd = segmentEnd;

                var (startPos, startRot) = _keyframes[segmentStart];
                var (endPos, endRot) = _keyframes[segmentEnd];
                var elapsed = isFirstSegment ? startProgress * duration : 0f;
                while (elapsed < duration)
                {
                    if (UpdateSegmentSpeed())
                        (elapsed, duration) = KeepProgress(elapsed, duration, _segmentSeconds[segmentIndex]);
                    elapsed += Time.deltaTime;
                    _segmentProgress = Mathf.Clamp01(elapsed / duration);
                    var t = ApplySpeedCurve(_segmentProgress, isFirstSegment, isLastSegment);
                    SetPose(Vector3.Lerp(startPos, endPos, t), Quaternion.Slerp(startRot, endRot, t));
                    yield return null;
                }

                SetPose(endPos, endRot);
                segmentStart = segmentEnd;
            }

            PlaySfx(sfxEnd);
            _isMoving = false;
            SetMoverState(false, toIdx != 0);
            onDone?.Invoke();
        }

        /// <summary>
        /// A segment's time changed (UpdateSegmentSpeed()): elapsed so that it is as far into the segment as before.
        /// </summary>
        private static (float elapsed, float duration) KeepProgress(float elapsed, float oldDuration,
            float newDuration)
        {
            var progress = oldDuration > 0f ? Mathf.Clamp01(elapsed / oldDuration) : 1f;
            return (progress * newDuration, newDuration);
        }

        /// <summary>
        /// OpenGothic calcProgress: "slow" types ease only the first/last segment of a move, the Segment* types
        /// ease every segment.
        /// </summary>
        private float ApplySpeedCurve(float t, bool isFirstSegment, bool isLastSegment)
        {
            var slowStart = (2 - t) * t * t;
            var slowEnd = ((1 - t) * t + 1) * t;
            var slowStartEnd = (3 - 2 * t) * t * t;

            switch (_mover.SpeedType)
            {
                case MoverSpeedType.SlowStartEnd:
                    if (isFirstSegment && isLastSegment)
                        return slowStartEnd;
                    if (isFirstSegment)
                        return slowStart;
                    return isLastSegment ? slowEnd : t;
                case MoverSpeedType.SegmentSlowStartEnd:
                    return slowStartEnd;
                case MoverSpeedType.SlowStart:
                    return isFirstSegment ? slowStart : t;
                case MoverSpeedType.SegmentSlowStart:
                    return slowStart;
                case MoverSpeedType.SlowEnd:
                    return isLastSegment ? slowEnd : t;
                case MoverSpeedType.SegmentSlowEnd:
                    return slowEnd;
                default:
                    return t;
            }
        }

        private void PlaySfx(string sfxName)
        {
            if (string.IsNullOrEmpty(sfxName))
                return;

            var clip = _audioService.GetRandomSoundClip(sfxName);
            if (clip != null)
                _audioService.PlaySfxAtPoint(clip, transform.position);
        }
    }
}

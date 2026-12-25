using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Vob.VobItem
{
    /// <summary>
    /// "With telekinesis you see items better from afar": while the spell is drawn, the names of the nearest items in
    /// view within TelekinesisPreviewRadius show faintly (VRFocus.SetPreviewed) - not only the one the hand hovers.
    /// Pulling is unchanged: the hand still has to hover the item (VRTelekinesisSpell).
    /// Quest 2 cost: one overlap query at TelekinesisPreviewInterval (4 Hz), at most TelekinesisPreviewMaxNames names
    /// and sight rays, no allocations; nothing runs while the spell isn't drawn. Worker of VRTelekinesisSpell
    /// (new VRTelekinesisPreview().Inject(), Tick per frame, Stop when a pull starts or the spell ends - a missed pull
    /// keeps it). Map: Docs/vr-magic.md.
    /// </summary>
    public class VRTelekinesisPreview
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;

        // Items around the head - item colliders are a few per item, the near ones of a room fit.
        private const int _overlapBufferSize = 64;
        // Candidates of one scan - twice the names, so some behind a wall still leave enough in sight.
        private const int _maxCandidates = VRConstants.Magic.TelekinesisPreviewMaxNames * 2;

        private static readonly int _itemMask = 1 << Constants.VobItemLayer;
        private static readonly int _worldMask = 1 << Constants.DefaultLayer;
        private static readonly float _viewCos = Mathf.Cos(VRConstants.Magic.TelekinesisPreviewViewAngle *
                                                           Mathf.Deg2Rad);

        private readonly Collider[] _overlapHits = new Collider[_overlapBufferSize];
        // Candidates of one scan, nearest first (insertion sort into a fixed array).
        private readonly VRFocus[] _candidates = new VRFocus[_maxCandidates];
        private readonly float[] _candidateDistances = new float[_maxCandidates];
        private readonly Vector3[] _candidateCenters = new Vector3[_maxCandidates];
        private int _candidateCount;
        // The names shown right now.
        private readonly VRFocus[] _shown = new VRFocus[VRConstants.Magic.TelekinesisPreviewMaxNames];
        private int _shownCount;

        private bool _isActive;
        private float _nextScanTime;
        // One-shot warnings: no head to look from, the overlap buffer full (far items may be missed).
        private bool _isNoHeadLogged;
        private bool _isBufferFullLogged;

        /// <summary>
        /// Every frame while the drawn spell can be cast: scans at TelekinesisPreviewInterval.
        /// </summary>
        public void Tick()
        {
            if (!_isActive)
            {
                _isActive = true;
                _nextScanTime = 0f;
                Logger.Log("[VRTelekinesisPreview] Telekinesis drawn - item preview on", LogCat.VR);
            }

            if (Time.time < _nextScanTime)
                return;
            _nextScanTime = Time.time + VRConstants.Magic.TelekinesisPreviewInterval;
            Scan();
        }

        /// <summary>
        /// The spell is gone, cast or can't be cast right now: all preview names off.
        /// </summary>
        public void Stop()
        {
            if (!_isActive)
                return;
            _isActive = false;
            ClearShown();
            Logger.Log("[VRTelekinesisPreview] Item preview off", LogCat.VR);
        }

        private void ClearShown()
        {
            for (var i = 0; i < _shownCount; i++)
            {
                if (_shown[i] != null)
                    _shown[i].SetPreviewed(false);
                _shown[i] = null;
            }
            _shownCount = 0;
        }

        /// <summary>
        /// An item lying in the world: a Gothic item (the slots' rule), not in a hand.
        /// </summary>
        private static bool IsPreviewable(VRFocus focus)
        {
            var container = focus.VobContainer;
            return VrSocketSlot.IsItem(container) && !container.IsHeldByPlayer;
        }

        private void Scan()
        {
            var head = _vrPlayerService.Rig?.Head;
            if (head == null)
            {
                if (!_isNoHeadLogged)
                {
                    _isNoHeadLogged = true;
                    Logger.LogWarning("[VRTelekinesisPreview] No VR head - preview names off", LogCat.VR);
                }
                ClearShown();
                return;
            }

            CollectCandidates(head.position, head.forward);

            // Names no longer among the nearest go off, the new ones on (SetPreviewed ignores no change - and turns a
            // name on again that culling had reset).
            for (var i = 0; i < _shownCount; i++)
            {
                if (_shown[i] != null && !IsCandidate(_shown[i]))
                    _shown[i].SetPreviewed(false);
                _shown[i] = null;
            }
            for (var i = 0; i < _candidateCount; i++)
            {
                _candidates[i].SetPreviewed(true);
                _shown[i] = _candidates[i];
                _candidates[i] = null;
            }
            _shownCount = _candidateCount;
        }

        /// <summary>
        /// The nearest items in view and in sight of the head, at most TelekinesisPreviewMaxNames, nearest first.
        /// </summary>
        private void CollectCandidates(Vector3 headPosition, Vector3 viewDirection)
        {
            _candidateCount = 0;
            var count = Physics.OverlapSphereNonAlloc(headPosition, VRConstants.Magic.TelekinesisPreviewRadius,
                _overlapHits, _itemMask, QueryTriggerInteraction.Ignore);
            if (count == _overlapBufferSize && !_isBufferFullLogged)
            {
                _isBufferFullLogged = true;
                Logger.LogWarning("[VRTelekinesisPreview] Overlap buffer full - some near items may get no name",
                    LogCat.VR);
            }

            for (var i = 0; i < count; i++)
            {
                var hit = _overlapHits[i];
                _overlapHits[i] = null;

                // VRFocus sits on the item's root next to its Rigidbody, the colliders are on it or below.
                var root = hit.attachedRigidbody != null ? hit.attachedRigidbody.gameObject : hit.gameObject;
                if (!root.TryGetComponent<VRFocus>(out var focus) || !focus.isActiveAndEnabled ||
                    IsCandidate(focus) || !IsPreviewable(focus))
                    continue;

                var center = hit.bounds.center;
                var toItem = center - headPosition;
                var distance = toItem.magnitude;
                if (distance <= 0f || Vector3.Dot(viewDirection, toItem / distance) < _viewCos)
                    continue;

                Insert(focus, distance, center);
            }

            // Sight rays for the nearest only, until the names are full - an item behind a wall shows no name.
            var visible = 0;
            for (var i = 0; i < _candidateCount && visible < VRConstants.Magic.TelekinesisPreviewMaxNames; i++)
            {
                var toItem = _candidateCenters[i] - headPosition;
                var rayLength = _candidateDistances[i] - VRConstants.Magic.TelekinesisPreviewSightTolerance;
                if (rayLength > 0f && Physics.Raycast(headPosition, toItem / _candidateDistances[i], rayLength,
                        _worldMask, QueryTriggerInteraction.Ignore))
                    continue;

                _candidates[visible] = _candidates[i];
                _candidateDistances[visible] = _candidateDistances[i];
                _candidateCenters[visible] = _candidateCenters[i];
                visible++;
            }
            for (var i = visible; i < _candidateCount; i++)
                _candidates[i] = null;
            _candidateCount = visible;
        }

        /// <summary>
        /// Keeps the candidates sorted by distance; a farther one than all of a full list is dropped.
        /// </summary>
        private void Insert(VRFocus focus, float distance, Vector3 center)
        {
            var max = _candidates.Length;
            if (_candidateCount == max && distance >= _candidateDistances[max - 1])
                return;

            var index = _candidateCount < max ? _candidateCount++ : max - 1;
            while (index > 0 && _candidateDistances[index - 1] > distance)
            {
                _candidates[index] = _candidates[index - 1];
                _candidateDistances[index] = _candidateDistances[index - 1];
                _candidateCenters[index] = _candidateCenters[index - 1];
                index--;
            }
            _candidates[index] = focus;
            _candidateDistances[index] = distance;
            _candidateCenters[index] = center;
        }

        private bool IsCandidate(VRFocus focus)
        {
            for (var i = 0; i < _candidateCount; i++)
            {
                if (_candidates[i] == focus)
                    return true;
            }
            return false;
        }
    }
}

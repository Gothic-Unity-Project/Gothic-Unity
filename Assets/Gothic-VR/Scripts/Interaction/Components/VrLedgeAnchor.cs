using Gothic.Core.Logging;
using Gothic.Core.Models.Movement;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Interaction.Components
{
    /// <summary>
    /// Grab point on a climbable lip, put under a hand by VrLedgeClimb. Gothic's world has no climbable marks, so the
    /// backend's climb interactable (XRI: ClimbInteractable) lives here and moves to whichever lip a hand reaches.
    ///
    /// Its layer (ClimbAnchor) collides with nothing: only the hands' grab casts find it, the player's ground,
    /// teleport and room checks don't. Its box may therefore stick out of the wall.
    /// Its Rigidbody (needed by XRI's ClimbInteractable) is kinematic: it doesn't fall, and moving it reaches the
    /// physics scene at once, without a global Physics.SyncTransforms() (Physics.autoSyncTransforms is off).
    /// Local axes: x along the lip, y up, z into the wall.
    /// In a jump (VrLedgeReach's jump reach) the box stretches from the lip to the hand (ReachTo), so that the hand
    /// can grip from further away: GetGripOffset (IVrGripOffset) is then how far the backend pulls the body for the
    /// hand to sit on the lip. The box shrinks back by itself once it's placed, hidden, gripped or let go.
    /// </summary>
    [RequireComponent(typeof(VrInteractable), typeof(Rigidbody))]
    public class VrLedgeAnchor : MonoBehaviour, IVrGripOffset
    {
        [Tooltip("Grab box in m along the lip (x), up (y) and into the wall (z), centered on the lip.")]
        [SerializeField]
        private Vector3 _size = new(0.4f, 0.12f, 0.12f);

        [SerializeField] private BoxCollider _collider;

        [Tooltip("Glowing strip on the lip (hint Glow). Its color is the full glow, positions are local. " +
                 "On a rendered layer, as the anchor's layer may be culled.")]
        [SerializeField]
        private LineRenderer _glow;

        [Tooltip("Alpha of the strip's color when the hand is at the lip.")] [SerializeField]
        private float _glowAlpha = 0.6f;

        [Tooltip("Length in m of the glowing strip along the lip.")] [SerializeField]
        private float _glowLength = 0.35f;

        // A hand moving less than this (m) doesn't resize the stretched box: no broadphase update per frame.
        private const float ReachResizeStep = 0.01f;

        private Color _glowColor = Color.white;
        private Rigidbody _body;
        private bool _isStretched;
        // The point the box was last stretched to, local.
        private Vector3 _reachPoint;

        public VrInteractable Interactable { get; private set; }

        /// <summary>
        /// The lip this anchor sits on.
        /// </summary>
        public LedgeInfo Info { get; private set; }

        public bool IsPlaced => _collider != null && _collider.enabled;
        public bool IsHeld => Interactable != null && Interactable.IsHeld;

        private void Awake()
        {
            Interactable = GetComponent<VrInteractable>();
            // Subscribed before VrLedgeReach: the box is back on the lip before a grip reaches VrLedgeClimb.
            Interactable.Grabbed += OnGrabbed;
            Interactable.Released += OnReleased;
            _body = GetComponent<Rigidbody>();
            if (!_body.isKinematic)
                Logger.LogWarning($"[Ledge] {name}: the anchor's Rigidbody isn't kinematic, it falls once placed.",
                    LogCat.VR);

            if (_glow != null)
            {
                _glowColor = _glow.startColor;
                _glow.useWorldSpace = false;
                _glow.positionCount = 2;
                _glow.SetPosition(0, new Vector3(-_glowLength / 2f, 0.01f, -0.01f));
                _glow.SetPosition(1, new Vector3(_glowLength / 2f, 0.01f, -0.01f));
            }

            Hide();
        }

        private void OnDestroy()
        {
            if (Interactable == null)
                return;

            Interactable.Grabbed -= OnGrabbed;
            Interactable.Released -= OnReleased;
        }

        /// <summary>
        /// Puts the anchor onto the lip at point (on the lip).
        /// </summary>
        public void Place(LedgeInfo info, Vector3 point)
        {
            Info = info;
            var rotation = Quaternion.LookRotation(-info.WallNormal, Vector3.up);
            transform.SetPositionAndRotation(point, rotation);

            // The body's pose reaches the physics scene at once: the hands' grab casts see the new place this frame.
            _body.position = point;
            _body.rotation = rotation;
            ResetReach();
            _collider.enabled = true;
        }

        /// <summary>
        /// Stretches the grab box from the lip to the point (a hand), padded by half the box's height. The anchor
        /// itself stays on the lip, with its glow strip. Until it's placed, hidden, gripped or let go.
        /// </summary>
        public void ReachTo(Vector3 point)
        {
            var local = transform.InverseTransformPoint(point);
            if (_isStretched && (local - _reachPoint).sqrMagnitude < ReachResizeStep * ReachResizeStep)
                return;

            _reachPoint = local;
            var half = _size / 2f;
            var pad = Vector3.one * half.y;
            var min = Vector3.Min(-half, local - pad);
            var max = Vector3.Max(half, local + pad);
            _collider.center = (min + max) / 2f;
            _collider.size = max - min;
            _isStretched = true;
        }

        public void Hide()
        {
            if (_collider != null)
            {
                ResetReach();
                _collider.enabled = false;
            }

            SetGlow(0f);
        }

        /// <summary>
        /// The point is inside the grab box on the lip (not stretched), grown by margin (m).
        /// </summary>
        public bool Contains(Vector3 point, float margin)
        {
            if (!IsPlaced)
                return false;

            var local = transform.InverseTransformPoint(point);
            var half = _size / 2f + Vector3.one * margin;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        /// <summary>
        /// The point is at most range (m) from the lip and beside the box on the lip, grown by margin (m), along it -
        /// on the open side: not behind the wall's face below the lip (in the wall).
        /// </summary>
        public bool IsWithinReach(Vector3 point, float range, float margin)
        {
            if (!IsPlaced)
                return false;

            var local = transform.InverseTransformPoint(point);
            var half = _size / 2f;
            if (local.z > half.z + margin && local.y < half.y)
                return false;

            var crossSqr = local.y * local.y + local.z * local.z;
            return Mathf.Abs(local.x) <= half.x + margin && crossSqr <= range * range;
        }

        /// <summary>
        /// While stretched (ReachTo): from the point (a hand) to the nearest point of the grab box on the lip, zero
        /// inside it. Not stretched: zero, the hand grips where it is.
        /// </summary>
        public Vector3 GetGripOffset(Vector3 point)
        {
            if (!_isStretched)
                return Vector3.zero;

            var local = transform.InverseTransformPoint(point);
            var half = _size / 2f;
            var onBox = new Vector3(Mathf.Clamp(local.x, -half.x, half.x), Mathf.Clamp(local.y, -half.y, half.y),
                Mathf.Clamp(local.z, -half.z, half.z));
            return transform.TransformPoint(onBox) - point;
        }

        /// <summary>
        /// Within the backend's select event, after the backend pulled the body (IVrGripOffset): the hand holds the
        /// lip, the box goes back onto it - the other hand can't grab the stretched box meanwhile.
        /// </summary>
        private void OnGrabbed(VrGrabArgs args)
        {
            ResetReach();
        }

        private void OnReleased(VrGrabArgs args)
        {
            ResetReach();
        }

        /// <summary>
        /// Back to the grab box on the lip.
        /// </summary>
        private void ResetReach()
        {
            if (!_isStretched)
                return;

            _collider.size = _size;
            _collider.center = Vector3.zero;
            _isStretched = false;
        }

        /// <summary>
        /// Strength 0 (hidden) to 1 (full alpha).
        /// </summary>
        public void SetGlow(float strength)
        {
            if (_glow == null)
                return;

            _glow.enabled = strength > 0f;
            if (!_glow.enabled)
                return;

            // Premultiplied alpha (like the teleport arc's Default-Line): the color fades with the alpha.
            var color = _glowColor * (_glowAlpha * Mathf.Clamp01(strength));
            _glow.startColor = color;
            _glow.endColor = color;
        }
    }
}

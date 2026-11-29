using Gothic.Core.Const;
using Gothic.Core.Domain.Movement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace Gothic.VR.Interaction.Backends.Xri
{
    /// <summary>
    /// The XRI side of sliding down a slope (IVrRig.TryGetGround, IVrRig.SlideVelocity) - HeroSlideService decides,
    /// this only executes. Worker of XriRig.
    /// - The ground probe: one ray straight down from the CharacterController's bottom center, once per frame. A sphere
    ///   cast would also touch stair edges and walls beside the feet and report their steep normals. It sees only the
    ///   Default layer (the world mesh and solid VOBs, like the NPCs' ground ray): an NPC, an item or a movable under
    ///   the feet is no slope - no slide and no blocked jump from a monster's back.
    /// - The slide is a body transformation queued after XRI's own moves (the stick, gravity): it moves the
    ///   CharacterController along the slope (CharacterController.Move, so walls still stop it) and takes back what the
    ///   stick moved up the slope in the same frame (SlopeSlideDomain.RemoveUphill decides how much).
    /// The CharacterController's slopeLimit (prefab) doesn't decide anything here: Gothic's SLIDE_ANGLE does.
    /// </summary>
    public class XriSlopeSlide
    {
        // The ray starts this far above the feet (a foot sunk into the slope) and reaches this far below them: on a
        // 70 deg slope the thin capsule's center hangs ~0.2 m above the ground.
        private const float _probeRise = 0.3f;
        private const float _probeDepth = 0.5f;
        // After XRI's moves (the move provider and gravity queue at priority 0).
        private const int _priority = 10;
        // A larger move in one frame is a teleport, not the stick: nothing is taken back.
        private const float _maxStickMove = 1f;

        private readonly CharacterController _characterController;
        private readonly DelegateXRBodyTransformation _transformation;
        private readonly int _groundMask = 1 << Constants.DefaultLayer;
        private XRBodyTransformer _bodyTransformer;
        private Vector3 _velocity;
        private int _queuedFrame = -1;
        private Vector3 _originBeforeMoves;

        private int _probeFrame = -1;
        private bool _hasGround;
        private Vector3 _groundPoint;
        private Vector3 _groundNormal = Vector3.up;

        public XriSlopeSlide(CharacterController characterController)
        {
            _characterController = characterController;
            _transformation = new DelegateXRBodyTransformation(Apply);
        }

        /// <summary>
        /// A slide is queued for the body - never without a body transformer (nothing would move it, but the rig would
        /// count the hero as grounded and hold his gravity).
        /// </summary>
        public bool IsSliding => _velocity != Vector3.zero && _bodyTransformer != null;

        /// <summary>
        /// Set every frame while sliding: queues the slide for the body transformer's next update.
        /// </summary>
        public Vector3 Velocity
        {
            get => _velocity;
            set
            {
                _velocity = value;
                if (value != Vector3.zero && _bodyTransformer != null && _queuedFrame != Time.frameCount)
                {
                    _queuedFrame = Time.frameCount;
                    _bodyTransformer.QueueTransformation(_transformation, _priority);
                }
            }
        }

        public void SetBodyTransformer(XRBodyTransformer bodyTransformer)
        {
            _bodyTransformer = bodyTransformer;
        }

        /// <summary>
        /// The origin before this update's transformations (XRBodyTransformer.beforeApplyTransformations) - what the
        /// stick moved is measured from it.
        /// </summary>
        public void OnBeforeMoves(Vector3 origin)
        {
            _originBeforeMoves = origin;
        }

        public bool TryGetGround(out Vector3 point, out Vector3 normal)
        {
            if (_probeFrame != Time.frameCount)
            {
                _probeFrame = Time.frameCount;
                Probe();
            }

            point = _groundPoint;
            normal = _groundNormal;
            return _hasGround;
        }

        private void Probe()
        {
            _hasGround = false;
            _groundNormal = Vector3.up;
            if (_characterController == null || !_characterController.enabled)
                return;

            var controllerTransform = _characterController.transform;
            var feet = controllerTransform.TransformPoint(_characterController.center)
                       - Vector3.up * (_characterController.height * 0.5f * controllerTransform.lossyScale.y);
            if (!Physics.Raycast(feet + Vector3.up * _probeRise, Vector3.down, out var hit, _probeRise + _probeDepth,
                    _groundMask, QueryTriggerInteraction.Ignore))
                return;

            _hasGround = true;
            _groundPoint = hit.point;
            _groundNormal = hit.normal;
        }

        private void Apply(XRMovableBody body)
        {
            var velocity = _velocity;
            if (velocity == Vector3.zero)
                return;

            var motion = velocity * Time.deltaTime;
            var moved = body.originTransform.position - _originBeforeMoves;
            moved.y = 0f;
            if (moved.sqrMagnitude < _maxStickMove * _maxStickMove)
                motion += SlopeSlideDomain.RemoveUphill(moved, velocity);

            if (body.constrainedManipulator != null)
                body.constrainedManipulator.MoveBody(motion);
            else
                body.originTransform.position += motion;
        }
    }
}

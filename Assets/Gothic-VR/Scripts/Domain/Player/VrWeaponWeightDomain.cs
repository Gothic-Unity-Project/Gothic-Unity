using System;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Config;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Models.Vob;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Domain.Player
{
    /// <summary>
    /// How a held melee weapon feels in the hand, owned by VrWeaponAttackDomain: the mass and damping of its body by
    /// type and hands, its weight (Immersion option weaponWeight) and the hit-stop. How heavy a weapon is comes from
    /// its requirement against the hero's attribute (ItemInstanceExtension.GetRequirementShare), where the weight sits
    /// from its pre-cached colliders (VrWeaponShape).
    /// </summary>
    public class VrWeaponWeightDomain
    {
        // Reused on every grab.
        private readonly List<Collider> _colliders = new();
        private readonly List<VrWeaponShape.Part> _parts = new();
        private readonly List<Vector3> _vertices = new();

        // Only strength and dexterity make a weapon heavy: mana (G2's mage staff) and anything else count as met.
        private static readonly Func<NpcAttribute, bool> _isStrengthOrDexterity =
            attribute => attribute == NpcAttribute.Strength || attribute == NpcAttribute.Dexterity;

        [Inject] private readonly ConfigService _configService;

        private ItemInstance _weapon;
        private NpcContainer _owner;
        private bool _is2HD;
        private Rigidbody _body;
        private VrInteractable _interactable;
        private int _handCount;
        private VrWeaponShape _shape;

        /// <summary>
        /// The first hand took the weapon. SetHands follows.
        /// </summary>
        public void Start(VobContainer weapon, NpcContainer owner, bool is2HD)
        {
            _weapon = weapon.GetItemInstance();
            _owner = owner;
            _is2HD = is2HD;
            _body = weapon.Go.GetComponentInChildren<Rigidbody>();
            _interactable = weapon.Go.GetComponentInChildren<VrInteractable>();
            _shape = GetShape();
        }

        private VrWeaponShape GetShape()
        {
            if (_interactable == null)
                return default;

            _colliders.Clear();
            _parts.Clear();
            _interactable.GetComponentsInChildren(false, _colliders);
            var toLocal = _interactable.transform.worldToLocalMatrix;
            foreach (var collider in _colliders)
            {
                // Only the physics body: triggers are no mass.
                if (collider.enabled && !collider.isTrigger)
                    AddPart(collider, toLocal * collider.transform.localToWorldMatrix);
            }

            var shape = VrWeaponShape.FromParts(_parts);
            if (!shape.IsValid)
                Logger.LogWarning($"[VrWeaponWeight] {_weapon.Name} has no collider - it is weightless.", LogCat.VR);
            return shape;
        }

        /// <summary>
        /// toLocal: the collider's space to the interactable's.
        /// </summary>
        private void AddPart(Collider collider, Matrix4x4 toLocal)
        {
            var scale = toLocal.lossyScale;
            switch (collider)
            {
                case BoxCollider box:
                    var size = Vector3.Scale(box.size, scale);
                    _parts.Add(new VrWeaponShape.Part(toLocal.MultiplyPoint3x4(box.center), size,
                        Mathf.Abs(size.x * size.y * size.z)));
                    break;
                case SphereCollider sphere:
                    var radius = sphere.radius * Mathf.Max(scale.x, scale.y, scale.z);
                    _parts.Add(new VrWeaponShape.Part(toLocal.MultiplyPoint3x4(sphere.center),
                        Vector3.one * (radius * 2f), 4f / 3f * Mathf.PI * radius * radius * radius));
                    break;
                case CapsuleCollider capsule:
                    var axis = capsule.direction;
                    var thickness = capsule.radius * Mathf.Max(scale[(axis + 1) % 3], scale[(axis + 2) % 3]);
                    var height = Mathf.Max(capsule.height * scale[axis], thickness * 2f);
                    var extent = Vector3.one * (thickness * 2f);
                    extent[axis] = height;
                    _parts.Add(new VrWeaponShape.Part(toLocal.MultiplyPoint3x4(capsule.center), extent,
                        Mathf.PI * thickness * thickness * (height - thickness * 2f) +
                        4f / 3f * Mathf.PI * thickness * thickness * thickness));
                    break;
                case MeshCollider { sharedMesh: not null } meshCollider:
                    AddMeshPart(meshCollider.sharedMesh, toLocal);
                    break;
            }
        }

        /// <summary>
        /// The pre-cached oriented boxes are 8 corner convex meshes (VobItemColliderBuilder): their edges are the
        /// box's size. Any other mesh counts as its bounds.
        /// </summary>
        private void AddMeshPart(Mesh mesh, Matrix4x4 toLocal)
        {
            Vector3 center;
            Vector3 size;
            if (mesh.isReadable && mesh.vertexCount == 8)
            {
                mesh.GetVertices(_vertices);
                var origin = toLocal.MultiplyPoint3x4(_vertices[0]);
                center = Vector3.zero;
                foreach (var vertex in _vertices)
                    center += toLocal.MultiplyPoint3x4(vertex) / 8f;
                size = new Vector3((toLocal.MultiplyPoint3x4(_vertices[1]) - origin).magnitude,
                    (toLocal.MultiplyPoint3x4(_vertices[2]) - origin).magnitude,
                    (toLocal.MultiplyPoint3x4(_vertices[4]) - origin).magnitude);
            }
            else
            {
                center = toLocal.MultiplyPoint3x4(mesh.bounds.center);
                size = Vector3.Scale(mesh.bounds.size, toLocal.lossyScale);
            }

            _parts.Add(new VrWeaponShape.Part(center, size, Mathf.Abs(size.x * size.y * size.z)));
        }

        public void Stop()
        {
            _weapon = null;
            _owner = null;
            _body = null;
            _interactable = null;
            _shape = default;
            _handCount = 0;
        }

        /// <summary>
        /// The hands holding the weapon changed. config's mass and damping are the body's for collisions: only a
        /// two-handed weapon in one hand pushes with more, in no hand (0) it gets the normal values back for the world's
        /// physics. What the weapon weighs in the hand is UpdateWeight.
        /// </summary>
        public void SetHands(int handCount, WeaponPhysicsConfig config)
        {
            _handCount = handCount;
            if (_body != null)
            {
                var isHeavy = _is2HD && handCount == 1;
                _body.mass = isHeavy ? config.Mass2HOneHanded : config.Mass1HAnyHand2HTwoHanded;
                _body.linearDamping = isHeavy
                    ? config.LinearDamping2HOneHanded
                    : config.LinearDamping1HAnyHand2HTwoHanded;
                _body.angularDamping = isHeavy
                    ? config.AngularDamping2HOneHanded
                    : config.AngularDamping1HAnyHand2HTwoHanded;
            }

            UpdateWeight();
        }

        /// <summary>
        /// The weapon's weight in the hand: when its hands, the hero's strength or dexterity or the option weaponWeight
        /// change.
        /// </summary>
        public void UpdateWeight()
        {
            if (_interactable == null)
                return;

            var isOn = _handCount > 0 && _owner != null && _shape.IsValid && _configService.IsGothicOptionOn(
                VRConstants.IniNames.WeaponWeight, VRConstants.WeaponWeightDefaultValue == 1);
            if (!isOn)
            {
                _interactable.Weight.Set(default);
                return;
            }

            var share = GetHoldShare(_weapon.GetRequirementShare(_owner, _isStrengthOrDexterity, out var attribute,
                out var required));
            var (hold, swing) = GetHandStrength(_handCount, share, _is2HD);
            Logger.LogEditor(
                $"[VrWeaponWeight] {_weapon.Name}: hold x{hold:0.00}, swing {swing:0} rad/s² by {_handCount} hand(s) " +
                (required > 0 ? $"({attribute} {_owner.Vob.GetAttribute((int)attribute)}, needs {required})" :
                    "(no strength/dexterity requirement)"), LogCat.VR);
            _interactable.Weight.Set(new VrItemWeight(_shape.CenterOfMass, _shape.Spread, hold, swing));
        }

        /// <summary>
        /// The hero's share of the weapon's strength/dexterity requirement (ItemInstanceExtension.GetRequirementShare,
        /// the rule of Core's damage cap) as the weapon feels it: at least VRConstants.Melee.MinStrengthShare.
        /// </summary>
        public static float GetHoldShare(float requirementShare)
        {
            return Mathf.Max(VRConstants.Melee.MinStrengthShare, requirementShare);
        }

        /// <summary>
        /// How strong the hero's hand(s) are for the weapon (VrItemWeight): holdTorque - his share of the requirement
        /// (GetHoldShare, 1 when met) of what holding it level takes, below 1 it sinks; swingAcceleration -
        /// VRConstants.Melee.RefSwingAcceleration * SwingMargin when met, faded out down to SwingBlendStartShare: a
        /// met weapon follows a fast swing whatever it is, just below the requirement it gets slow, then sinks. Both
        /// hands TwoHandsHoldFactor times that. A two-handed weapon is made for both hands: one hand has only a share
        /// of its strength for it. Without that it followed one wrist exactly and was handier than in both hands,
        /// which have to move together to turn it.
        /// </summary>
        public static (float HoldTorque, float SwingAcceleration) GetHandStrength(int handCount,
            float requirementShare, bool isTwoHanded)
        {
            var swingShare = Mathf.Clamp01((requirementShare - VRConstants.Melee.SwingBlendStartShare) /
                                           (1f - VRConstants.Melee.SwingBlendStartShare));
            var swing = VRConstants.Melee.RefSwingAcceleration * VRConstants.Melee.SwingMargin * swingShare;
            var hands = handCount > 1
                ? VRConstants.Melee.TwoHandsHoldFactor
                : isTwoHanded ? VRConstants.Melee.TwoHandedInOneHandShare : 1f;
            return (requirementShare * hands, swing * hands);
        }

        /// <summary>
        /// The blade stops where it hit (hit-stop: a full hit longer than a weak one), then follows the hand again.
        /// Immersion option hitStop.
        /// </summary>
        public void HoldStillAfterHit(bool isFullHit)
        {
            if (_interactable == null || !_configService.IsGothicOptionOn(VRConstants.IniNames.HitStop,
                    VRConstants.HitStopDefaultValue == 1))
                return;

            _interactable.Weight.HoldStill(
                isFullHit ? VRConstants.Melee.HitStopSeconds : VRConstants.Melee.WeakHitStopSeconds,
                VRConstants.Melee.HitStopBlendSeconds);
        }
    }
}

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
    /// its requirement against the hero's attribute (GetRequirementShare), where the weight sits from its mesh
    /// (VrWeaponShape).
    /// </summary>
    public class VrWeaponWeightDomain
    {
        // A mesh's shape never changes: integrated once per session, not on every grab (meshes of a left world are
        // dropped when the next one is added).
        private static readonly Dictionary<Mesh, VrWeaponShape> _shapesByMesh = new();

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
            var meshFilter = _interactable != null ? _interactable.GetComponentInChildren<MeshFilter>() : null;
            var mesh = meshFilter != null ? meshFilter.sharedMesh : null;
            if (mesh == null || !mesh.isReadable)
            {
                Logger.LogWarning($"[VrWeaponWeight] {_weapon.Name} has no readable mesh - it is weightless.", LogCat.VR);
                return default;
            }

            if (_shapesByMesh.TryGetValue(mesh, out var cached))
                return cached;

            var shape = VrWeaponShape.FromMesh(mesh,
                _interactable.transform.worldToLocalMatrix * meshFilter.transform.localToWorldMatrix);
            // Destroyed meshes of a previous world (Unity null).
            var destroyed = new List<Mesh>();
            foreach (var key in _shapesByMesh.Keys)
                if (key == null)
                    destroyed.Add(key);
            foreach (var key in destroyed)
                _shapesByMesh.Remove(key);
            _shapesByMesh[mesh] = shape;
            return shape;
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

            var strength = _owner.Vob.GetAttribute((int)NpcAttribute.Strength);
            var dexterity = _owner.Vob.GetAttribute((int)NpcAttribute.Dexterity);
            var share = GetRequirementShare(_weapon.GetRequirements(), strength, dexterity, out var attribute,
                out var required);
            var (hold, swing) = GetHandStrength(_handCount, share, _is2HD);
            Logger.LogEditor(
                $"[VrWeaponWeight] {_weapon.Name}: hold x{hold:0.00}, swing {swing:0} rad/s² by {_handCount} hand(s) " +
                (required > 0 ? $"({attribute} {_owner.Vob.GetAttribute((int)attribute)}, needs {required})" :
                    "(no strength/dexterity requirement)"), LogCat.VR);
            _interactable.Weight.Set(new VrItemWeight(_shape.CenterOfMass, _shape.Spread, hold, swing));
        }

        /// <summary>
        /// How much of the weapon's requirement the hero has (0..1): the lowest attribute / value over its Strength and
        /// Dexterity requirements (ItemInstanceExtension.GetRequirements, the same as
        /// MeleeDamageDomain.IsWeaponRequirementMet), at least VRConstants.Melee.MinStrengthShare. A weapon without one
        /// (mana for a mage staff, other attributes, nothing) counts as met: 1 - Core still caps its damage when
        /// another requirement isn't met. attribute and requiredValue: the requirement that decided, requiredValue 0 if
        /// none.
        /// </summary>
        public static float GetRequirementShare(IEnumerable<(NpcAttribute Attribute, int Value)> requirements,
            int strength, int dexterity, out NpcAttribute attribute, out int requiredValue)
        {
            attribute = NpcAttribute.Strength;
            requiredValue = 0;
            var share = 1f;
            foreach (var (requiredAttribute, value) in requirements)
            {
                if (requiredAttribute != NpcAttribute.Strength && requiredAttribute != NpcAttribute.Dexterity)
                    continue;

                var current = requiredAttribute == NpcAttribute.Strength ? strength : dexterity;
                var attributeShare = Mathf.Min(1f, Mathf.Max(0, current) / (float)value);
                if (requiredValue > 0 && attributeShare >= share)
                    continue;

                share = attributeShare;
                attribute = requiredAttribute;
                requiredValue = value;
            }
            return Mathf.Max(VRConstants.Melee.MinStrengthShare, share);
        }

        /// <summary>
        /// How strong the hero's hand(s) are for the weapon (VrItemWeight): holdTorque - his share of the requirement
        /// (GetRequirementShare, 1 when met) of what holding it level takes, below 1 it sinks; swingAcceleration -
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

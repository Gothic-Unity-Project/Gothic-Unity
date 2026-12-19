using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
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
    /// type and hands, its weight by its shape against the hero's strength (Immersion option weaponWeight) and the
    /// hit-stop.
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

            // Gothic calls axes wood too (their sound, MAT_WOOD) - but one with an edge has a steel head. Only a blunt
            // one is a club or a staff.
            var isWood = (VmGothicEnums.ItemMaterial)_weapon.Material == VmGothicEnums.ItemMaterial.Wood &&
                         (_weapon.DamageType & (1 << (int)DamageType.Edge)) == 0;
            var density = isWood ? VRConstants.Melee.WoodDensity : VRConstants.Melee.MetalDensity;
            var shape = VrWeaponShape.FromMesh(mesh,
                _interactable.transform.worldToLocalMatrix * meshFilter.transform.localToWorldMatrix, density);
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
        /// The weapon's weight in the hand: when its hands, the hero's strength or the option weaponWeight change.
        /// </summary>
        public void UpdateWeight()
        {
            if (_interactable == null)
                return;

            var isOn = _handCount > 0 && _owner != null && _shape.Mass > 0f && _configService.IsGothicOptionOn(
                VRConstants.IniNames.WeaponWeight, VRConstants.WeaponWeightDefaultValue == 1);
            if (!isOn)
            {
                _interactable.Weight.Set(default);
                return;
            }

            var strength = _owner.Vob.GetAttribute((int)NpcAttribute.Strength);
            var required = _weapon.GetRequirement(NpcAttribute.Strength);
            var torque = GetHandTorque(_handCount, strength, required, _is2HD);
            Logger.LogEditor(
                $"[VrWeaponWeight] {_weapon.Name}: {_shape.Mass:0.0} kg, held with {torque:0} Nm by {_handCount} " +
                $"hand(s) (strength {strength}, needs {required})", LogCat.VR);
            _interactable.Weight.Set(new VrItemWeight(_shape.Mass, _shape.CenterOfMass, _shape.Spread, torque));
        }

        /// <summary>
        /// How hard the hero can turn the weapon (Nm, VRConstants.Melee). A two-handed one is made for both hands: one
        /// hand has only a share of its strength for it. Without that it followed one wrist exactly and was handier than
        /// in both hands, which have to move together to turn it.
        /// </summary>
        public static float GetHandTorque(int handCount, int strength, int requiredStrength, bool isTwoHanded)
        {
            var torque = VRConstants.Melee.HandTorque +
                         VRConstants.Melee.HandTorquePerStrength * Mathf.Max(0, strength);
            if (requiredStrength > strength)
                torque *= Mathf.Max(VRConstants.Melee.MinStrengthShare, (float)strength / requiredStrength);
            if (handCount > 1)
                return torque * VRConstants.Melee.TwoHandsTorqueFactor;
            return isTwoHanded ? torque * VRConstants.Melee.TwoHandedInOneHandShare : torque;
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

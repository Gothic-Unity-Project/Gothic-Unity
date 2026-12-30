using Gothic.Core;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Npc;
using Gothic.VR.Domain.Player;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Vob.VobItem
{
    /// <summary>
    /// Throwable spells (Immersion option "throwableSpells"): the hand's swing gives direction, speed, gravity and
    /// homing, the spell flies as a Projectile with the effect from the hand and its collision effects (VRSpellFx).
    /// Worker of VRRuneCaster (new VRSpellThrow(...).Inject()) - the caster charges, this class throws.
    /// </summary>
    public class VRSpellThrow
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly MeshService _meshService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly StationaryLightsService _stationaryLightsService;

        private readonly ParticleEffectEmitKeyInstance _castKey;
        private readonly string _mfxName;
        private readonly int _spellId;
        private readonly VRSpellFx _fx;
        // The hand TrackHand measured last.
        private VrHandSide _handSide = VrHandSide.Right;
        private readonly VrThrowSwingDomain _swing = new(VRConstants.Magic.HandVelocityWindow);
        // Cached on first use: the rig's head (throw direction without a swing).
        private Transform _head;

        // What the swing of the last throw gives the projectile.
        private float _speedFactor = 1f;
        private float _gravityScale;
        private bool _isHoming = true;
        private float _range = -1f;

        /// <summary>
        /// How far the spell flies (m): its emTrjTargetRange, at least DefaultThrowRange. Fixed per rune - the lock-on
        /// (VrSpellLockDomain) reaches as far, so a locked spell always arrives. Read after Inject().
        /// </summary>
        public float Range
        {
            get
            {
                if (_range < 0f)
                    _range = GetThrowRange(_mfxName);
                return _range;
            }
        }

        /// <summary>
        /// castKey: GetCastKey's result for the spell (not null).
        /// </summary>
        public VRSpellThrow(ParticleEffectEmitKeyInstance castKey, string mfxName, int spellId, VRSpellFx fx)
        {
            _castKey = castKey;
            _mfxName = mfxName;
            _spellId = spellId;
            _fx = fx;
        }

        /// <summary>
        /// Projectile spells are thrown: the VISUALFX CAST key flies to a target (emtrjmode_s TARGET) with a speed and
        /// collision - Firebolt, Fireball, Thunderbolt, Icecube, ... (G2/mod spells automatically). Null = cast as
        /// before.
        /// </summary>
        public static ParticleEffectEmitKeyInstance GetCastKey(VmCacheService vmCacheService, string mfxName)
        {
            if (mfxName == null)
                return null;

            var castKey = vmCacheService.TryGetVfxEmitKey($"spellFX_{mfxName}_KEY_CAST");
            var isThrowable = castKey != null &&
                              castKey.EmTrjModeS.Contains("TARGET", System.StringComparison.OrdinalIgnoreCase) &&
                              castKey.EmTrjEaseVel > 0f && castKey.EmCheckCollision != 0;

            Logger.Log($"[VRRuneCaster] spellFX_{mfxName}: throwable={isThrowable} " +
                       $"(trj={castKey?.EmTrjModeS ?? "-"}, vel={castKey?.EmTrjEaseVel ?? 0}, " +
                       $"coll={castKey?.EmCheckCollision ?? 0}, vis={castKey?.VisNameS ?? "-"})", LogCat.VR);
            return isThrowable ? castKey : null;
        }

        /// <summary>
        /// Every frame: the swing of the tracked controller. The shown hand is the physical one - held back by something
        /// it stood still and the spell fell at the hero's feet, however he swung.
        /// </summary>
        public void TrackHand(VrHandSide handSide)
        {
            var controller = GetController(handSide);
            if (controller == null)
                return;

            if (handSide != _handSide)
                _swing.Clear();
            _handSide = handSide;
            _swing.Add(Time.time, _vrPlayerService.Rig.TrackingSpace.InverseTransformPoint(controller.position),
                _vrInput.IsControllerTracked(handSide));
        }

        private Transform GetController(VrHandSide handSide)
        {
            var rig = _vrPlayerService.Rig;
            if (rig == null || rig.TrackingSpace == null)
                return null;
            return handSide == VrHandSide.Left ? rig.LeftHand : rig.RightHand;
        }

        /// <summary>
        /// Released the trigger: the direction of the throw. Thrown like a ball out of the hand - the swing gives
        /// direction, speed and how straight it flies. A full swing flies straight like in Gothic, half a swing arcs,
        /// no swing drops it from the hand. Only a real throw homes on NPCs and hit targets (and then ignores the
        /// gravity). Before it flew where the camera looked, slowly but straight, even without moving the hand.
        /// The simulator can't swing: where you look, at full speed. The same when the headset lost the controller: the
        /// hand stands still then, the spell fell down like a firework.
        /// lockedTarget (VrSpellLockDomain): the spell starts toward it, doesn't fall and homes in; the swing only sets
        /// the speed, at least MinLockedSwingFactor so a gentle release still arrives.
        /// </summary>
        public Vector3 Aim(GameObject handGo, bool isWasd, NpcContainer lockedTarget)
        {
            Vector3 direction;
            var hasSwing = TryGetHandVelocity(out var handVelocity) && !isWasd;
            if (!hasSwing && !isWasd)
                Logger.Log("[VRSpellThrow] The headset lost the throwing controller - full throw where the hero looks" +
                           GetHandState(handGo), LogCat.VR);
            if (lockedTarget?.Go != null)
            {
                var swingFactor = hasSwing ? GetSwingFactor(handVelocity) : 1f;
                direction = (lockedTarget.GetAimPoint() - handGo.transform.position).normalized;
                _speedFactor = Mathf.Max(swingFactor, VRConstants.Magic.MinLockedSwingFactor);
                _gravityScale = 0f;
                _isHoming = true;
                Logger.Log($"[VRSpellThrow] Locked throw at {lockedTarget.Instance.GetName(NpcNameSlot.Slot0)}: " +
                           $"swing {swingFactor:F2}, speed factor {_speedFactor:F2}", LogCat.VR);
            }
            else if (hasSwing)
            {
                var swingFactor = GetSwingFactor(handVelocity);
                direction = handVelocity.magnitude >= VRConstants.Magic.MinThrowDirectionSpeed
                    ? handVelocity.normalized
                    : Vector3.down;
                _speedFactor = swingFactor;
                _gravityScale = Mathf.Clamp01(1f - swingFactor);
                _isHoming = swingFactor >= VRConstants.Magic.MinHomingSwingFactor;
                Logger.Log($"[VRSpellThrow] Throw: hand {handVelocity.magnitude:F1} m/s, swing {swingFactor:F2}, " +
                           $"gravity {_gravityScale:F2}, homing {_isHoming}{GetHandState(handGo)}", LogCat.VR);
            }
            else
            {
                if (_head == null)
                    _head = _vrPlayerService.Rig?.Head;
                direction = _head != null ? _head.forward : handGo.transform.forward;
                _speedFactor = 1f;
                _gravityScale = 0f;
                _isHoming = true;
            }
            return direction.sqrMagnitude < 0.01f ? handGo.transform.forward : direction;
        }

        /// <summary>
        /// The spell flies from origin: level - its damage level, investLevel - its collision effect's level, damage -
        /// the hit's damage, lockedTarget - the lock-on's target (VrSpellLockDomain) it homes on, null = the swing
        /// decides. The effect in the hand (VRSpellFx) flies with it.
        /// </summary>
        public void Throw(Vector3 origin, Vector3 direction, int level, int investLevel, int damage,
            NpcContainer lockedTarget)
        {
            var hero = _npcService.GetHeroContainer();
            var mfxName = _mfxName;
            var speed = _castKey.EmTrjEaseVel / 100f * _speedFactor * VRConstants.Magic.SpellThrowSpeedMultiplier;
            var range = Range;

            var projectileGo = new GameObject($"SpellProjectile ({mfxName})");
            projectileGo.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(direction));

            // The charge the player saw in the hand is what flies (with its invest level size).
            var pfx = _fx.TakeHandVfx();
            if (pfx != null)
            {
                pfx.transform.SetParent(projectileGo.transform, false);
                pfx.transform.localPosition = Vector3.zero;
            }
            else
            {
                var castPfxName = string.IsNullOrEmpty(_castKey.VisNameS) ? $"MFX_{mfxName}_INIT" : _castKey.VisNameS;
                pfx = _meshService.CreateVobPfx(castPfxName, parent: projectileGo);
            }
            if (pfx != null)
            {
                foreach (var particles in projectileGo.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = particles.main;
                    main.loop = true;
                    particles.Play();
                }
            }

            var light = projectileGo.AddComponent<Light>();
            light.type = LightType.Point;
            var lamp = LampLight.Create(origin, 3f, GetSpellLightColor(mfxName), 2f);
            lamp.ApplyTo(light);
            // A flying fireball lights the walls it passes and throws shadows (Shadows option) - gone with the
            // projectile (the service drops destroyed lights).
            _stationaryLightsService.AddDynamicShadowLight(light, lamp);

            var homingTarget = lockedTarget?.Go != null
                ? lockedTarget
                : _isHoming ? FindHomingTarget(hero, origin, direction, range) : null;
            // Injected like ProjectileFactory's: Projectile asks NpcService for the hero (GetHeroTarget) every frame.
            var projectile = projectileGo.AddComponent<Projectile>().Inject();
            projectile.Owner = hero;
            projectile.Velocity = direction * Mathf.Max(speed, VRConstants.Magic.DroppedSpellSpeed);
            projectile.UseGravity = _gravityScale > 0f;
            projectile.GravityScale = _gravityScale;
            projectile.AllowAutoAim = _isHoming;
            projectile.Radius = 0.15f;
            projectile.MaxDistance = range;
            projectile.HomingTarget = homingTarget;
            projectile.HomingDegreesPerSecond = VRConstants.Magic.HomingDegreesPerSecond;

            // The rune can be gone before the spell lands - the lambdas keep this worker and its VRSpellFx.
            var fx = _fx;
            var baseFx = _vmCacheService.TryGetVfxData($"spellFX_{mfxName}");
            var spellId = _spellId;

            projectile.OnNpcHit = (npc, position, normal) =>
            {
                Logger.Log($"[VRSpellThrow] {mfxName} hit {npc.Instance.GetName(NpcNameSlot.Slot0)} " +
                           $"(level {level}, dmg {damage})", LogCat.VR);
                // FightService reads the spell from the caster's ActiveSpell (fire, AOE, damage type): it was the
                // Light spell (0) once the rune was let go before the fireball landed - no fire.
                var activeSpell = hero.ActiveSpell;
                hero.ActiveSpell = spellId;
                GlobalEventDispatcher.SpellHit.Invoke(hero, npc, position, damage);
                hero.ActiveSpell = activeSpell;
                fx.SpawnCollideFx(baseFx?.EmFxCollDynS, investLevel, position, normal);
                Object.Destroy(projectileGo);
            };
            projectile.OnWorldHit = (position, normal) =>
            {
                fx.SpawnCollideFx(baseFx?.EmFxCollStatS, investLevel, position, normal);
                // A fire storm on the ground: its burning area still damages the NPCs around (FightService).
                if (mfxName != null && SpellConst.SpreadEffectNames.Contains(mfxName))
                {
                    var activeSpell = hero.ActiveSpell;
                    hero.ActiveSpell = spellId;
                    GlobalEventDispatcher.SpellSpreadHit.Invoke(hero, position, damage);
                    hero.ActiveSpell = activeSpell;
                }
                Object.Destroy(projectileGo);
            };
            projectile.OnExpired = () => Object.Destroy(projectileGo);

            Logger.Log($"[VRSpellThrow] Threw {mfxName} damage level {level} invest level {investLevel} " +
                       $"at {speed:F1} m/s, " +
                       $"homing={homingTarget?.Instance?.GetName(NpcNameSlot.Slot0) ?? "none"}", LogCat.VR);
        }

        /// <summary>
        /// World velocity of the throwing controller without the hero's own movement. false: the headset lost it.
        /// </summary>
        private bool TryGetHandVelocity(out Vector3 velocity)
        {
            if (!_swing.TryGetVelocity(out velocity))
                return false;

            var trackingSpace = _vrPlayerService.Rig?.TrackingSpace;
            if (trackingSpace != null)
                velocity = trackingSpace.rotation * velocity;
            return true;
        }

        private static float GetSwingFactor(Vector3 handVelocity)
        {
            return Mathf.Clamp(handVelocity.magnitude / VRConstants.Magic.SpellThrowFullSwingSpeed, 0f,
                VRConstants.Magic.MaxSwingFactor);
        }

        /// <summary>
        /// For the log: is the shown hand held back somewhere away from the controller?
        /// </summary>
        private string GetHandState(GameObject handGo)
        {
            var controller = GetController(_handSide);
            return controller == null
                ? ""
                : $", shown hand {Vector3.Distance(handGo.transform.position, controller.position):F2} m off the controller";
        }

        /// <summary>
        /// Gothic's TARGET trajectory homes on the focus NPC. VR: the living NPC closest to the throw direction
        /// within a small cone - helps without taking the aiming away.
        /// </summary>
        private NpcContainer FindHomingTarget(NpcContainer hero, Vector3 origin, Vector3 direction, float range)
        {
            NpcContainer best = null;
            var bestAngle = VRConstants.Magic.HomingConeDegrees;
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (npc == hero || npc?.Go == null || !npc.Go.activeInHierarchy)
                    continue;
                // Dead or knocked out - a magically frozen NPC is still a target.
                if (npc.IsDown())
                    continue;

                var toNpc = npc.GetAimPoint() - origin;
                if (toNpc.magnitude > range)
                    continue;

                var angle = Vector3.Angle(direction, toNpc);
                if (angle >= bestAngle)
                    continue;

                bestAngle = angle;
                best = npc;
            }
            return best;
        }

        private float GetThrowRange(string mfxName)
        {
            var targetRange = _vmCacheService.TryGetVfxData($"spellFX_{mfxName}")?.EmTrjTargetRange ?? 0f;
            // emTrjTargetRange is in meters in VISUALFX (Fireball: 20).
            return targetRange > 0f
                ? Mathf.Max(targetRange, VRConstants.Magic.DefaultThrowRange)
                : VRConstants.Magic.DefaultThrowRange;
        }

        private static Color GetSpellLightColor(string mfxName)
        {
            if (mfxName == null)
                return new Color(1f, 0.6f, 0.3f);
            if (mfxName.Contains("Ice", System.StringComparison.OrdinalIgnoreCase))
                return new Color(0.6f, 0.8f, 1f);
            if (mfxName.Contains("Thunder", System.StringComparison.OrdinalIgnoreCase) ||
                mfxName.Contains("Zap", System.StringComparison.OrdinalIgnoreCase) ||
                mfxName.Contains("Lightning", System.StringComparison.OrdinalIgnoreCase))
                return new Color(0.7f, 0.7f, 1f);
            if (mfxName.Contains("Death", System.StringComparison.OrdinalIgnoreCase))
                return new Color(0.5f, 1f, 0.5f);
            return new Color(1f, 0.6f, 0.3f);
        }
    }
}

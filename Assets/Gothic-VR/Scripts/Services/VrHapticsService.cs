using System;
using System.Collections;
using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Npc;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services
{
    /// <summary>
    /// Decides which game event vibrates which hand with which preset. The vibration itself is done by IVrHaptics.
    /// Lives in the VR scene scope: Reflex disposes it with the scene, which removes the listeners from the static
    /// events. Otherwise a reloaded VR scene would vibrate twice.
    /// </summary>
    public class VrHapticsService : IDisposable
    {
        // Contact haptics: impact speed (m/s) for the weakest and the strongest pulse.
        private const float _contactMinSpeed = 0.3f;
        private const float _contactMaxSpeed = 3f;
        private const float _contactMinAmplitude = 0.15f;

        // Body slots: a hand doesn't tick again this soon, e.g. at the item it just put in.
        private const float _bodySlotMinInterval = 0.4f;

        // Ledge climbing: the tick when a hand comes within touch range of a lip.
        private const float _ledgeTouchAmplitude = 0.3f;

        private readonly float[] _lastBodySlotTimes = { float.NegativeInfinity, float.NegativeInfinity };

        // Earthquake (FX_EarthQuake): one Warning pulse (0.25 s) on both hands after the other while it lasts.
        private const float _earthquakePulseSeconds = 0.25f;
        private float _earthquakeUntil;
        private Coroutine _earthquakeRumble;

        [Inject] private readonly IVrHaptics _vrHaptics;
        [Inject] private readonly VRWeaponService _vrWeaponService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        public VrHapticsService()
        {
            // Fight
            GlobalEventDispatcher.HeroWeaponAttackStarted.AddListener(OnHeroWeaponAttackStarted);
            GlobalEventDispatcher.HeroBlockStarted.AddListener(OnHeroBlockStarted);
            GlobalEventDispatcher.HeroBlockedHit.AddListener(OnHeroBlockedHit);
            GlobalEventDispatcher.FistSwung.AddListener(OnFistSwung);
            GlobalEventDispatcher.FistPunchLanded.AddListener(OnFistPunchLanded);
            GlobalEventDispatcher.StabStuck.AddListener(OnStabStuck);
            GlobalEventDispatcher.StabHeld.AddListener(OnStabHeld);
            GlobalEventDispatcher.StabFinished.AddListener(OnStabFinished);

            // Magic lock-on
            GlobalEventDispatcher.HeroSpellTargetLocked.AddListener(OnHeroSpellTargetLocked);
            GlobalEventDispatcher.HeroSpellTargetLockLost.AddListener(OnHeroSpellTargetLockLost);

            // Lock picking
            GlobalEventDispatcher.LockPickComboWrong.AddListener(OnLockPickComboWrong);
            GlobalEventDispatcher.LockPickComboBroken.AddListener(OnLockPickComboBroken);
            GlobalEventDispatcher.LockPickComboCorrect.AddListener(OnLockPickComboSucceeded);
            GlobalEventDispatcher.LockPickComboFinished.AddListener(OnLockPickComboSucceeded);

            // Physical hands
            GlobalEventDispatcher.PhysicalHandContact.AddListener(OnPhysicalHandContact);

            // Body slots
            GlobalEventDispatcher.BodySlotReached.AddListener(OnBodySlotReached);

            // Ledge climbing
            GlobalEventDispatcher.LedgeTouched.AddListener(OnLedgeTouched);
            GlobalEventDispatcher.LedgeClimbRefused.AddListener(OnLedgeClimbRefused);

            // Gothic's camera shake
            GlobalEventDispatcher.VisualFxEarthquake.AddListener(OnVisualFxEarthquake);

            GlobalEventDispatcher.HeroLanded.AddListener(OnHeroLanded);
            GlobalEventDispatcher.MeleeHitLanded.AddListener(OnMeleeHitLanded);
            GlobalEventDispatcher.MeleeHitSpared.AddListener(OnMeleeHitSpared);
            GlobalEventDispatcher.HeroGrabbedUnusableWeapon.AddListener(OnHeroGrabbedUnusableWeapon);
        }

        public void Dispose()
        {
            GlobalEventDispatcher.HeroWeaponAttackStarted.RemoveListener(OnHeroWeaponAttackStarted);
            GlobalEventDispatcher.HeroBlockStarted.RemoveListener(OnHeroBlockStarted);
            GlobalEventDispatcher.HeroBlockedHit.RemoveListener(OnHeroBlockedHit);
            GlobalEventDispatcher.FistSwung.RemoveListener(OnFistSwung);
            GlobalEventDispatcher.FistPunchLanded.RemoveListener(OnFistPunchLanded);
            GlobalEventDispatcher.StabStuck.RemoveListener(OnStabStuck);
            GlobalEventDispatcher.StabHeld.RemoveListener(OnStabHeld);
            GlobalEventDispatcher.StabFinished.RemoveListener(OnStabFinished);

            GlobalEventDispatcher.HeroSpellTargetLocked.RemoveListener(OnHeroSpellTargetLocked);
            GlobalEventDispatcher.HeroSpellTargetLockLost.RemoveListener(OnHeroSpellTargetLockLost);

            GlobalEventDispatcher.LockPickComboWrong.RemoveListener(OnLockPickComboWrong);
            GlobalEventDispatcher.LockPickComboBroken.RemoveListener(OnLockPickComboBroken);
            GlobalEventDispatcher.LockPickComboCorrect.RemoveListener(OnLockPickComboSucceeded);
            GlobalEventDispatcher.LockPickComboFinished.RemoveListener(OnLockPickComboSucceeded);

            GlobalEventDispatcher.PhysicalHandContact.RemoveListener(OnPhysicalHandContact);

            GlobalEventDispatcher.BodySlotReached.RemoveListener(OnBodySlotReached);

            GlobalEventDispatcher.LedgeTouched.RemoveListener(OnLedgeTouched);
            GlobalEventDispatcher.LedgeClimbRefused.RemoveListener(OnLedgeClimbRefused);

            GlobalEventDispatcher.VisualFxEarthquake.RemoveListener(OnVisualFxEarthquake);
            GlobalEventDispatcher.HeroLanded.RemoveListener(OnHeroLanded);
            GlobalEventDispatcher.MeleeHitLanded.RemoveListener(OnMeleeHitLanded);
            GlobalEventDispatcher.MeleeHitSpared.RemoveListener(OnMeleeHitSpared);
            GlobalEventDispatcher.HeroGrabbedUnusableWeapon.RemoveListener(OnHeroGrabbedUnusableWeapon);
            if (_earthquakeRumble != null)
                _unityMonoService.StopCoroutine(_earthquakeRumble);
        }

        // The swing is an attack now: a soft tick, so a hit (OnMeleeHitLanded) feels apart from a miss.
        private void OnHeroWeaponAttackStarted(NpcContainer attacker, VobContainer weapon) =>
            WeaponVibration(_vrWeaponService.GetHandSideOfWeapon(weapon), VrHapticPreset.Swing);

        /// <summary>
        /// The hero's weapon hit landed: strong for a full hit, weaker for Gothic's weak one (G2's near miss, a weapon
        /// without its requirements). In the hand holding the weapon that hit - fists pulse through FistPunchLanded,
        /// NPCs' hits not at all.
        /// </summary>
        private void OnMeleeHitLanded(NpcContainer attacker, NpcContainer target, MeleeHit hit)
        {
            var preset = hit.IsFullHit ? VrHapticPreset.Hit : VrHapticPreset.GlancingHit;
            WeaponVibration(_vrWeaponService.GetHandSideOfWeapon(hit.Strike.HeldWeapon), preset);
        }

        /// <summary>
        /// The hero's weapon only bumped a friend in a fight: a light tick in its hand (fists: FistPunchLanded).
        /// </summary>
        private void OnMeleeHitSpared(NpcContainer attacker, NpcContainer target, MeleeHit hit)
        {
            WeaponVibration(_vrWeaponService.GetHandSideOfWeapon(hit.Strike.HeldWeapon), VrHapticPreset.Contact,
                VRConstants.Melee.SparedHitAmplitude);
        }

        private void OnHeroGrabbedUnusableWeapon(int handSide) => Vibrate((VrHandSide)handSide, VrHapticPreset.Error);

        // Blocking holds the weapon with both hands
        private void OnHeroBlockStarted() => BothHandsVibration(VrHapticPreset.Info);

        private void OnHeroBlockedHit(NpcContainer attacker) => BothHandsVibration(VrHapticPreset.Warning);

        private void OnFistSwung(int handSide) => Vibrate((VrHandSide)handSide, VrHapticPreset.Swing);

        private void OnFistPunchLanded(int handSide, bool isSpared)
        {
            if (isSpared)
                Vibrate((VrHandSide)handSide, VrHapticPreset.Contact, VRConstants.Melee.SparedHitAmplitude);
            else
                Vibrate((VrHandSide)handSide, VrHapticPreset.Hit);
        }

        private void OnStabStuck(int handSide) => Vibrate((VrHandSide)handSide, VrHapticPreset.Info);

        private void OnStabHeld(int handSide) => Vibrate((VrHandSide)handSide, VrHapticPreset.Info);

        private void OnStabFinished(int handSide) => Vibrate((VrHandSide)handSide, VrHapticPreset.Success);

        private void OnHeroSpellTargetLocked(int handSide) => Vibrate((VrHandSide)handSide, VrHapticPreset.Info);

        private void OnHeroSpellTargetLockLost(int handSide) => Vibrate((VrHandSide)handSide, VrHapticPreset.Warning);

        private void OnLockPickComboWrong(VobContainer lockPick, VobContainer target, int handSide) =>
            Vibrate((VrHandSide)handSide, VrHapticPreset.Warning);

        private void OnLockPickComboBroken(VobContainer lockPick, VobContainer target, int handSide) =>
            Vibrate((VrHandSide)handSide, VrHapticPreset.Error);

        private void OnLockPickComboSucceeded(VobContainer lockPick, VobContainer target, int handSide) =>
            Vibrate((VrHandSide)handSide, VrHapticPreset.Success);

        private void OnPhysicalHandContact(int handSide, float speed) => ContactVibration((VrHandSide)handSide, speed);

        private void OnBodySlotReached(int handSide) => BodySlotVibration((VrHandSide)handSide);

        private void OnLedgeTouched(int handSide) =>
            Vibrate((VrHandSide)handSide, VrHapticPreset.Contact, _ledgeTouchAmplitude);

        private void OnLedgeClimbRefused(int handSide) => Vibrate((VrHandSide)handSide, VrHapticPreset.Error);

        /// <summary>
        /// A lying landing (a fall flat, deeper than 2 m): a short strong pulse in both hands. Standing landings stay
        /// quiet.
        /// </summary>
        private void OnHeroLanded(HeroLanding landing)
        {
            if (landing.IsLying)
                BothHandsVibration(VrHapticPreset.Hit);
        }

        /// <summary>
        /// A hand reached a body slot it can use: the slots are behind the back or out of sight.
        /// </summary>
        private void BodySlotVibration(VrHandSide handSide)
        {
            var index = (int)handSide;
            if (Time.time - _lastBodySlotTimes[index] < _bodySlotMinInterval)
                return;

            _lastBodySlotTimes[index] = Time.time;
            Vibrate(handSide, VrHapticPreset.Touch);
        }

        /// <summary>
        /// A hand or its held item hit something: the faster, the stronger.
        /// </summary>
        private void ContactVibration(VrHandSide handSide, float speed)
        {
            var amplitude = Mathf.Lerp(_contactMinAmplitude, 1f,
                Mathf.InverseLerp(_contactMinSpeed, _contactMaxSpeed, speed));
            Logger.LogEditor($"[VrHapticsService] Contact {handSide}: {speed:0.00} m/s -> amplitude {amplitude:0.00}",
                LogCat.VR);
            Vibrate(handSide, VrHapticPreset.Contact, amplitude);
        }

        /// <summary>
        /// The hand(s) holding the weapon - None (an NPC's weapon, a fist) vibrates nothing.
        /// </summary>
        private void WeaponVibration(GlobalEventDispatcher.HandSide handSide, VrHapticPreset preset,
            float amplitudeScale = 1f)
        {
            if (handSide == GlobalEventDispatcher.HandSide.Both)
            {
                Vibrate(VrHandSide.Left, preset, amplitudeScale);
                Vibrate(VrHandSide.Right, preset, amplitudeScale);
            }
            else if (handSide.TryToVrHandSide(out var vrHandSide))
            {
                Vibrate(vrHandSide, preset, amplitudeScale);
            }
        }

        private void BothHandsVibration(VrHapticPreset preset)
        {
            Vibrate(VrHandSide.Left, preset);
            Vibrate(VrHandSide.Right, preset);
        }

        /// <summary>
        /// Gothic shakes the camera for FX_EarthQuake (summoning, fire rain) - in VR that's sickening, so both
        /// controllers rumble while the hero is within its radius.
        /// </summary>
        private void OnVisualFxEarthquake(Vector3 position, float radius, float seconds)
        {
            var head = Camera.main;
            if (head == null || Vector3.Distance(head.transform.position, position) > radius)
                return;

            _earthquakeUntil = Mathf.Max(_earthquakeUntil, Time.time + seconds);
            _earthquakeRumble ??= _unityMonoService.StartCoroutine(RumbleEarthquake());
            Logger.Log($"[Haptics] Earthquake rumble {seconds:F1} s", LogCat.VR);
        }

        private IEnumerator RumbleEarthquake()
        {
            var pulse = new WaitForSeconds(_earthquakePulseSeconds);
            while (Time.time < _earthquakeUntil)
            {
                BothHandsVibration(VrHapticPreset.Warning);
                yield return pulse;
            }
            _earthquakeRumble = null;
        }

        public void Vibrate(VrHandSide handSide, VrHapticPreset preset)
        {
            _vrHaptics.Vibrate(handSide, preset);
        }

        public void Vibrate(VrHandSide handSide, VrHapticPreset preset, float amplitudeScale)
        {
            _vrHaptics.Vibrate(handSide, preset, amplitudeScale);
        }
    }
}

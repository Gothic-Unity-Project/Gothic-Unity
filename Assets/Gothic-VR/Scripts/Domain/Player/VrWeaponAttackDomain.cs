using System.Collections.Generic;
using System.Linq;
using Gothic.Core;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Audio;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Npc;
using Gothic.VR.Models.Vob;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using EventType = ZenKit.EventType;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Domain.Player
{
    public class VrWeaponAttackDomain
    {
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly IVrSfxPlayer _vrSfxPlayer;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly FightService _fightService;

        private const int _twoHandedFlags = (int)VmGothicEnums.ItemFlags.Item2HdAxe | (int)VmGothicEnums.ItemFlags.Item2HdSwd;

        private SfxModel _swingSwordSound;

        public VobContainer WeaponVobContainer { get; private set; }

        /// <summary>
        /// The held weapon's movement (hand and tip speeds, blade axis). Read by the stab finish.
        /// </summary>
        public VrSwingSampler Swing => _swing;
        private Rigidbody _weaponRigidbody;

        /// <summary>
        /// The held weapon's weight in the hand and its hit-stop.
        /// </summary>
        public VrWeaponWeightDomain Weight { get; } = new VrWeaponWeightDomain().Inject();

        private bool _handlesLeftHand;
        private bool _handlesRightHand;
        private GlobalEventDispatcher.HandSide _handValue
        {
            get
            {
                if (_handlesLeftHand && _handlesRightHand)
                    return GlobalEventDispatcher.HandSide.Both;
                else if (_handlesLeftHand)
                    return GlobalEventDispatcher.HandSide.Left;
                else
                    return GlobalEventDispatcher.HandSide.Right;
            }
        }

        // The swing, measured in the rig's tracking space.
        private readonly VrSwingSampler _swing = new();

        // The hero holding the weapon.
        private NpcContainer _owner;

        // The attack of the last swing: it hits each NPC once until the weapon recovered.
        private bool _isAttacking;
        private bool _isWeakAttack;
        private float _attackElapsed;
        private float _recoverySeconds;
        private readonly HashSet<NpcContainer> _hitTargets = new();
        // Hits to dispatch (VRWeaponService.DispatchHits), in the order they happened.
        private readonly List<(NpcContainer Target, Vector3 Position)> _pendingHits = new();
        // Spared NPCs (a friend in a fight) the attack touched: they wait SparedContactHoldSeconds - an enemy hit by
        // the same attack drops them ("enemies first").
        private readonly List<(NpcContainer Target, Vector3 Position, float Time)> _heldSparedHits = new();
        // The attack hit an enemy: later spared contacts of it are dropped at once.
        private bool _hasHitEnemy;
        // NPCs the blade touched outside an attack: a swing is recognized near its end (ContactBeforeSwingSeconds).
        private readonly List<(NpcContainer Target, Vector3 Position, float Time)> _recentContacts = new();
        // Seconds the sampler hasn't seen a swing: a new swing needs a short pause (SwingReArmSeconds), so a swing
        // flickering in and out of the thresholds stays one attack.
        private float _notSwingingSeconds = float.MaxValue;

        /// <summary>
        /// TRUE, when:
        ///   1. No weapon used by this handler so far
        ///   2. Same weapon is grabbed by another hand
        /// FALSE, when:
        ///   1. Already handling one weapon, but another one is provided.
        /// </summary>
        public bool TryHandle(VobContainer vobContainer, WeaponPhysicsConfig weaponConfig, VrHandSide handSide, NpcContainer playerNpcContainer)
        {
            if (!CanHandle(vobContainer))
                return false;

            // First time grabbing this weapon.
            if (WeaponVobContainer == null)
            {
                WeaponVobContainer = vobContainer;
                _owner = playerNpcContainer;

                // The swing sound is the one of Gothic's side attack. Mods (or a broken Humans.mds parse) can lack the
                // animation: the weapon still attacks, silently.
                var attackAnimation = GetAttackAnimation();
                if (attackAnimation == null)
                {
                    Logger.LogError("Humans.mds attack animation not found. Weapon swings will be silent.", LogCat.VR);
                    _swingSwordSound = null;
                }
                else
                {
                    CalculateAttackSound(attackAnimation);
                }

                _weaponRigidbody = vobContainer.Go.GetComponentInChildren<Rigidbody>();
                Weight.Start(vobContainer, _owner, Is2HD());
                StartSwingSampling(handSide, GetSwingThresholds(weaponConfig));
            }

            if (handSide == VrHandSide.Left)
                _handlesLeftHand = true;
            else if (handSide == VrHandSide.Right)
                _handlesRightHand = true;

            _swing.SetHolding(_handlesLeftHand, _handlesRightHand);
            Weight.SetHands(GetHandCount(), weaponConfig);

            return true;
        }

        private VrSwingThresholds GetSwingThresholds(WeaponPhysicsConfig weaponConfig)
        {
            var is2HD = Is2HD();
            return new VrSwingThresholds
            {
                HandleSpeed = is2HD ? weaponConfig.HandleSpeed2H : weaponConfig.HandleSpeed1H,
                TipSpeed = is2HD ? weaponConfig.TipSpeed2H : weaponConfig.TipSpeed1H,
                ThrustSpeed = weaponConfig.ThrustSpeed,
                MinTimeOver = weaponConfig.MinTimeOver,
                MinTipPath = weaponConfig.MinTipPath,
                PathWindow = weaponConfig.PathWindow
            };
        }

        private void StartSwingSampling(VrHandSide handSide, VrSwingThresholds thresholds)
        {
            var rig = _vrPlayerService.Rig;
            if (rig == null || _weaponRigidbody == null)
            {
                Logger.LogWarning("[VrSwing] No VR rig or weapon body - this weapon can't swing.", LogCat.VR);
                _swing.Stop();
                return;
            }

            _swing.Start(rig, _vrInput, _weaponRigidbody.transform, handSide, thresholds);
        }

        private bool CanHandle(VobContainer newWeapon)
        {
            // No weapon handled so far. Free for the first one.
            if (WeaponVobContainer == null)
                return true;

            // The handled weapon got destroyed while in hand (no release event reached us). Free this handler again.
            if (WeaponVobContainer.Go == null)
            {
                Logger.LogWarning("Handled weapon was destroyed while held. Resetting weapon attack handler.",
                    LogCat.VR);
                FullStopHandling();
                return true;
            }

            // The same weapon is trying to be grabbed by another hand.
            if (WeaponVobContainer == newWeapon)
                return true;

            // else
            return false;
        }

        public bool TryUnHandle(WeaponPhysicsConfig weaponConfig, VrHandSide handSide)
        {
            if (!CanUnHandle(handSide))
                return false;

            if (handSide == VrHandSide.Left)
                _handlesLeftHand = false;
            else if (handSide == VrHandSide.Right)
                _handlesRightHand = false;

            _swing.SetHolding(_handlesLeftHand, _handlesRightHand);

            // Alter weight now, before we potentially unset VobContainer and Rigidbody.
            Weight.SetHands(GetHandCount(), weaponConfig);

            if (!_handlesRightHand && !_handlesLeftHand)
                FullStopHandling();

            return true;
        }

        /// <summary>
        /// Unhandle means: Do we released item in hand which we handled?
        /// Hint: We can only have one item in a hand at a time. Therefore, we don't need to check for the rigidbody itself.
        /// </summary>
        private bool CanUnHandle(VrHandSide releasedHandSide)
        {
            if (releasedHandSide == VrHandSide.Left)
                return _handlesLeftHand;
            else
                return _handlesRightHand;
        }

        private void FullStopHandling()
        {
            // We need to execute it before we clear values.
            EndAttack();

            WeaponVobContainer = null;
            _weaponRigidbody = null;
            Weight.Stop();
            _handlesLeftHand = false;
            _handlesRightHand = false;
            _owner = null;
            _notSwingingSeconds = float.MaxValue;
            _recentContacts.Clear();
            _pendingHits.Clear();
            _heldSparedHits.Clear();
            // Samples of an earlier hold (a throw, the weapon flying into the hand) started the next swing at once.
            _swing.Stop();
        }

        private int GetHandCount()
        {
            return (_handlesLeftHand ? 1 : 0) + (_handlesRightHand ? 1 : 0);
        }

        private IAnimation GetAttackAnimation()
        {
            // Gothic's side attack, the one a VR swing is closest to.
            var attackAnimationName = $"t_{(Is2HD() ? "2" : "1")}hAttackL";
            var mds = _resourceCacheService.TryGetModelScript("Humans");
            return mds?.Animations.FirstOrDefault(i => i.Name.EqualsIgnoreCase(attackAnimationName));
        }

        public VmGothicEnums.WeaponState GetWeaponState()
        {
            if (WeaponVobContainer == null)
                return VmGothicEnums.WeaponState.NoWeapon;

            return Is2HD() ? VmGothicEnums.WeaponState.W2H : VmGothicEnums.WeaponState.W1H;
        }

        private bool Is2HD()
        {
            return (WeaponVobContainer.GetItemInstance().Flags & _twoHandedFlags) != 0;
        }

        private void CalculateAttackSound(IAnimation attackAnim)
        {
            var soundAttack = attackAnim.SoundEffects.FirstOrDefault();

            if (soundAttack == null)
            {
                Logger.LogWarning($"Humans.mds: '{attackAnim.Name}' has no sound effect. Weapon swing will be silent.",
                    LogCat.VR);
                return;
            }

            // The sound plays as the attack starts, not at the animation's sound frame: the swing is detected near
            // its end already (VrSwingSampler), the frame's delay let the woosh come after the arm had stopped.
            _swingSwordSound = _vmCacheService.TryGetSfxData(soundAttack.Name);
        }

        /// <summary>
        /// Every rendered frame: the tracked controllers move per frame, not per physics step.
        /// </summary>
        public void SampleSwing()
        {
            if (_weaponRigidbody == null)
                return;

            _swing.Sample();
        }

        /// <summary>
        /// Every physics step: the attack window logic, on the latest swing values.
        /// </summary>
        public void FixedUpdate()
        {
            if (_weaponRigidbody == null)
                return;

            UpdateVrAttackLogic();
        }

        /// <summary>
        /// A swing (VrSwingSampler) is an attack in any direction, a thrust too. It hits each NPC once while the weapon
        /// recovers (1H 0.6 s, 2H 0.72 s: Gothic's time until its next side attack, VRConstants.Melee). A swing while
        /// it recovers is a weak attack - Gothic's weak hit whatever the roll, and the recovery starts over - or
        /// nothing (Immersion option recoverySwing). Weapon skill only changes the roll (MeleeDamageDomain).
        /// Docs/vr-melee.md.
        /// </summary>
        private void UpdateVrAttackLogic()
        {
            if (_owner == null)
                return;

            if (_isAttacking)
            {
                _attackElapsed += Time.fixedDeltaTime;
                if (_attackElapsed >= _recoverySeconds)
                    EndAttack();
                else
                    ReleaseHeldSparedHits(Time.time - VRConstants.Melee.SparedContactHoldSeconds);
            }

            if (!_swing.IsSwinging())
            {
                _notSwingingSeconds += Time.fixedDeltaTime;
                return;
            }

            var isNewSwing = _notSwingingSeconds >= VRConstants.Melee.SwingReArmSeconds;
            _notSwingingSeconds = 0f;
            if (!isNewSwing)
                return;

            // An unconscious hero can still swing a weapon picked up again - but it's no attack.
            if (_owner.Props.BodyState == VmGothicEnums.BodyState.BsUnconscious)
            {
                Logger.LogEditor("[VrSwing] Swing of an unconscious hero - no attack.", LogCat.VR);
                return;
            }

            if (!_isAttacking)
                StartAttack(isWeak: false);
            else if (IsRecoverySwingWeak())
                StartAttack(isWeak: true);
            else
                Logger.LogEditor("[VrSwing] Swing while the weapon recovers - no attack (recoverySwing off).",
                    LogCat.Fight);
        }

        private bool IsRecoverySwingWeak()
        {
            return _configService.IsGothicOptionOn(VRConstants.IniNames.RecoverySwing,
                VRConstants.RecoverySwingDefaultValue == 1);
        }

        private void StartAttack(bool isWeak)
        {
            _isAttacking = true;
            _isWeakAttack = isWeak;
            _attackElapsed = 0f;
            _recoverySeconds = Is2HD()
                ? VRConstants.Melee.TwoHandedRecoverySeconds
                : VRConstants.Melee.OneHandedRecoverySeconds;
            // A held spared hit of the attack this swing cut short still lands.
            ReleaseHeldSparedHits(float.MaxValue);
            _hitTargets.Clear();
            _hasHitEnemy = false;

            // Which values made this a swing (to tune the thresholds from). Built inside the call: LogEditor is
            // stripped in release, its arguments then cost nothing.
            Logger.LogEditor($"[VrSwing] {(isWeak ? "Weak attack" : "Attack")}: {_swing.Describe()}", LogCat.VR);

            PlaySwingSound();
            GlobalEventDispatcher.HeroWeaponAttackStarted.Invoke(_owner, WeaponVobContainer);

            // The swing is the hero's "prehit" - NPCs can parry or jump back.
            if (_owner.PrefabProps?.IsHero() == true)
                GlobalEventDispatcher.HeroMeleeSwing.Invoke();

            // The blade touched them during the swing, before it was recognized: they are hit now, after the prehit.
            var now = Time.time;
            foreach (var contact in _recentContacts)
            {
                if (now - contact.Time <= VRConstants.Melee.ContactBeforeSwingSeconds)
                    QueueHit(contact.Target, contact.Position);
            }
            _recentContacts.Clear();
        }

        private void EndAttack()
        {
            if (!_isAttacking)
                return;

            _isAttacking = false;
            ReleaseHeldSparedHits(float.MaxValue);
            _hitTargets.Clear();
            GlobalEventDispatcher.HeroWeaponRecovered.Invoke(_owner, WeaponVobContainer);
        }

        private void PlaySwingSound()
        {
            // A mod's Humans.mds can be missing the swing sound effect on this attack animation.
            if (_swingSwordSound == null || _weaponRigidbody == null)
                return;

            var clip = _audioService.CreateAudioClip(_swingSwordSound.GetRandomSound());
            _vrSfxPlayer.Play(clip, _weaponRigidbody.position);
        }

        /// <summary>
        /// The weapon attacks right now (the last swing's attack, until the weapon recovered).
        /// </summary>
        public bool IsAttacking => _isAttacking;

        /// <summary>
        /// The blade touches an NPC (VRWeaponAttackAdapter). Attacking: it is hit, once per attack. Otherwise it is
        /// remembered a short while - the swing that hits it may be recognized only after the touch.
        /// </summary>
        public void ReportContact(NpcContainer target, Vector3 position)
        {
            if (target == null)
                return;

            if (_isAttacking)
            {
                QueueHit(target, position);
                return;
            }

            var now = Time.time;
            _recentContacts.RemoveAll(contact => contact.Target == target ||
                                                 now - contact.Time > VRConstants.Melee.ContactBeforeSwingSeconds);
            _recentContacts.Add((target, position, now));
        }

        /// <summary>
        /// Each NPC once per attack. Enemies first: a spared NPC (FightService.IsHeroHitSpared) waits
        /// SparedContactHoldSeconds and is dropped when the attack hits an enemy - the drowner, not the companion next
        /// to him, like the engine's focus.
        /// </summary>
        private void QueueHit(NpcContainer target, Vector3 position)
        {
            if (!_hitTargets.Add(target))
                return;

            if (!_fightService.IsHeroHitSpared(target))
            {
                DropHeldSparedHits();
                _hasHitEnemy = true;
                _pendingHits.Add((target, position));
            }
            else if (_hasHitEnemy)
            {
                Logger.LogEditor($"[VrSwing] {target.Instance.GetName(NpcNameSlot.Slot0)} spared - the attack hit " +
                                 "an enemy", LogCat.Fight);
            }
            else
            {
                _heldSparedHits.Add((target, position, Time.time));
            }
        }

        private void DropHeldSparedHits()
        {
            foreach (var held in _heldSparedHits)
                Logger.LogEditor($"[VrSwing] {held.Target.Instance.GetName(NpcNameSlot.Slot0)} spared - the attack " +
                                 "hit an enemy", LogCat.Fight);
            _heldSparedHits.Clear();
        }

        /// <summary>
        /// Held spared hits touched until touchedBefore land now (FightService bumps them).
        /// </summary>
        private void ReleaseHeldSparedHits(float touchedBefore)
        {
            for (var i = 0; i < _heldSparedHits.Count;)
            {
                var held = _heldSparedHits[i];
                if (held.Time > touchedBefore)
                {
                    i++;
                    continue;
                }

                _pendingHits.Add((held.Target, held.Position));
                _heldSparedHits.RemoveAt(i);
            }
        }

        /// <summary>
        /// The next hit to dispatch (VRWeaponService), with whether it is the weak attack of a swing while the weapon
        /// recovered.
        /// </summary>
        public bool TryTakeHit(out NpcContainer target, out Vector3 position, out bool isWeak)
        {
            isWeak = _isWeakAttack;
            if (_pendingHits.Count == 0)
            {
                target = null;
                position = default;
                return false;
            }

            (target, position) = _pendingHits[0];
            _pendingHits.RemoveAt(0);
            return true;
        }

        public NpcContainer GetOwner()
        {
            return _owner;
        }

        public GlobalEventDispatcher.HandSide GetHandSide()
        {
            return _handValue;
        }
    }
}

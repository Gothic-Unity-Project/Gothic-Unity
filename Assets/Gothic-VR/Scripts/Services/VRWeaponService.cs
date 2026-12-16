using Gothic.Core;
using ZenKit.Daedalus;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Services;
using Gothic.Core.Adapters.Vob.Item;
using Gothic.Core.Const;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Logging;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Gothic.VR.Domain.Player;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Models.Vob;
using Gothic.Core.Extensions;
using JetBrains.Annotations;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services
{
    /// <summary>
    /// Logic goes like this:
    /// * At first, our logic is executed in _firstAttackDomain. Either one handed or two handed.
    /// * If we grab another weapon which is not handled by the first Domain already, then let's handle it by the _second one.
    /// </summary>
    public class VRWeaponService
    {
        /// Disable sounds when Backpack is currently being refilled.
        public bool DrawSoundsActive = true;

        [Inject] private AudioService _audioService;
        [Inject] private PlayerService _playerService;
        [Inject] private NpcAiService _npcAiService;
        [Inject] private NpcHelperService _npcHelperService;
        [Inject] private ConfigService _configService;
        [Inject] private IVrSfxPlayer _vrSfxPlayer;
        [Inject] private VRPlayerService _vrPlayerService;

        private readonly VrWeaponAttackDomain _firstAttackDomain = new VrWeaponAttackDomain().Inject();

        // The weapon whose FightHit is being dispatched (BeginWeaponHit/EndWeaponHit).
        private VobContainer _hittingWeapon;
        private readonly VrWeaponAttackDomain _secondAttackDomain = new VrWeaponAttackDomain().Inject();

        // The hero's stab finish (one stuck blade at a time).
        private VrStabFinishDomain _stabFinish;
        // Gothic.ini stabFinish, read on first use and again when the menu changes it (asked every physics step).
        private bool? _isStabFinishOn;

        // A rune/scroll readied in the hands (VRRuneCaster).
        private bool _isRuneReadied;

        // Fists. Created on first use, like the stab finish (its services live in the VR scene scope).
        private VrFistDomain _fistDomain;

        public void Init()
        {
            GlobalEventDispatcher.HeroWeaponAttackStarted.AddListener(OnWeaponAttackStarted);
            GlobalEventDispatcher.HeroWeaponRecovered.AddListener(OnWeaponRecovered);
            GlobalEventDispatcher.HeroKnockedOut.AddListener(OnHeroKnockedOut);
            GlobalEventDispatcher.PlayerPrefUpdated.AddListener(OnPlayerPrefUpdated);
            GlobalEventDispatcher.MeleeHitLanded.AddListener(OnMeleeHitLanded);
        }

        /// <summary>
        /// A hit of the weapon being dispatched landed (not parried, not blocked): its blade stops there a moment
        /// (Immersion option hitStop).
        /// </summary>
        private void OnMeleeHitLanded(NpcContainer attacker, NpcContainer target, Vector3 position, bool isFullHit)
        {
            if (_hittingWeapon != null && _configService.IsGothicOptionOn(VRConstants.IniNames.HitStop,
                    VRConstants.HitStopDefaultValue == 1))
                GetAttackDomain(_hittingWeapon)?.HoldStillAfterHit(isFullHit);
        }

        private void OnPlayerPrefUpdated(string key, object value)
        {
            if (key == VRConstants.IniNames.StabFinish)
                _isStabFinishOn = null;

            // A weapon held while the menu is open changes its weight at once.
            if (key == VRConstants.IniNames.WeaponWeight)
            {
                _firstAttackDomain.UpdateFollowLag();
                _secondAttackDomain.UpdateFollowLag();
            }
        }

        /// <summary>
        /// MVP: vanilla drops the hero's readied weapon when knocked out.
        /// In VR we let the hands drop every melee weapon they hold. Release events handle the rest (attack domain,
        /// flags). Dropped, not let go: a swing cut short threw the weapon far away with the hand's speed.
        /// </summary>
        private void OnHeroKnockedOut(NpcContainer hero)
        {
            foreach (var hand in _vrPlayerService.GetHandGrabbers())
            {
                var container = _vrPlayerService.GetHeldContainer(hand);
                if (container == null || !container.IsMeleeWeapon())
                    continue;
                var item = container.GetItemInstance()!;

                var held = hand.Held;
                Logger.Log($"[VRWeaponService] Hero knocked out - dropping '{item.Name}' from {hand.HandSide} hand " +
                           $"at {held?.transform.position}.", LogCat.VR);
                if (held != null)
                    held.Drop();
                else
                    hand.ForceRelease();
            }
        }

        /// <summary>
        /// Every rendered frame: the held weapons' swings are sampled from the tracked controllers.
        /// </summary>
        public void Update()
        {
            _firstAttackDomain.SampleSwing();
            _secondAttackDomain.SampleSwing();
        }

        public void FixedUpdate()
        {
            _firstAttackDomain.FixedUpdate();
            DispatchHits(_firstAttackDomain);
            _secondAttackDomain.FixedUpdate();
            DispatchHits(_secondAttackDomain);
            _fistDomain ??= new VrFistDomain().Inject();
            if (_fistDomain.Tick())
                UpdateHeroWeaponState();
            if (_stabFinish?.IsStuck == true)
                _stabFinish.Tick();
        }

        /// <summary>
        /// The "stabFinish" option (Immersion menu): an unconscious NPC is finished off by a stab
        /// kept in the body only (VrStabFinishDomain).
        /// </summary>
        public bool IsStabFinishOn()
        {
            _isStabFinishOn ??= _configService.Gothic.GetInt(VRConstants.IniNames.StabFinish,
                VRConstants.StabFinishDefaultValue) == 1;
            return _isStabFinishOn.Value;
        }

        /// <summary>
        /// A blade sticks in a body right now - nothing else to check until it lets go.
        /// </summary>
        public bool IsStabFinishStuck()
        {
            return _stabFinish?.IsStuck == true;
        }

        /// <summary>
        /// The weapon is wielded: one of the attack domains handles it (a melee weapon in the hero's hand). Whether any
        /// item is held at all is VobContainer.IsHeldByPlayer (VRPlayerService).
        /// </summary>
        public bool IsWielded(VobContainer vobContainer)
        {
            return vobContainer != null &&
                   (vobContainer == _firstAttackDomain.WeaponVobContainer ||
                    vobContainer == _secondAttackDomain.WeaponVobContainer);
        }

        /// <summary>
        /// The hero's held weapon entered an unconscious NPC: a stab along the blade sticks it in.
        /// </summary>
        public void TryStabFinish(VobContainer weapon, NpcContainer target, VrInteractable interactable)
        {
            if (_stabFinish?.IsStuck == true)
                return;

            var attacker = GetWeaponOwner(weapon);
            if (attacker?.PrefabProps == null || !attacker.PrefabProps.IsHero())
                return;

            if (!TryGetSwing(weapon, out var swing))
                return;

            // Created on first use, like the scene's other VR domains (its services live in the VR scene scope).
            _stabFinish ??= new VrStabFinishDomain().Inject();
            _stabFinish.TryStab(attacker, target, interactable, swing);
        }

        /// <summary>
        /// The swing sampler of a wielded weapon (hand speed and blade axis in tracking space). false if no attack
        /// domain handles it.
        /// </summary>
        public bool TryGetSwing(VobContainer weapon, out VrSwingSampler sampler)
        {
            sampler = null;
            if (weapon == null)
                return false;

            if (weapon == _firstAttackDomain.WeaponVobContainer)
                sampler = _firstAttackDomain.Swing;
            else if (weapon == _secondAttackDomain.WeaponVobContainer)
                sampler = _secondAttackDomain.Swing;
            return sampler != null && sampler.IsActive;
        }

        public void OnGrabbed(VrHandSide handSide, VobContainer vobContainer, WeaponPhysicsConfig weaponConfig)
        {
            var heroContainer = _playerService.HeroContainer;

            if (!_firstAttackDomain.TryHandle(vobContainer, weaponConfig, handSide, heroContainer))
            {
                // If we can't handle with the first handler, then it's a second weapon grabbed with another hand.
                _secondAttackDomain.TryHandle(vobContainer, weaponConfig, handSide, heroContainer);
            }

            UpdateHeroWeaponState();
        }

        public void OnReleased(VrHandSide handSide, WeaponPhysicsConfig weaponConfig)
        {
            if (!_firstAttackDomain.TryUnHandle(weaponConfig, handSide))
            {
                // If we can't handle with the first handler, then it's a second weapon released from another hand.
                _secondAttackDomain.TryUnHandle(weaponConfig, handSide);
            }

            UpdateHeroWeaponState();
        }

        /// <summary>
        /// Called by VRRuneCaster (rune dual-grabbed / released). Can't be derived from hero.ActiveSpell,
        /// as spell ID 0 (SPL_LIGHT) is the same as "no spell".
        /// </summary>
        public void SetRuneReadied(bool isReadied)
        {
            _isRuneReadied = isReadied;
            UpdateHeroWeaponState();
        }

        /// <summary>
        /// A bow/crossbow in any hand (VRBow/VRCrossbow shoot with it). Read from the hands, not pushed by the
        /// components: two held crossbows, one let go, still leave the hero armed. VRPlayerService's grabbed items,
        /// not the backend's hands: they already forgot a hand that is letting go right now.
        /// </summary>
        private VmGothicEnums.WeaponState GetHeldRangedState()
        {
            var state = GetRangedState(_vrPlayerService.GrabbedItemLeft);
            return state != VmGothicEnums.WeaponState.NoWeapon
                ? state
                : GetRangedState(_vrPlayerService.GrabbedItemRight);
        }

        private VmGothicEnums.WeaponState GetRangedState(GameObject heldItem)
        {
            if (heldItem == null)
                return VmGothicEnums.WeaponState.NoWeapon;

            var item = heldItem.GetComponentInParent<VobLoader>()?.Container?.GetItemInstance();
            return item.GetRangedWeaponState();
        }

        /// <summary>
        /// Gothic knows only one readied weapon at a time. VR hands can hold several, so we pick:
        /// melee weapon in any hand > held crossbow/bow > readied rune (VRRuneCaster) > fist > nothing.
        /// NPCs react to the result via PERC_DRAWWEAPON/PERC_ASSESSFIGHTER/PERC_ASSESSREMOVEWEAPON.
        /// </summary>
        public void UpdateHeroWeaponState()
        {
            var state = _firstAttackDomain.GetWeaponState();
            if (state == VmGothicEnums.WeaponState.NoWeapon)
                state = _secondAttackDomain.GetWeaponState();
            if (state == VmGothicEnums.WeaponState.NoWeapon)
                state = GetHeldRangedState();
            if (state == VmGothicEnums.WeaponState.NoWeapon && _isRuneReadied)
                state = VmGothicEnums.WeaponState.Mage;
            if (state == VmGothicEnums.WeaponState.NoWeapon && _fistDomain?.IsReadied == true)
                state = VmGothicEnums.WeaponState.Fist;

            // Which melee weapon is readied - Npc_GetReadiedWeapon (orcs tolerate the Ulu-Mulu in the hero's hand).
            var meleeWeapon = _firstAttackDomain.WeaponVobContainer ?? _secondAttackDomain.WeaponVobContainer;
            _npcHelperService.HeroReadiedMeleeWeapon = meleeWeapon?.GetItemInstance();

            _npcAiService.ExtSetHeroWeaponState(state);
        }

        public void PlayDrawSound(VobContainer weapon)
        {
            if (!DrawSoundsActive)
                return;

            switch ((VmGothicEnums.ItemMaterial)weapon.GetItemInstance()!.Material)
            {
                 case VmGothicEnums.ItemMaterial.Metal:
                     var clipMetal = _audioService.CreateAudioClip(DaedalusConst.SoundDrawMetal);
                     _vrSfxPlayer.Play(clipMetal, weapon.Go.transform.position);
                     break;
                 case VmGothicEnums.ItemMaterial.Wood:
                     var clipWood = _audioService.CreateAudioClip(DaedalusConst.SoundDrawWood);
                     _vrSfxPlayer.Play(clipWood, weapon.Go.transform.position);
                     break;
                 // All others will be ignored as they're e.g., a bow.
                 default:
                     break;
            }
        }

        public void PlayUndrawSound(VobContainer weapon)
        {
            if (!DrawSoundsActive)
                return;

            switch ((VmGothicEnums.ItemMaterial)weapon.GetItemInstance()!.Material)
            {
                case VmGothicEnums.ItemMaterial.Metal:
                    var clipMetal = _audioService.CreateAudioClip(DaedalusConst.SoundUndrawMetal);
                    _vrSfxPlayer.Play(clipMetal, weapon.Go.transform.position);
                    break;
                case VmGothicEnums.ItemMaterial.Wood:
                    var clipWood = _audioService.CreateAudioClip(DaedalusConst.SoundUndrawWood);
                    _vrSfxPlayer.Play(clipWood, weapon.Go.transform.position);
                    break;
                // All others will be ignored as they're e.g., a bow.
                default:
                    break;
            }
        }

        /// <summary>
        /// The weapon attacks right now: its last swing's attack, until it recovered (VrWeaponAttackDomain).
        /// </summary>
        public bool IsWeaponAttacking(VobContainer weapon)
        {
            return GetAttackDomain(weapon)?.IsAttacking ?? false;
        }

        /// <summary>
        /// The held weapon's blade touches an NPC (VRWeaponAttackAdapter): its attack hits it once, or, outside an
        /// attack, the touch counts for a swing recognized right after it (VrWeaponAttackDomain.ReportContact).
        /// </summary>
        public void OnBladeTouched(VobContainer weapon, NpcContainer target, Vector3 position)
        {
            var domain = GetAttackDomain(weapon);
            if (domain == null)
                return;

            domain.ReportContact(target, position);
            DispatchHits(domain);
        }

        /// <summary>
        /// The hand(s) holding the weapon, None if no hand does.
        /// </summary>
        public GlobalEventDispatcher.HandSide GetHandSideOfWeapon(VobContainer weapon)
        {
            return GetAttackDomain(weapon)?.GetHandSide() ?? GlobalEventDispatcher.HandSide.None;
        }

        /// <summary>
        /// The weapon's hits: FightHit with the held weapon (it isn't equipped in VR - the hit carries it, by its
        /// symbol: a world item's vob name isn't always it) and whether it is Gothic's weak hit.
        /// </summary>
        private void DispatchHits(VrWeaponAttackDomain domain)
        {
            while (domain.TryTakeHit(out var target, out var position, out var isWeak))
            {
                var attacker = domain.GetOwner();
                var weapon = domain.WeaponVobContainer;
                if (attacker == null || weapon == null)
                    return;

                Logger.LogEditor($"[VRWeaponService] {(isWeak ? "Weak hit" : "Hit")}: " +
                                 $"{attacker.Instance.GetName(NpcNameSlot.Slot0)} -> " +
                                 $"{target.Instance.GetName(NpcNameSlot.Slot0)}", LogCat.Fight);

                // The haptics feel the hit in the hand holding this weapon (MeleeHitLanded during the dispatch).
                BeginWeaponHit(weapon);
                try
                {
                    GlobalEventDispatcher.FightHit.Invoke(attacker, target, position,
                        new MeleeStrike(weapon.GetItemInstance(), isWeak));
                }
                finally
                {
                    EndWeaponHit();
                }
            }
        }

        [CanBeNull]
        private VrWeaponAttackDomain GetAttackDomain(VobContainer weapon)
        {
            if (weapon == null)
                return null;
            if (weapon == _firstAttackDomain.WeaponVobContainer)
                return _firstAttackDomain;
            return weapon == _secondAttackDomain.WeaponVobContainer ? _secondAttackDomain : null;
        }

        /// <summary>
        /// Returns the NpcContainer of the player who owns the weapon, or null if not found.
        /// </summary>
        public NpcContainer GetWeaponOwner(VobContainer vobContainer)
        {
            if (vobContainer == null)
                return null;

            if (vobContainer == _firstAttackDomain.WeaponVobContainer)
                return _firstAttackDomain.GetOwner();
            else if (vobContainer == _secondAttackDomain.WeaponVobContainer)
                return _secondAttackDomain.GetOwner();
            else
                return null;
        }

        private void OnWeaponAttackStarted(NpcContainer attacker, VobContainer weapon)
        {
            ChangeWeaponTrail(weapon, true);
        }

        private void OnWeaponRecovered(NpcContainer attacker, VobContainer weapon)
        {
            ChangeWeaponTrail(weapon, false);
        }

        private void ChangeWeaponTrail(VobContainer weapon, bool enable)
        {
            // Go can already be destroyed (Unity null). Throwing here would abort HVR's release chain.
            if (weapon?.Go == null)
                return;

            var weaponAdapter = weapon.Go.GetComponentInChildren<WeaponAdapter>();
            if (weaponAdapter == null)
                return;

            if (enable)
                weaponAdapter.StartTrail();
            else
                weaponAdapter.EndTrail();
        }

        /// <summary>
        /// The weapon is hitting: its FightHit is being dispatched (DispatchHits), until EndWeaponHit.
        /// </summary>
        private void BeginWeaponHit(VobContainer weapon) => _hittingWeapon = weapon;

        private void EndWeaponHit() => _hittingWeapon = null;

        /// <summary>
        /// The hand(s) of the weapon whose hit is being dispatched (FightHit -> MeleeHitLanded), None outside of one -
        /// a fist, a spell, an NPC's hit. The weapon itself, not its item instance: two swords of one kind are told
        /// apart.
        /// </summary>
        public GlobalEventDispatcher.HandSide HittingWeaponHandSide
        {
            get { return GetAttackDomain(_hittingWeapon)?.GetHandSide() ?? GlobalEventDispatcher.HandSide.None; }
        }
    }
}

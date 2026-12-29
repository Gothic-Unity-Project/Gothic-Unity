using Gothic.Core.Domain.Fight;
using Gothic.Core.Const;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// Blocked melee hits (OpenGothic Npc::takeDamage): an NPC's parry or jump back from the hero's hit, the hero's
    /// own block (IContextHeroBlockService: the platform knows whether he blocks), and the weapons' clash.
    /// </summary>
    public class HeroBlockDomain
    {
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly ContextHeroBlockService _contextHeroBlockService;

        private readonly HitEffectDomain _hitEffectDomain;

        public HeroBlockDomain(HitEffectDomain hitEffectDomain)
        {
            _hitEffectDomain = hitEffectDomain;
        }

        /// <summary>
        /// A parry facing the attacker (30 degrees) or a jump back (90 degrees) takes no damage, weapons clash
        /// (CS_IAI_ sound + CPFX_IAI_ effect). The whole parry/jump back animation counts (the engine: its DEF_WINDOW
        /// frames). heroWeapon: what the hero hit with (FightHit, null: fist) - the clash is its material.
        /// </summary>
        public bool TryBlockNpcHit(NpcContainer attacker, NpcContainer target, ItemInstance heroWeapon)
        {
            if (target.Go == null || attacker.Go == null ||
                target.Props.CurrentAction is not AttackPlayAni { IsInterrupted: false } defence ||
                defence.IsFinished())
                return false;

            var isParry = defence.Move == FightAiMove.Parry &&
                          Attack.IsInAngle(target.Go.transform, attacker.Go.transform.position, FightConst.FocusAngle);
            var isJumpBack = defence.Move == FightAiMove.JumpBack &&
                             Attack.IsInAngle(target.Go.transform, attacker.Go.transform.position,
                                 FightConst.JumpBackAngle);
            if (!isParry && !isJumpBack)
                return false;

            Logger.Log($"[HeroBlockDomain] {target.Instance.GetName(NpcNameSlot.Slot0)} " +
                       $"{(isParry ? "parries" : "jumps back from")} " +
                       $"{attacker.Instance.GetName(NpcNameSlot.Slot0)}'s hit",
                LogCat.Fight);
            if (isParry)
                PlayWeaponBlockEffect(attacker, target, heroWeapon.IsMeleeWeapon() ? heroWeapon.Material : -1);
            return true;
        }

        /// <summary>
        /// A parry is its own state like the engine's - no hits while blocking.
        /// </summary>
        public bool IsHeroBlocking(NpcContainer hero)
        {
            return _contextHeroBlockService.IsBlocking(hero);
        }

        /// <summary>
        /// The blocking hero takes no damage from a human's hit (fists too) or a
        /// monster's with a drawn weapon (orcs, skeletons). Animals, spells and projectiles always hit (they don't come
        /// this way). The platform decides whether the block covers the hit (VR: the attacker where the hero looks).
        /// </summary>
        public bool TryBlockHeroHit(NpcContainer attacker, NpcContainer hero)
        {
            if (attacker.Go == null || hero.Go == null)
                return false;

            var attackerWeapon = (VmGothicEnums.WeaponState)attacker.Vob.FightMode;
            if (!attacker.IsHuman() && !attacker.HasFistModeWeapon() &&
                attackerWeapon is not (VmGothicEnums.WeaponState.W1H or VmGothicEnums.WeaponState.W2H))
                return false;

            if (!_contextHeroBlockService.TryBlock(attacker, hero))
                return false;

            BlockHit(attacker, hero);
            return true;
        }

        private void BlockHit(NpcContainer attacker, NpcContainer hero)
        {
            Logger.Log($"[HeroBlockDomain] The hero blocks {attacker.Instance.GetName(NpcNameSlot.Slot0)}'s hit",
                LogCat.Fight);
            PlayWeaponBlockEffect(attacker, hero, GetNpcWeaponMaterial(attacker));
            GlobalEventDispatcher.HeroBlockedHit.Invoke(attacker);
        }

        /// <summary>
        /// The weapons clash (HitEffectDomain.PlayWeaponBlock) in front of the defender. Without a weapon on either
        /// side there's nothing.
        /// </summary>
        private void PlayWeaponBlockEffect(NpcContainer attacker, NpcContainer target, int attackerMaterial)
        {
            var defenderMaterial = GetDefenderMaterial(target);
            if (attackerMaterial < 0 || defenderMaterial < 0)
            {
                Logger.Log($"[HeroBlockDomain] Parry without a clash: attacker material {attackerMaterial}, " +
                           $"defender material {defenderMaterial}", LogCat.Fight);
                return;
            }

            var position = target.Go.transform.position + Vector3.up * FightConst.NpcCenterHeight +
                           (attacker.Go.transform.position - target.Go.transform.position).normalized * 0.4f;
            _hitEffectDomain.PlayWeaponBlock(attackerMaterial, defenderMaterial, position);
        }

        /// <summary>
        /// An attacking NPC's weapon material (-1: fists, claws). A goblin's weapon isn't equipped, only held.
        /// </summary>
        private int GetNpcWeaponMaterial(NpcContainer attacker)
        {
            return (_npcHelperService.ExtNpcGetEquippedMeleeWeapon(attacker.Instance) ??
                    (attacker.HasFistModeWeapon() ? _vmCacheService.TryGetItemData(attacker.Props.CurrentItem) : null))
                ?.Material ?? -1;
        }

        /// <summary>
        /// The blocking hero's held weapon isn't equipped either.
        /// </summary>
        private int GetDefenderMaterial(NpcContainer target)
        {
            if (target.PrefabProps != null && target.PrefabProps.IsHero())
                return _contextHeroBlockService.GetBlockWeaponMaterial(target);

            return (_npcHelperService.ExtNpcGetEquippedMeleeWeapon(target.Instance) ??
                    (target.Props.CurrentItem >= 0 ? _vmCacheService.TryGetItemData(target.Props.CurrentItem) : null))
                ?.Material ?? -1;
        }
    }
}

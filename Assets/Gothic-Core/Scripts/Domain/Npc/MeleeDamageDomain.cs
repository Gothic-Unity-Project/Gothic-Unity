using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Vm;
using Gothic.Core.Services.Culling;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// The damage of a hit (melee: OpenGothic DamageCalculator::swordDamage): roll, damage types, protection, minimal
    /// damage, immortality, a mod's OnDamage hooks (VmExternalService.RunDamageHooks). The game version's formula
    /// comes from IMeleeDamageRule (G1/G2 module).
    /// </summary>
    public class MeleeDamageDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly ContextMeleeDamageRuleService _meleeDamageRule;
        [Inject] private readonly PlayerService _playerService;
        [Inject] private readonly VmExternalService _vmExternalService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;

        private int? _minimalDamage;


        /// <summary>
        /// The hit takes the target's hit points. IsDown: they are gone - the caller decides: knocked out or dead.
        /// IsFullHit: a melee hit with Gothic's roll won and the weapon's requirements met (VR feels it apart from the
        /// weak one); a spell's or projectile's hit counts as full. A spell or projectile passes its damage
        /// (damageOverride) and what it is (overrideMode: magic or range) - only the protection of its type
        /// (overrideProtectionIndex) is taken off. heroWeapon: the weapon of the hero's melee hit (FightHit), null for
        /// fists - NPCs hit with their equipped weapon. isForcedWeak: Gothic's weak hit whatever the roll (VR: a swing
        /// while the weapon recovered, MeleeStrike). Like the engine's oCNpc::OnDamage, a mod's OnDamage hooks see the
        /// hit first (DamageDescriptor) and may change each damage type's damage; IsDamageDontKill: a hook decided the
        /// hit knocks out instead of killing. The hooks behind the damage run after the hit points are taken - IsDown
        /// is what they leave. What the hooks write into the NPCs' instances (a boss heals, life steal) is taken over
        /// before the damage and after it (NpcService.TakeOverScriptWrites).
        /// </summary>
        public (bool IsDown, bool IsFullHit, bool IsDamageDontKill) ApplyHit(NpcContainer attacker,
            NpcContainer target, int? damageOverride = null, int overrideProtectionIndex = (int)DamageType.Fire,
            ItemInstance heroWeapon = null, bool isForcedWeak = false,
            DamageWeaponMode overrideMode = DamageWeaponMode.Magic)
        {
            int damage;
            bool isImmune;
            var isFullHit = true;
            var isRequirementCapped = false;
            DamageDescriptor descriptor;
            if (damageOverride.HasValue)
            {
                // FIXME: spells use their own damage type (overrideProtectionIndex stays Fire for them).
                descriptor = CreateOverrideDescriptor(attacker, target, damageOverride.Value, overrideProtectionIndex,
                    overrideMode);
                RunDamageHooks(descriptor);
                damage = target.ApplyProtection(descriptor.DamageTypes,
                    (type, protection) => Mathf.Max(0, descriptor.Damage[type] - protection), out isImmune);
            }
            else
            {
                var melee = CalculateMeleeDamage(attacker, target, heroWeapon, isForcedWeak, out descriptor);
                damage = melee.Damage;
                isImmune = melee.IsImmune;
                isRequirementCapped = melee.IsRequirementCapped;
                isFullHit = melee.IsRollSuccess && !isRequirementCapped;
            }

            // Like the engine, a hit never does less than NPC_MINIMAL_DAMAGE (Balancing.d, G1: 1) unless the target is
            // immune (-1) - a meatbug (fire protection 100) took 0 from a 50 damage fire storm and burned without
            // losing HP.
            if (!isImmune)
                damage = Mathf.Max(damage, GetMinimalDamage());

            // 1 also against the minimal damage (Mroczne Tajemnice: 5).
            if (isRequirementCapped && !isImmune)
                damage = 1;

            var isTargetHero = target.Instance.IsHero(_gameStateService.GothicVm);
            // NPC_FLAG_IMMORTAL: take no damage, but combat still plays out normally. Marvin's god mode for the hero
            // likewise (the script flag is left alone - AI reads it).
            if (target.Instance.IsImmortal() || (isTargetHero && _playerService.IsGodMode))
            {
                Logger.Log($"[FightService] {target.Instance.GetName(NpcNameSlot.Slot0)} is immortal — 0 damage",
                    LogCat.Npc);
                damage = 0;
            }

            // A hook knocked him out (Npc_DropUnconscious, FightService.KnockOutByScript): like any knocked out NPC
            // he takes no damage - the hit doesn't kill him afterwards.
            if (target.IsKnockedOut())
            {
                Logger.Log($"[FightService] {target.Instance.GetName(NpcNameSlot.Slot0)} was knocked out by the " +
                           "hit's hooks — 0 damage", LogCat.Fight);
                damage = 0;
            }

            // After the hooks: one of them may have healed the victim or set its hit points.
            var hitPoints = target.Vob.GetAttribute((int)NpcAttribute.HitPoints);
            var maxHP = target.Vob.GetAttribute((int)NpcAttribute.HitPointsMax);
            Logger.Log($"[FightService.OnHitUpdateHealth] {target.Instance.GetName(NpcNameSlot.Slot0)}: " +
                       $"{hitPoints} - {damage} dmg", LogCat.Npc);

            hitPoints -= damage;

            Logger.Log($"[FightService.OnHitUpdateHealth] {target.Instance.GetName(NpcNameSlot.Slot0)} HP after: " +
                       $"{hitPoints}/{maxHP}", LogCat.Npc);

            // Health bars follow via GlobalEventDispatcher.NpcAttributeChanged.
            _npcService.SetAttribute(target, NpcAttribute.HitPoints, hitPoints);

            _npcService.TakeOverScriptWrites(_vmExternalService.RunDamageAppliedHooks(descriptor), target);
            if (descriptor.IsDamageDontKill)
                Logger.Log($"[FightService] A script hook: the hit on {target.Instance.GetName(NpcNameSlot.Slot0)} " +
                           "doesn't kill", LogCat.Fight);
            return (target.Vob.GetAttribute((int)NpcAttribute.HitPoints) <= 0, isFullHit, descriptor.IsDamageDontKill);
        }

        /// <summary>
        /// A mod's OnDamage hooks see the hit, what they write into the NPCs' instances is taken over. Not for a culled
        /// NPC (out of the hero's range): its AI doesn't run, it doesn't fight - its mod's big hook scripts needn't
        /// either.
        /// </summary>
        private void RunDamageHooks(DamageDescriptor descriptor)
        {
            if (!IsAwake(descriptor.Attacker) || !IsAwake(descriptor.Victim))
                return;
            _npcService.TakeOverScriptWrites(_vmExternalService.RunDamageHooks(descriptor), descriptor.Victim);
        }

        private bool IsAwake(NpcContainer npc)
        {
            return npc.Instance.IsHero(_gameStateService.GothicVm) || _npcMeshCullingService.IsAwake(npc);
        }

        /// <summary>
        /// A spell's or projectile's hit: its damage in its one damage type. A spell carries the caster's active spell.
        /// </summary>
        private DamageDescriptor CreateOverrideDescriptor(NpcContainer attacker, NpcContainer target, int damage,
            int protectionIndex, DamageWeaponMode mode)
        {
            var descriptor = new DamageDescriptor(attacker, target, mode)
            {
                DamageTypes = 1 << protectionIndex
            };
            descriptor.Damage[protectionIndex] = damage;
            if (mode != DamageWeaponMode.Magic || attacker.ActiveSpell <= 0)
                return descriptor;

            descriptor.SpellId = attacker.ActiveSpell;
            descriptor.SpellLevel = attacker.ActiveSpellLevel;
            descriptor.SpellCategory = _vmCacheService.TryGetSpellData(attacker.ActiveSpell)?.SpellType ?? 0;
            return descriptor;
        }

        /// <summary>
        /// The protection (PROT_*) index of a damage type mask (DAM_*): its lowest bit, blunt without one. Spells and
        /// projectiles pass it to ApplyHit.
        /// </summary>
        public static int GetProtectionIndex(int damageTypeMask)
        {
            for (var i = 0; i < 8; i++)
            {
                if ((damageTypeMask & (1 << i)) != 0)
                    return i;
            }

            return (int)DamageType.Blunt;
        }

        /// <summary>
        /// Does the NPC have the attributes the weapon needs (ItemInstanceExtension.GetRequirementShare over all of
        /// them, mana too)? If not, requirement/missingAttribute/requiredValue: the one he has the least share of.
        /// </summary>
        public static bool IsWeaponRequirementMet(NpcContainer npc, ItemInstance weapon, out string requirement,
            out int missingAttribute, out int requiredValue)
        {
            requirement = null;
            missingAttribute = -1;
            requiredValue = 0;
            if (weapon.GetRequirementShare(npc, null, out var attribute, out var value) >= 1f)
                return true;

            requirement = $"{attribute} {value} (has {npc.Vob.GetAttribute((int)attribute)})";
            missingAttribute = (int)attribute;
            requiredValue = value;
            return false;
        }

        private int GetMinimalDamage()
        {
            _minimalDamage ??= _gameStateService.GothicVm.GetSymbolByName("NPC_MINIMAL_DAMAGE")?.GetInt(0) ?? 0;
            return _minimalDamage.Value;
        }

        /// <summary>
        /// A melee hit: each type's damage before strength and protection (the NPC's damage[] + the weapon's damage[]
        /// and damageTotal) - what a mod's OnDamage hook may change.
        /// </summary>
        private static DamageDescriptor CreateMeleeDescriptor(NpcContainer attacker, NpcContainer target,
            ItemInstance weapon, int damageTypes)
        {
            var descriptor = new DamageDescriptor(attacker, target,
                weapon != null ? DamageWeaponMode.Melee : DamageWeaponMode.Fist)
            {
                DamageTypes = damageTypes,
                Weapon = weapon
            };
            for (var type = 0; type < FightConst.DamageTypeCount; type++)
            {
                if ((damageTypes & (1 << type)) != 0)
                    descriptor.Damage[type] = attacker.Instance.GetDamage((DamageType)type) +
                                              (weapon != null
                                                  ? weapon.GetDamage((DamageType)type) + weapon.DamageTotal
                                                  : 0);
            }
            return descriptor;
        }

        /// <summary>
        /// Like the engine (OpenGothic DamageCalculator::swordDamage). Per damage type of the weapon (or the NPC's own
        /// damagetype: fists, claws - wolves bite DAM_EDGE): strength + the NPC's damage[] + the weapon's damage[] and
        /// damageTotal - the target's protection of that type; immune types (protection -1) are left out.
        /// The dice roll's meaning and the formula of one type are the game version's (IMeleeDamageRule).
        /// </summary>
        /// The hero's weapon is the one the hit carries (FightHit: the one in his VR hand) - it isn't equipped in VR,
        /// he hit with his strength alone (an NPC in heavy armor took 30 instead of 80). Swung without its requirements
        /// (cond_atr/cond_value, e.g. 50 strength), every hit does only 1 damage.
        private (int Damage, bool IsImmune, bool IsRollSuccess, bool IsRequirementCapped) CalculateMeleeDamage(
            NpcContainer attacker, NpcContainer target, ItemInstance heroWeapon, bool isForcedWeak,
            out DamageDescriptor descriptor)
        {
            var isHeroAttacker = attacker.Instance.IsHero(_gameStateService.GothicVm);
            // The hero: the hit's weapon decides, not his FightMode - in VR one hand can punch while the other holds a
            // sword (FightMode W1H). NPCs: in fist mode the engine hits with the fist, not the sword in the belt.
            ItemInstance weapon;
            if (isHeroAttacker)
                weapon = heroWeapon.IsMeleeWeapon() ? heroWeapon : null;
            else if ((VmGothicEnums.WeaponState)attacker.Vob.FightMode == VmGothicEnums.WeaponState.Fist)
                weapon = null;
            else
                weapon = _npcHelperService.ExtNpcGetEquippedMeleeWeapon(attacker.Instance);

            var mask = weapon?.DamageType ?? attacker.Instance.DamageType;
            if (mask == 0)
                mask = 1 << (int)DamageType.Blunt;

            var isTwoHanded = weapon.IsTwoHanded();
            var diceRoll = Random.Range(0, 100);
            var isRollSuccess = !isForcedWeak &&
                                _meleeDamageRule.IsRollSuccess(attacker, weapon, isTwoHanded, diceRoll);
            var strength = attacker.Vob.GetAttribute((int)NpcAttribute.Strength);

            var hit = CreateMeleeDescriptor(attacker, target, weapon, mask);
            RunDamageHooks(hit);
            descriptor = hit;

            var damage = target.ApplyProtection(hit.DamageTypes, (type, protection) =>
                _meleeDamageRule.TypeDamage(strength, hit.Damage[type], protection, isRollSuccess), out var isImmune);

            var isRequirementCapped = false;

            if (isHeroAttacker && weapon != null && !IsWeaponRequirementMet(attacker, weapon, out var requirement, out _,
                    out _))
            {
                Logger.Log($"[FightService] The hero lacks {requirement} for '{weapon.Name}' - {damage} damage capped " +
                           "to 1", LogCat.Fight);
                damage = Mathf.Min(damage, 1);
                isRequirementCapped = true;
            }

            Logger.Log($"[FightService.MeleeDamage] {attacker.Instance.GetName(NpcNameSlot.Slot0)} -> " +
                       $"{target.Instance.GetName(NpcNameSlot.Slot0)}: weapon '{weapon?.Name ?? "none"}' " +
                       $"mask {mask}, " +
                       $"strength {strength}, {_meleeDamageRule.GetRollResultName(isRollSuccess)} " +
                       $"(dice {diceRoll}) = {damage}" +
                       $"{(isImmune ? " (immune)" : "")}", LogCat.Fight);
            return (damage, isImmune, isRollSuccess, isRequirementCapped);
        }
    }
}

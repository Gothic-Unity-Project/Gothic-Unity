using System;
using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using UnityEngine;
using ZenKit.Daedalus;

namespace Gothic.Core.Extensions
{
    public static class NpcContainerExtension
    {
        /// <summary>
        /// The only writers of the NPC's equipped list (NpcProperties.EquippedItems). Each change tells the listeners
        /// once (NpcEquipmentChanged: the VR hero body shows his weapons from it). Only the list: protection, on_equip
        /// and the armor visual are EquipDomain's.
        /// </summary>
        public static void AddEquippedItem(this NpcContainer npc, ItemInstance item)
        {
            npc.Props.WritableEquippedItems.Add(item);
            GlobalEventDispatcher.NpcEquipmentChanged.Invoke(npc);
        }

        /// <summary>
        /// See AddEquippedItem(). False (and no event) if the item wasn't on the list.
        /// </summary>
        public static bool RemoveEquippedItem(this NpcContainer npc, ItemInstance item)
        {
            if (!npc.Props.WritableEquippedItems.Remove(item))
                return false;

            GlobalEventDispatcher.NpcEquipmentChanged.Invoke(npc);
            return true;
        }

        /// <summary>
        /// See AddEquippedItem(). Removes all matching items, one event if any went.
        /// </summary>
        /// <returns>The number of removed items.</returns>
        public static int RemoveEquippedItems(this NpcContainer npc, Predicate<ItemInstance> match)
        {
            var removed = npc.Props.WritableEquippedItems.RemoveAll(match);
            if (removed > 0)
                GlobalEventDispatcher.NpcEquipmentChanged.Invoke(npc);
            return removed;
        }

        /// <summary>
        /// See AddEquippedItem(). The whole list at once (a loaded save game): one event per NPC.
        /// </summary>
        public static void SetEquippedItems(this NpcContainer npc, IEnumerable<ItemInstance> items)
        {
            var equipped = npc.Props.WritableEquippedItems;
            equipped.Clear();
            equipped.AddRange(items);
            GlobalEventDispatcher.NpcEquipmentChanged.Invoke(npc);
        }

        /// <summary>
        /// Who a hit, knockout or kill counts for: what the hero's summon does counts as the hero's (ZS_Unconscious
        /// checks C_NpcIsHero(other): Buster's admission duel didn't go on after the hero's goblins beat him,
        /// witnesses see the hero as the attacker, a kill counts for the hero's achievements). Anyone else: the
        /// attacker itself.
        /// </summary>
        public static NpcContainer GetCreditedAttacker(this NpcContainer attacker, NpcContainer hero)
        {
            if (attacker?.SummonedBy == null)
                return attacker;

            return hero?.Instance != null && attacker.SummonedBy.Index == hero.Instance.Index ? hero : attacker;
        }

        /// <summary>
        /// The NPC reached its mob and is in one of its states (e.g. seated on a bench).
        /// </summary>
        public static bool IsUsingMob(this NpcContainer npc)
        {
            return npc.PrefabProps?.CurrentInteractable != null && npc.Props.CurrentInteractableStateId >= 0;
        }

        /// <summary>
        /// Knocked out (BS_UNCONSCIOUS), not a magically frozen NPC. Like the scripts (C_NpcIsDown: ZS_Unconscious,
        /// ZS_MagicSleep, dead), ZS_MagicFreeze sets BS_UNCONSCIOUS via AI_PlayAniBS but the victim isn't down:
        /// Mroczne Tajemnice's crawlers freeze with their web and then bite. Before the frozen NPC was invisible to
        /// monsters, dropped as a target and killed by the next hit.
        /// </summary>
        public static bool IsKnockedOut(this NpcContainer npc)
        {
            return npc?.Props != null && npc.Props.BodyState == VmGothicEnums.BodyState.BsUnconscious &&
                   !npc.IsMagicFrozen();
        }

        /// <summary>
        /// Dead or knocked out (a frozen NPC isn't, see IsKnockedOut).
        /// </summary>
        public static bool IsDown(this NpcContainer npc)
        {
            return npc?.Props != null && (npc.Props.IsDead || npc.IsKnockedOut());
        }

        /// <summary>
        /// Where spells and homing aim at an NPC: its upper body above the root (the root is at the feet). One value
        /// for homing projectiles, VR spell throws and the VR lock-on's sight check.
        /// </summary>
        public static Vector3 GetAimPoint(this NpcContainer npc)
        {
            return npc.Go.transform.position + Vector3.up * _aimHeight;
        }

        // Height (m) of the aim point above the NPC's root.
        private const float _aimHeight = 0.4f;

        public static bool IsMagicFrozen(this NpcContainer npc)
        {
            var state = npc?.Vob?.CurrentStateName;
            return state != null && state.StartsWith(DaedalusConst.ZsMagicFreeze, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Fights right now, like the engine's check (OpenGothic WorldObjects::isTargetedBy): a weapon (or fists)
        /// drawn and in its attack state (ZS_Attack, monsters ZS_MM_Attack), not down. Whom it attacks:
        /// Props.TargetNpc.
        /// </summary>
        public static bool IsInAttackState(this NpcContainer npc)
        {
            if (npc?.Vob == null || npc.Props == null || npc.IsDown() ||
                npc.Vob.FightMode == (int)VmGothicEnums.WeaponState.NoWeapon)
                return false;

            var state = npc.Vob.CurrentStateName;
            return state != null && (state.Equals(DaedalusConst.ZsAttack, StringComparison.OrdinalIgnoreCase) ||
                                     state.Equals(DaedalusConst.ZsMmAttack, StringComparison.OrdinalIgnoreCase));
        }

        private static readonly string[] _sleepStates = { "ZS_SLEEP", "ZS_MAGICSLEEP", "ZS_BABE_SLEEP", "ZS_SLEEPER" };
        private static GameStateService _gameStateService;

        /// <summary>
        /// A true human - not a monster or an orc. Like the scripts' C_NpcIsHuman: guild below GIL_SEPERATOR_HUM, the
        /// value the loaded scripts define (GameStateService.GuildSeparatorHuman, read once per VM by BootstrapDomain -
        /// a mod may move it). Before DI is up (EditMode tests) G1's/G2's 16.
        /// </summary>
        public static bool IsHuman(this NpcContainer npc)
        {
            _gameStateService ??= ReflexProjectInstaller.DIContainer?.Resolve<GameStateService>();
            var separator = _gameStateService?.GuildSeparatorHuman ?? (int)VmGothicEnums.Guild.GIL_SEPERATOR_HUM;
            return npc.Instance.Guild < separator;
        }

        /// <summary>
        /// Asleep in bed (ZS_Sleep, G1's ZS_Babe_Sleep/ZS_Sleeper) or by the sleep spell (ZS_MagicSleep).
        /// </summary>
        public static bool IsAsleep(this NpcContainer npc)
        {
            var state = npc?.Vob?.CurrentStateName;
            if (state == null)
                return false;
            foreach (var sleepState in _sleepStates)
            {
                if (state.Equals(sleepState, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Like the engine (OpenGothic DamageCalculator, TouchDamage): the damage of each damage type in the mask
        /// (bit index = DamageType) against the NPC's protection of that type. An immune type (protection below 0) is
        /// left out - isImmune when all of them were.
        /// </summary>
        /// <param name="damageOfType">(damage type, protection >= 0) - the damage of this type after the protection.
        /// </param>
        public static int ApplyProtection(this NpcContainer target, int damageTypeMask,
            Func<int, int, int> damageOfType, out bool isImmune)
        {
            var damage = 0;
            isImmune = true;
            for (var i = 0; i < FightConst.DamageTypeCount; i++)
            {
                if ((damageTypeMask & (1 << i)) == 0)
                    continue;

                var protection = target.Vob.GetProtection(i);
                if (protection < 0)
                    continue;

                damage += damageOfType(i, protection);
                isImmune = false;
            }
            return damage;
        }
    }
}

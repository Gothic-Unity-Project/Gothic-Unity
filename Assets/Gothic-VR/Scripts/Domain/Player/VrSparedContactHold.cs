using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Domain.Player
{
    /// <summary>
    /// "Enemies first" of one weapon attack or one punch (Docs/vr-melee.md, Friendly fire): a contact with the hero's
    /// companion or summon in a fight (FightService.IsFriendInHeroFight - nobody else, never outside a fight) waits
    /// Melee.SparedContactHoldSeconds; an enemy hit by the same attack drops it, and every companion touched after
    /// that. Owned by VrWeaponAttackDomain (one per weapon) and VrFistDomain (one per hand). No allocations: the list
    /// is reused.
    /// </summary>
    public class VrSparedContactHold
    {
        private readonly List<(NpcContainer Target, Vector3 Position, float TouchedAt, bool IsWeak)> _held = new();

        /// <summary>
        /// The attack hit an enemy: friends it touches now are dropped at once.
        /// </summary>
        public bool HasHitEnemy { get; private set; }

        public bool IsEmpty => _held.Count == 0;

        /// <summary>
        /// A friend touched: held, or dropped when the attack already hit an enemy.
        /// </summary>
        public void Hold(NpcContainer friend, Vector3 position, float now, bool isWeak)
        {
            if (HasHitEnemy)
            {
                LogDropped(friend);
                return;
            }
            _held.Add((friend, position, now, isWeak));
        }

        /// <summary>
        /// The attack hit an enemy: the friends held so far are not hit.
        /// </summary>
        public void OnEnemyHit()
        {
            HasHitEnemy = true;
            foreach (var held in _held)
                LogDropped(held.Target);
            _held.Clear();
        }

        /// <summary>
        /// The next friend held since touchedBefore or longer - its hit lands now. float.MaxValue: any (the attack
        /// ends).
        /// </summary>
        public bool TryTakeDue(float touchedBefore, out NpcContainer friend, out Vector3 position, out bool isWeak)
        {
            for (var i = 0; i < _held.Count; i++)
            {
                var held = _held[i];
                if (held.TouchedAt > touchedBefore)
                    continue;

                _held.RemoveAt(i);
                (friend, position, _, isWeak) = held;
                return true;
            }

            friend = null;
            position = default;
            isWeak = false;
            return false;
        }

        /// <summary>
        /// A new attack or punch: nothing held, no enemy hit yet.
        /// </summary>
        public void Clear()
        {
            HasHitEnemy = false;
            _held.Clear();
        }

        private static void LogDropped(NpcContainer friend)
        {
            Logger.LogEditor($"[VrSwing] {friend.Instance?.GetName(NpcNameSlot.Slot0)} not hit - the same attack " +
                             "hit an enemy", LogCat.Fight);
        }
    }
}

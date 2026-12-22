using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Fight
{
    /// <summary>
    /// Friendly fire of the hero's melee hits (weapons, fists, the spell puppet). The engine only hits its focus, a
    /// VR hand hits whatever it touches - the companion next to the drowner too. In a fight a hit on the hero's party
    /// (his companions - escort either way, party members - and his summons) is spared: a bump of 1 damage, no
    /// stumble, nobody reacts. Everybody else (friendly NPCs, guards, monsters), everybody outside a fight, and the
    /// third hit on the same companion within 5 s take a full hit and the scripts react as to any hit.
    /// Arrows and spells aren't asked. Owned by FightService; the rules in FriendlyFireRule,
    /// Docs/adr/2026-12-22-vr-friendly-fire-companions-only.md.
    /// </summary>
    public class FriendlyFireDomain
    {
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly NpcAiService _npcAiService;
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;

        private readonly HitEffectDomain _hitEffectDomain;

        // When the hero's side last traded a hit with an NPC not on it (see RememberFight).
        private float _lastFightHitTime = float.MinValue;
        // The hero's last two hits on each NPC that would be spared: the next one within DeliberateSeconds is the
        // third.
        private readonly Dictionary<NpcContainer, (float Older, float Newer)> _sparedHitTimes = new();
        private readonly List<NpcContainer> _staleHitTimes = new();
        // Entries kept before the old ones are dropped.
        private const int _maxSparedHitTimes = 16;

        public FriendlyFireDomain(HitEffectDomain hitEffectDomain)
        {
            _hitEffectDomain = hitEffectDomain;
        }

        /// <summary>
        /// The hero's companion or summon in a fight: his hit on it is a bump, or - the third within
        /// FriendlyFireDeliberateSeconds - deliberate. VR asks it before a hit to let a swing's enemy go first
        /// (VrSparedContactHold). False for everybody else and outside a fight: no hold, no bump.
        /// </summary>
        public bool IsFriendInFight(NpcContainer target)
        {
            return GetSparedKind(_npcService.GetHeroContainer(), target) != null;
        }

        /// <summary>
        /// The hero's melee hit. A spared one is a bump (true: the hit is done). The third hit on the same NPC within
        /// FriendlyFireDeliberateSeconds is deliberate: false, it hits fully.
        /// </summary>
        public bool TryBump(NpcContainer hero, NpcContainer target, Vector3 position, MeleeStrike strike)
        {
            var kind = GetSparedKind(hero, target);
            if (kind == null)
                return false;

            var now = Time.time;
            var isDeliberate = FriendlyFireRule.IsDeliberate(GetSparedHitTimes(target), now);
            RememberSparedHit(target, now);
            if (isDeliberate)
            {
                Logger.Log($"[FriendlyFire] {FightConst.FriendlyFireDeliberateHits} hits on " +
                           $"{target.Instance.GetName(NpcNameSlot.Slot0)} ({kind}) within " +
                           $"{FightConst.FriendlyFireDeliberateSeconds:F0} s - deliberate, a full hit", LogCat.Fight);
                return false;
            }

            Bump(hero, target, position, strike, kind);
            return true;
        }

        /// <summary>
        /// A hit that wasn't spared (any weapon, arrows and spells too): the hero, his companion or summon traded it
        /// with an NPC not on his side - a fight goes on for FriendlyFireFightMemorySeconds.
        /// </summary>
        public void RememberFight(NpcContainer attacker, NpcContainer target)
        {
            var hero = _npcService.GetHeroContainer();
            if (hero?.Instance == null || attacker?.Instance == null || target?.Instance == null)
                return;

            if (_npcHelperService.IsOnHeroSide(attacker) != _npcHelperService.IsOnHeroSide(target))
                _lastFightHitTime = Time.time;
        }

        /// <summary>
        /// A loaded game or another world: the old fight and hits don't count.
        /// </summary>
        public void Reset()
        {
            _lastFightHitTime = float.MinValue;
            _sparedHitTimes.Clear();
        }

        /// <summary>
        /// Why the hero's hit on target is spared (FriendlyFireRule.Companion, Summon), null if it isn't: not in his
        /// party, fighting him, or no fight goes on. The fight is only looked for around a companion.
        /// </summary>
        private string GetSparedKind(NpcContainer hero, NpcContainer target)
        {
            if (hero?.Instance == null || target?.Instance == null || target == hero || target.Props == null ||
                target.Props.IsDead || !_npcHelperService.IsOnHeroSide(target))
                return null;

            var isFightingHero = IsFightingHero(target, hero);
            return FriendlyFireRule.GetSparedKind(true, target.SummonedBy != null, isFightingHero,
                !isFightingHero && IsFightGoingOn(hero, target));
        }

        /// <summary>
        /// The hero attacks it, or it attacks him: it is hostile to him (the scripts' temporary attitude after his
        /// hits) or attacks him.
        /// </summary>
        private bool IsFightingHero(NpcContainer npc, NpcContainer hero)
        {
            if (_npcAiService.ExtGetAttitude(npc.Instance, hero.Instance) == VmGothicEnums.Attitude.Hostile)
                return true;
            return npc.IsInAttackState() && npc.Props.TargetNpc?.Index == hero.Instance.Index;
        }

        /// <summary>
        /// A fight goes on: the hero's side traded a hit with an NPC not on it in the last
        /// FriendlyFireFightMemorySeconds, the NPC hit fights somebody itself (a guard against a bandit), or an NPC
        /// within FriendlyFireFightRadiusMeters of the hero is in its attack state against the hero's side or for it.
        /// </summary>
        private bool IsFightGoingOn(NpcContainer hero, NpcContainer target)
        {
            if (Time.time - _lastFightHitTime <= FightConst.FriendlyFireFightMemorySeconds)
                return true;
            if (target.IsInAttackState())
                return true;
            if (hero.Go == null)
                return false;

            var heroPosition = hero.Go.transform.position;
            const float radiusSqr = FightConst.FriendlyFireFightRadiusMeters * FightConst.FriendlyFireFightRadiusMeters;
            var awakeNpcs = _npcMeshCullingService.AwakeNpcs;
            for (var i = 0; i < awakeNpcs.Count; i++)
            {
                var npc = awakeNpcs[i];
                if (npc == target || npc.Go == null || !npc.IsInAttackState())
                    continue;
                if ((npc.Go.transform.position - heroPosition).sqrMagnitude > radiusSqr)
                    continue;

                var victim = npc.Props.TargetNpc?.GetUserData();
                if (victim?.Instance == null || victim.IsDown())
                    continue;
                if (_npcHelperService.IsOnHeroSide(npc) != _npcHelperService.IsOnHeroSide(victim))
                    return true;
            }
            return false;
        }

        private (float Older, float Newer) GetSparedHitTimes(NpcContainer target)
        {
            return _sparedHitTimes.TryGetValue(target, out var times) ? times : FriendlyFireRule.NoHits;
        }

        private void RememberSparedHit(NpcContainer target, float now)
        {
            if (!_sparedHitTimes.TryGetValue(target, out var times))
            {
                DropStaleHitTimes(now);
                times = FriendlyFireRule.NoHits;
            }
            _sparedHitTimes[target] = FriendlyFireRule.AddHit(times, now);
        }

        private void DropStaleHitTimes(float now)
        {
            if (_sparedHitTimes.Count < _maxSparedHitTimes)
                return;

            _staleHitTimes.Clear();
            foreach (var entry in _sparedHitTimes)
            {
                if (now - entry.Value.Newer > FightConst.FriendlyFireDeliberateSeconds)
                    _staleHitTimes.Add(entry.Key);
            }
            foreach (var npc in _staleHitTimes)
                _sparedHitTimes.Remove(npc);
        }

        /// <summary>
        /// 1 damage (never the last hit point, none on a knocked out or immortal NPC), the hit sound quieter, no
        /// stumble, no perceptions - the NPC's attack goes on. MeleeHitSpared lets VR vibrate lightly.
        /// </summary>
        private void Bump(NpcContainer hero, NpcContainer target, Vector3 position, MeleeStrike strike, string kind)
        {
            var hitPoints = target.Vob.GetAttribute((int)NpcAttribute.HitPoints);
            var isDamaged = !target.IsKnockedOut() && !target.Instance.IsImmortal() &&
                            hitPoints > FightConst.FriendlyFireBumpDamage;
            if (isDamaged)
            {
                _npcService.SetAttribute(target, NpcAttribute.HitPoints,
                    hitPoints - FightConst.FriendlyFireBumpDamage);
            }

            var heroWeapon = strike.HeroWeapon;
            _hitEffectDomain.PlayWeaponHit(hero, target, heroWeapon, heroWeapon != null ? position : null,
                FightConst.FriendlyFireBumpVolume);
            GlobalEventDispatcher.MeleeHitSpared.Invoke(hero, target, new MeleeHit(strike, position, false));

            Logger.Log($"[FriendlyFire] The hero's hit on {target.Instance.GetName(NpcNameSlot.Slot0)} ({kind}, in a " +
                       $"fight) is spared - a bump, {(isDamaged ? FightConst.FriendlyFireBumpDamage : 0)} damage",
                LogCat.Fight);
        }
    }
}

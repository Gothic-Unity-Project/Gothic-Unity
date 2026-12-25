using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Culling;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// How the hero cuts an NPC's move short, owned by FightService. Both drop the NPC's queued combo swings:
    /// - His swing (the prehit): NPCs fighting him stop a wait, strafe or a swing before its hit frame, so their
    ///   next AI_Attack can parry or jump back.
    /// - His hit (OpenGothic Npc::takeDamage: an interruptable body state ends with visual.interrupt() before the
    ///   stumble): the NPC's move ends before its hit lands, and its next fight move waits for the stumble. Not on
    ///   a mob, not for NPCs the scripts make uninterruptable (bodystate_interruptable_override), and a running
    ///   parry or jump back (BS_PARADE) goes on. NPC hits on NPCs don't interrupt: two bandits taking turns kept
    ///   Cavalorn from ever landing one.
    /// </summary>
    public class HeroInterruptDomain
    {
        [Inject] private readonly NpcMeshCullingService _npcMeshCullingService;

        // Models whose missing stumble animation was logged once.
        private readonly HashSet<string> _modelsWithoutStumble = new();

        /// <summary>
        /// The hero swung (HeroMeleeSwing): the awake NPCs fighting him within his reach cut their move short.
        /// </summary>
        public void OnHeroSwing(NpcContainer hero)
        {
            foreach (var npc in _npcMeshCullingService.AwakeNpcs)
            {
                if (npc == hero || npc?.Go == null || npc.Props == null || npc.IsDown())
                    continue;
                var enemy = npc.Props.EnemyNpc ?? npc.Props.TargetNpc;
                if (enemy == null || enemy.Index != hero.Instance.Index ||
                    Vector3.Distance(npc.Go.transform.position, hero.Go.transform.position) >
                    FightConst.HeroPrehitRangeMeters)
                    continue;

                // An NPC in its own attack (combos of the tougher ones) never
                // looked at the hero's swings - its queued combo swings go, a swing before its hit frame stops.
                var queuedSwings = npc.Props.AnimationQueue.Count;
                var isOnlySwingsQueued = queuedSwings > 0 && npc.Props.AreAllQueued(i => i is AttackPlayAni);
                if (queuedSwings > 0 && !isOnlySwingsQueued)
                    continue;

                var interrupted = npc.Props.CurrentAction switch
                {
                    Wait wait => Interrupt(wait),
                    AttackPlayAni { Move: FightAiMove.Strafe } strafe => strafe.TryInterruptStrafe(),
                    AttackPlayAni attack => attack.TryInterruptSwing() | isOnlySwingsQueued,
                    _ => false
                };
                if (!interrupted)
                    continue;

                DropQueuedSwings(npc);
                Logger.Log($"[Prehit] {npc.Instance.GetName(NpcNameSlot.Slot0)}: " +
                           $"{npc.Props.CurrentAction?.GetType().Name} cut short by the hero's swing " +
                           $"({queuedSwings} queued swing(s) dropped)", LogCat.Fight);
            }

            static bool Interrupt(Wait wait)
            {
                wait.Interrupt();
                return true;
            }
        }

        /// <summary>
        /// The hero's hit hurt the NPC, its stumble (stumbleSeconds, 0 without one) plays: the move ends, the next
        /// one waits for the stumble (NpcProperties.IsStumbling).
        /// </summary>
        public void OnHeroHit(NpcContainer target, float stumbleSeconds)
        {
            if (target.Instance.BodyStateInterruptableOverride != 0 || target.IsUsingMob())
                return;

            // A parry or jump back goes on (BS_PARADE isn't interruptable), its next move isn't delayed either.
            var attack = target.Props.CurrentAction as AttackPlayAni;
            if (attack is { Move: FightAiMove.Parry or FightAiMove.JumpBack, IsInterrupted: false } &&
                !attack.IsFinished())
                return;
            // A move that just ended (not replaced yet) or swims isn't interrupted - the stumble still delays the next.
            var isInterrupted = attack != null && attack.TryInterruptByHit();

            if (stumbleSeconds <= 0f && _modelsWithoutStumble.Add(target.Props.MdsNameBase ?? ""))
                Logger.LogWarning($"[FightService.OnHit] {target.Props.MdsNameBase} has no stumble animation - " +
                                  "a hit interrupts but doesn't delay the next move", LogCat.Fight);
            // A later hit with a shorter stumble doesn't cut the running one short.
            target.Props.HitStumbleUntil = Mathf.Max(target.Props.HitStumbleUntil, Time.time + stumbleSeconds);
            if (!isInterrupted)
                return;

            DropQueuedSwings(target);
            Logger.Log($"[FightService.OnHit] {target.Instance.GetName(NpcNameSlot.Slot0)}'s {attack.Move} is " +
                       $"interrupted by the hero's hit (stumbles {stumbleSeconds:F2} s)", LogCat.Fight);
        }

        /// <summary>
        /// The queued combo swings go with the move - only when nothing else is queued.
        /// </summary>
        private static void DropQueuedSwings(NpcContainer npc)
        {
            if (npc.Props.AnimationQueue.Count > 0 && npc.Props.AreAllQueued(i => i is AttackPlayAni))
                npc.Props.AnimationQueue.Clear();
        }
    }
}

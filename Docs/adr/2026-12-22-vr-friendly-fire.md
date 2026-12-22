# ADR: VR friendly fire

- Date: 2026-12-22
- Technical details: Docs/vr-melee.md

## Context

In the original game the hero aims at one NPC (the focus) and his attack only hits that one. A companion standing next to the drowner never gets the blow. In VR there is no focus: the sword or the fist hits whatever it touches, so fighting next to a companion (Lares leading the hero in Gothic 2, Jorn in The Chronicles Of Myrtana, a Gothic 2 mod) the companion takes the hero's blows, gets knocked over and can end up fighting the hero. A highlight or a target lock would fix it, but it makes no sense in VR: the player swings at what he sees.

The original scripts already forgive a lot: in a fight a friend or a party member hit by the hero doesn't turn on him (Gothic 1: friends ignore the hero's hits, Gothic 2: B_AssessDamage returns for them in the fight state). Outside a fight they ask "What are you doing?" and attack on the second hit.

## Decisions

1. **One swing hits enemies first.** When one swing or punch touches a friend (see 2) and an enemy, only the enemy is hit. The friend's contact waits for about 0.15 s or until the swing ends; if the same swing hits an enemy meanwhile, the friend is not hit at all. Weapons and fists alike; the transformed hero's monster attack picks the enemy before the friend. Not chosen: a highlight or target lock (no focus in VR), hitting only the first NPC touched (the companion is often closer).
2. **In a fight, a hit on a friend is only a bump.** Friends are the hero's companions (guides and followers, party members), his summons, and any NPC friendly to him (the scripts' friendly attitude or friend type) - but not one that is hostile to him or attacks him. A bump does exactly 1 damage (never the last hit point), the friend doesn't stumble, his own attack goes on, nobody around reacts, and the hero feels and hears it lightly (a quiet hit sound, a light vibration). This covers weapons, fists and the transformed hero's monster attacks. Not chosen: no damage at all (a blow should still be felt in the world), letting the scripts decide every hit (the stumble alone breaks the companion's attack and the fight).
3. **Hitting a friend on purpose still counts.** Outside a fight every hit is a full hit and the original scripts react as always. In a fight the third hit on the same friend within 5 seconds is deliberate: from then on the hits are full, and the scripts decide (usually they forgive a friend in a fight, as in the original).
4. **A fight is going on when** the hero, a companion or a summon traded a hit with someone who is not on his side and not friendly to him in the last 10 seconds, or an NPC within 15 m of the hero is attacking the hero's side (or a companion is attacking someone), or the friend that was hit is fighting somebody himself (a guard against a bandit). Not chosen: "the hero has a weapon drawn" alone (in VR he swings it at a training dummy or a friend), the fight music (it follows only who attacks the hero, not his companions).
5. **Arrows and spells don't change.** They are aimed at one target already.
6. **The scripts' monster party flag keeps steering summons; human companions react through their own scripts.** Whether an NPC is on the hero's side is one rule now (companions, party members, summons), also for bystanders who lost sight of the hero. Only summons are sent into the monster attack state by the engine; a human companion is never put into it, it would end his escort. Not chosen: sending human companions into the monster attack state too.
7. **Always on, no switch.** It is what the original game's focus does.

## Consequences

- Companions survive a fight next to the hero, and a stray swing doesn't make a guard or a guide an enemy.
- A friend can still be hurt a little and beaten on purpose.
- The "fight" rule is ours, not the engine's (the engine needs none, it has the focus). The values (10 s, 15 m, 3 hits in 5 s, 0.15 s) may need tuning in play.
- Nothing is saved: the remembered fight and hit counts last seconds and are dropped when a game is loaded.

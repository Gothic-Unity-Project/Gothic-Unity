# ADR: VR friendly fire spares only the hero's party

- Date: 2026-12-22
- Replaces: decisions 1, 2 and 4 of [VR friendly fire](2026-12-22-vr-friendly-fire.md) (who counts as a friend, whom one swing holds back, what starts a fight)
- Technical details: Docs/vr-melee.md, "Friendly fire"

## Context

The first version spared everybody friendly to the hero while a fight went on: companions, summons, but also any NPC with a friendly attitude, guards and the scripts' friends. In the first play test that felt wrong. Hitting Fabio on the ship (The Chronicles Of Myrtana, a Gothic 2 mod) outside any fight took many swings, and the rats on the ship seemed delayed too. The session's log shows that friendly fire did not take a single one of those hits (no spared hit, no held punch) - the punches that missed never reached the fight at all. Still, the rule itself was too broad: a friendly bystander near a fight would have been spared, and every friendly NPC was a candidate for the hold of a swing. The player expects one thing: the people fighting on his side are protected, nobody else.

## Decisions

1. **Only the hero's party is spared, and only in a fight.** The party is whoever travels with him: an NPC that leads him or follows him (escort either way), a party member, and his summons. Friendly NPCs, guards, the scripts' friends and all monsters take a full hit at once, in a fight too. Not chosen: keeping friendly NPCs (a bystander is not on the hero's side; hitting him should start what it starts in the original game).
2. **One swing holds back only party members.** "Enemies first" waits only when the swing touches a companion or a summon in a fight. Any other contact, and every contact outside a fight, is a hit right away.
3. **A fight is going on when** the hero, a companion or a summon traded a hit with anyone outside the party in the last 10 seconds, or an NPC within 15 m of the hero attacks the party (or a companion attacks someone), or the companion hit is fighting somebody himself. A hit traded with a friendly NPC counts too now: it starts a fight in the original game as well.
4. **The bump and the deliberate third hit stay for the party.** A companion or summon in a fight takes a bump of 1 damage; the third hit on the same one within 5 seconds is a full hit.
5. **A Gothic 1 human opening a door is no summon.** The scripts' "summoned monster" mark sits in the same slot as a human's "opening a door" mark; it is only read on monsters now, as the scripts themselves do.

## Consequences

- A friendly NPC, a guard or a rat reacts to the first hit, as in the original game.
- A companion in a fight is still protected against stray swings, a deliberate beating still counts.
- Punches that touch an NPC too slowly are logged in builds now, so the next "I swung but nothing happened" can be read from the session log.
- Nothing is saved, as before.

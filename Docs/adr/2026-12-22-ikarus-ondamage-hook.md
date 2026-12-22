# ADR: A mod's damage hooks run on every hit

- Date: 2026-12-22
- Technical details: Docs/npc-ai.md (A mod's OnDamage hooks)

## Context

Script mods built on Ikarus and LeGo can hook functions of Gothic's engine: the engine calls a script function of the mod when it gets there. The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) hooks the place where an NPC takes a hit, once before the damage is taken and once after. About 150 of its features live there: bosses that switch their fighting style when hit, weapon combos and buffs against certain monsters, spell and amulet bonuses, life steal, quest bosses like Big Ben's special attack, quest NPCs that may only be knocked out by magic.
Gothic-Unity has no engine code to hook. The mod's hooks were registered and never ran, so all of these features were missing. The hook functions read the engine's registers and its damage description from memory, which we don't have either.

## Decisions

1. **Every hit (melee, spell, arrow) runs the mod's hooks of these two places: the first before the damage is taken, the second after it.** Not chosen: rewriting the Chronicles' features in C# one by one (hundreds of rules copied from one mod, every other mod hooking the same place would still get nothing).
2. **The hooks get what the engine would give them: the victim, the attacker and the hit's description (weapon or spell, the damage of each damage type), in the script memory we already emulate for Ikarus.** What they change in it counts: more damage of a type goes into the hit, "this hit doesn't kill" knocks a human or the hero out instead. Not chosen: running the hooks without the hit's data (they all read it first).
3. **What a hook writes into an NPC (hit points, protection) is taken over by the game,** like the engine, which keeps an NPC's values in one place. Only the values the hook changed.
4. **Engine NPC fields a script reads that are also the scripts' own NPC fields (attributes, protection, ...) read the NPC.** The other engine fields still read nothing. Not chosen: faking the engine's whole NPC object.
5. **Animations the scripts ask about are our animations; the VR hero, who has no animated body, "plays" his attack while his melee swing lasts.** The Chronicles' weapon combo grows while the player keeps swinging and breaks after a pause. Not chosen: the hero never attacking (no combo at all).
6. **An NPC fights with the fighting style its scripts gave it last,** not the one it started with - the Chronicles' bosses change it when hit.
7. **Always on wherever the hooks are registered,** no extra switch: without such a mod nothing changes. Hardcore features of the Chronicles aren't looked at: the mode is off in our port.

## Consequences

- The Chronicles' features from these hooks work as far as their scripts only need the hit, the NPCs and animations: boss tactic changes, weapon and spell buffs, life steal, minimal damage, knock-out-only quest NPCs, Big Ben's special attack (the hero has no fall animation in VR, the earthquake plays).
- Still missing where a feature needs engine parts we don't emulate: anything working through engine calls of the mod (turn speed, effects added to the NPC model, the engine's knockout call), the engine's "total damage" value, fall damage and finishing moves (they don't run the hooks), hooks of other engine places.
- Each hit runs the mod's hook scripts (hundreds of checks in the Chronicles): a cost per hit, to be measured on Quest.
- Nothing new to save: the hooks keep their state in script variables, which are saved anyway.

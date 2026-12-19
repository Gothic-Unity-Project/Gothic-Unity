# ADR: VR melee - hit sound and hit-stop, block where the hero looks, weapon weight by its requirement

- Date: 2026-12-05
- Replaces: decision 1 of [VR melee - block by weapon contact, fists, stab finish](2026-11-02-vr-melee.md)
- Technical details: Docs/vr-melee.md

## Context

After the swing rework (every swing is an attack, then the weapon recovers) hits felt light: the blade passed through bodies without a sound of its own and without resistance, every weapon moved like a stick, and the block needed the NPC's weapon to touch the held one exactly - hard to read in the headset. Gothic plays a hit sound by weapon and armor material, its parry covers what is in front of the hero, and a hero too weak for a weapon can't use it.

## Decisions

1. **A landed melee hit plays the original game's hit sound and particles** - the weapon's material against the target's armor (metal or wood armor, everything else is flesh), a fist or a monster's jaws without a weapon. Like the original engine this is for every melee hit, NPCs hitting each other too.
2. **The hero's blade stops for a moment where it hit (hit-stop), then goes back into the hand** - a little longer for a full hit than for a weak one. No knockback: the NPCs have Gothic's hurt animations for that.
3. **The block covers what the hero looks at.** Both hands on the weapon and both triggers held, as before; a hit is blocked when its attacker is within 60 degrees of where the hero's head looks, and hits from the sides and behind land. It replaces the block by weapon contact: the touch was hard to make on purpose and hard to see.
4. **A weapon is as heavy as its requirement is for the hero.** Gothic gives weapons no weight, but a strength or dexterity requirement: a hero who meets it can wield the weapon, so it follows his hand, and only a very fast swing lags a little. Below the requirement his hand has the share of it he has of what holding the weapon level takes (half the strength: half of that, at least about a third), so the weapon sinks, is lifted slowly and swings on. Rapiers and other dexterity weapons go by dexterity; a weapon without a strength or dexterity requirement (orc staffs, mage staffs, mods) counts as met. The weapon's model only decides where its weight sits: a sword is balanced at the hilt, an axe pulls at its head and lags a bit more. Both hands hold five times as much - a weapon too heavy for one hand can still be handled, but its hits stay at 1 damage as in the original game. A two-handed weapon in only one hand gets less than half of that hand's hold: it is made for both, and without it one wrist turned it more easily than two hands that have to move together. Not chosen: a weight from the model's size and material - a late sword needing 140 strength felt like an early one, and the heaviest axe lagged even for a hero strong enough for it. Not chosen: the whole weapon trailing behind the hand - a playtest showed it feels like being under water, not heavy.
5. **The hand shows the weight only a little**, a few centimeters and degrees. It is feedback; a hand that doesn't go where the player puts it is in the way.
6. **The player switches each of these on or off** in the Immersion menu: the hit-stop, the weapon weight and the block's direction (off: a block covers every side), next to the weak hasty swing. All are on by default. Not chosen: keeping the old combo rhythm as a second fighting system to pick from - two systems to balance and test.
7. **No minimum hand path for a swing.** The swing thresholds already ask for a blade path; an extra rule wasn't needed.
8. **Items sound when they hit the world**, like in the original game: the item's material against the surface, louder the harder it hits. A dropped sword, a potion, and a held blade against a wall; objects of the world (barrels, tables) sound like wood, as for footsteps. Not chosen: touching the wall without a sound, which made the blade feel like it isn't there.

## Consequences

- Fights sound like Gothic's and a hit can be felt in the blade, not only in the vibration.
- A block can be held by looking at the attacker; NPCs circling to the side or behind get through.
- A weapon's requirement now also decides how it handles, besides its damage: meeting it makes the weapon follow, both hands make a too heavy one manageable.
- Just below the requirement the weapon already sags; once the hero meets it, it follows at once (a step, not a gradual change).
- Three new options in Gothic.ini `[GOTHIC_VR_IMMERSION]` (`hitStop`, `weaponWeight`, `directionalBlock`), nothing new in save games. The values (hit-stop seconds, block angle, how strong the hand is) are fixed for now and can move to Marvin if they need tuning.

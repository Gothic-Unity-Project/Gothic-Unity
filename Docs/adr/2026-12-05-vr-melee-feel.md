# ADR: VR melee - hit sound and hit-stop, block where the hero looks, weapon weight by strength

- Date: 2026-12-05
- Replaces: decision 1 of [VR melee - block by weapon contact, fists, stab finish](2026-11-02-vr-melee.md)
- Technical details: Docs/vr-melee.md

## Context

After the swing rework (every swing is an attack, then the weapon recovers) hits felt light: the blade passed through bodies without a sound of its own and without resistance, every weapon moved like a stick, and the block needed the NPC's weapon to touch the held one exactly - hard to read in the headset. Gothic plays a hit sound by weapon and armor material, its parry covers what is in front of the hero, and a hero too weak for a weapon can't use it.

## Decisions

1. **A landed melee hit plays the original game's hit sound and particles** - the weapon's material against the target's armor (metal or wood armor, everything else is flesh), a fist or a monster's jaws without a weapon. Like the original engine this is for every melee hit, NPCs hitting each other too.
2. **The hero's blade stops for a moment where it hit (hit-stop), then goes back into the hand** - a little longer for a full hit than for a weak one. No knockback: the NPCs have Gothic's hurt animations for that.
3. **The block covers what the hero looks at.** Both hands on the weapon and both triggers held, as before; a hit is blocked when its attacker is within 60 degrees of where the hero's head looks, and hits from the sides and behind land. It replaces the block by weapon contact: the touch was hard to make on purpose and hard to see.
4. **A weapon has its real weight in the hand.** The grip stays in the hand; the weapon's mass and where it sits come from its model, so a sword is balanced at the hilt and an axe pulls at its head. The hero's strength is how hard his hand can hold against gravity and momentum, both hands hold five times as much. A two-handed weapon in only one hand gets less than half of that hand's strength: it is made for both, and without it one wrist turned it more easily than two hands that have to move together. A weapon he is strong enough for simply follows; a too heavy one sinks, is lifted slowly and swings on. Not chosen: the whole weapon trailing behind the hand - a playtest showed it feels like being under water, not heavy.
5. **The hand shows the weight only a little**, a few centimeters and degrees. It is feedback; a hand that doesn't go where the player puts it is in the way.
6. **The player switches each of these on or off** in the Immersion menu: the hit-stop, the weapon weight and the block's direction (off: a block covers every side), next to the weak hasty swing. All are on by default. Not chosen: keeping the old combo rhythm as a second fighting system to pick from - two systems to balance and test.
7. **No minimum hand path for a swing.** The swing thresholds already ask for a blade path; an extra rule wasn't needed.
8. **Items sound when they hit the world**, like in the original game: the item's material against the surface, louder the harder it hits. A dropped sword, a potion, and a held blade against a wall; objects of the world (barrels, tables) sound like wood, as for footsteps. Not chosen: touching the wall without a sound, which made the blade feel like it isn't there.

## Consequences

- Fights sound like Gothic's and a hit can be felt in the blade, not only in the vibration.
- A block can be held by looking at the attacker; NPCs circling to the side or behind get through.
- Strength now also makes heavy weapons easier to handle, besides damage.
- Three new options in Gothic.ini `[GOTHIC_VR_IMMERSION]` (`hitStop`, `weaponWeight`, `directionalBlock`), nothing new in save games. The values (hit-stop seconds, block angle, how strong the hand is) are fixed for now and can move to Marvin if they need tuning.

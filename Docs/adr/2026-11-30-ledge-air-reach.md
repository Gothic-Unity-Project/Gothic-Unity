# ADR: Grabbing a ledge in a jump

- Date: 2026-11-30
- Technical details: Docs/ledge-climbing.md

## Context

In the play test, grabbing a ledge while jumping straight up below it was very hard: the hand had to touch the edge within a few centimetres during the short moment at the top of the jump. In the original game the hero holds the action key at a wall, the engine picks the ledge he will jump to and he climbs it. The original game also never lets the hero catch a ledge while he falls: walking off an edge or a jump that turned into a fall ends on the ground.

## Decisions

1. **In a jump the hands reach a ledge from about 60 cm away instead of about 20 cm.** Hands up while jumping below a ledge is enough: the edge glows (with the glow hint) and the hand half closes and vibrates as soon as it could grip. Not chosen: a key that picks the ledge for you like in Gothic, because in VR the hands already say where you want to go.
2. **Gripping from there pulls you up until the hand is on the edge, then climbing is the same as always.** You pull yourself up or fade onto the top exactly like after a normal grab. Not chosen: hanging where the hand gripped, half a metre below the edge, which would need a much longer pull than an arm can do.
3. **The larger reach lasts only for the hero's own jump and a fifth of a second after its landing.** So a grip at the top of a jump that lands a moment too early still works. On the ground nothing changes.
4. **While falling no ledge can be grabbed, like in Gothic.** A fall is walking off an edge, or a jump that took you clearly below where you jumped off. A new Immersion option ("grab while falling", off by default) allows it again, with the normal short reach - catching a ledge while falling is a VR habit some players like, but not the original game. Not chosen: the larger jump reach while falling as well, which would make every fall past a ledge end on it.
5. **Ladders stay as they are.**

## Consequences

- Grabbing in a jump moves you up to 60 cm at once, which feels like a short pull. Players who get motion sick can use the comfort climb, which fades anyway.
- If the second hand grips in the same moment as the first, only the first one is pulled onto its edge; the second holds where it gripped.
- Nothing new is saved.
- The new option needs its texts (label, choices, description) in the localization tables.

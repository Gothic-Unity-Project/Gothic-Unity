# ADR: VR spell throw - the controller's swing, and what happens when the headset loses it

- Date: 2026-12-19
- Replaces: decision 3 of [VR magic - runes held in both hands, thrown spells, transformations](2026-11-03-vr-magic.md)
- Technical details: Docs/vr-magic.md

## Context

A projectile spell is charged in one hand and thrown with a swing. The swing was read from the hand the player sees. That hand can stand still although the player's real one moves: something holds it back, or the headset loses the controller, e.g. far behind the head. In a playtest a fireball then fell at the hero's feet after a real swing.

## Decisions

1. **Projectile spells are thrown** (Immersion option "Thrown spells", on by default): charge in one hand, swing and let go. The swing gives direction and speed. A weak throw arcs down, and only a real throw homes in. Unchanged. Not chosen: always flying where the hero looks, which needs no hand movement at all.
2. **The swing is the one of the player's real hand**, not of the hand he sees. Walking or turning doesn't add to it.
3. **If the headset lost the controller in the last moment, the spell flies where the hero looks, at full speed.** There is no swing to read then, and the player did swing: a spell that drops or goes off in a wrong direction is worse than one that is thrown a little too well. Not chosen: the last swing seen before, because that is the hand going back.

## Consequences

- A throw from far behind the head arrives.
- Letting go of a charged spell while the hand is out of the headset's view is always a full throw, also when the player only wanted to drop it.
- The log names lost controllers. If that happens often, the fallback needs another look.

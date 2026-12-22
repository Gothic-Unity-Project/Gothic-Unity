# ADR: A missed telekinesis pull uses nothing up

- Date: 2026-12-22
- Technical details: Docs/vr-magic.md

## Context

Telekinesis in VR takes two trigger presses: the first one readies the spell and lengthens the hand's reach, the second one pulls the item the hand points at. A second press while the hand pointed at nothing (by accident into the ground) still ended the spell: nothing came, and the rune had to be put away and taken again. In Gothic the spell needs an item in focus: without one nothing is cast. This applies to Gothic 1, Gothic 2 and mods alike.

## Decisions

1. **The spell is used up only when the pull of an item starts.** A press with nothing in reach of the hand does nothing: the spell stays ready, with its longer reach, its sound and the faint item names, and the next press tries again. This is the user's rule and matches Gothic, where the spell has no effect without a target. Not chosen: ending the spell on every second press, which punished a slip of the hand.

## Consequences

- A miss gives no feedback beyond the item names still showing; the log notes it. A press while the free hand already holds something is a miss too.
- Telekinesis still costs no mana and uses no scroll in VR (a known gap of the VR magic record), so a miss and a pull differ only in whether the spell ends.
- Nothing is saved: the ready spell is a state of the held rune.

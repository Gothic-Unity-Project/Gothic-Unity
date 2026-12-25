# ADR: Weapons on the VR hero body

- Date: 2026-12-22
- Technical details: Docs/vr-melee.md ("Weapons on the hero body")

## Context

NPCs carry their weapons on the body: a one-handed weapon at the belt, a two-handed one, a bow or a crossbow on the back. In VR the hero's equipped weapons only existed in the backpack, in the favorites ring or in a hand, so looking down showed an empty belt.

## Decisions

1. **The equipped melee weapon and bow/crossbow hang on the hero's VR body at Gothic's own places,** the same as NPCs: one-handed at the belt, two-handed, bow and crossbow on the back. Runes and scrolls show nothing. Not chosen: our own positions - the original slots fit every armor and mod body.
2. **A weapon leaves the body while its real item is in a hand or a holster,** and comes back when it's in the backpack again. Drawing it from the favorites ring or grabbing it from the backpack takes it off the body; the hip holsters already show their item themselves.
3. **Visual only for now.** Grabbing a weapon from the back or the belt isn't possible yet; the favorites ring and the holsters are the quick ways to draw. Not chosen: new sockets on the back - a bigger change of the rig for a first step.
4. **Too close to the eyes a weapon only casts its shadow,** like the hero's own head: a two-handed hilt or a bow end over the shoulder never fills the view.

## Consequences

- Nothing is saved: the loaded equipment and holsters put the weapons back after loading.
- It only exists with the VR hero body on.
- An item in a hip holster can overlap a one-handed weapon at the belt.

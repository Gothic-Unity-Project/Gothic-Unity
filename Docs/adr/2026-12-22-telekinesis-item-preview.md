# ADR: Telekinesis shows the names of items around

- Date: 2026-12-22
- Technical details: Docs/vr-magic.md

## Context

With telekinesis drawn, the hand reaches items far away, but only the one item the hand points at shows its name. Finding a small item across a room meant sweeping the hand around. Players know a trick from the original games (The Chronicles of Myrtana even has a quest about it): with telekinesis drawn you "see items better from afar". This applies to Gothic 1, Gothic 2 and mods alike.

## Decisions

1. **While telekinesis is drawn, the names of the nearest items in view show, not only the hovered one.** It helps find items and matches the trick players know. Not chosen: a brighter item or an outline for them, which would look like a hover.
2. **The preview shows the name only, smaller and fainter than a hover, and the item does not get brighter.** The player must tell "seen from afar" from "the hand points at it". Not chosen: the same look as a hover, which hides which item a pull would take.
3. **Pulling is unchanged: the hand still has to point at the item.** The preview only shows; a pull takes exactly the item that is fully highlighted. Not chosen: pulling a previewed item, which would make the spell aim itself.
4. **The preview is limited: items within 15 m in front of the eyes, at most 8 names, nearest first, none behind walls, updated four times a second.** It must not cost frames on standalone headsets, and a wall of names would be unreadable. Not chosen: every item in the spell's reach, every frame.
5. **It is on from the moment the spell is drawn until the item is pulled, the hero can't cast (knocked out, circle too high) or the rune is put away.** "Drawing" the spell is what the trick is about, before the first trigger press.

## Consequences

- Nothing is saved: the preview is a view only and starts fresh with the next drawn spell.
- Radius, names, rate, view angle and the name's look are code constants, tuned by feel; not yet tried in the headset.
- Items only: NPCs, chests and doors get no preview.

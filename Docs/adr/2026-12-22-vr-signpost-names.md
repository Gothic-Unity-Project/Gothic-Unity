# ADR: VR signposts show their name on hover

- Date: 2026-12-22
- Technical details: Docs/mobs.md (Plain mobs with a name)

## Context

Gothic 2 has wooden signposts along its roads, and shop signs and graves in and around Khorinis. In the original, looking at one shows its name in the focus, e.g. "Do Khorinis" or "Do gospody". The Chronicles Of Myrtana (a Gothic 2 mod) has many more: road signs ("Do miasta"), the gate signs of Silbach, tavern and shop signs, warning signs. In our VR game they were plain scenery: the hand couldn't point at them and nothing showed their name.

In the world data they are plain mobs: objects that can't be used, with a focus name that points to a text of the scripts. Gothic 2's main world has 112 of them, all named; The Chronicles Of Myrtana's main world 220, 194 named. Gothic 1 has none.

## Decisions

1. **A plain mob with a non-empty name shows it when a hand hovers it, near or far, with the same label and brightening as the other mobs.** That is the original's focus in VR. Not chosen: only signposts (by their look) - shop signs and graves have names for the same reason, and mods use their own models.
2. **Hover only: it can't be grabbed or used.** Nothing in the original happens with them either; a grip on a sign grabs nothing.
3. **A sign without collision of its own gets an invisible hover box that nothing bumps into.** Most of The Chronicles Of Myrtana's signs don't collide in the original, so the hand had nothing to point at. Not chosen: making them solid - NPCs and the player would bump into signs that are walk-through in the original.
4. **Invisible named mobs (hidden in the world data, e.g. Gothic 2's teleport platforms) show nothing.** There is nothing to point at.
5. **Only named ones cost anything, and only when the player first comes near them.** Unnamed plain mobs stay plain scenery. The world load logs how many named ones the world has.
6. **The setting that turns hover names off turns this off too.**
7. **The setup is added when the sign is built, not by a VR prefab for plain mobs.** Such a prefab (and a dedicated collision layer for hover boxes) can only be made in the Unity Editor; it can replace this later without changing what the player sees.

## Consequences

- Nothing is saved: the signs are built again after a load.
- The hover box reuses the collision layer of items in slots, which collides with nothing and which both hand rays see. A dedicated layer would be cleaner.
- The Chronicles Of Myrtana's quest targets ("Strzel w cel") are plain mobs with a name and a placeholder model (NOTHING.3DS); they only get a label if that model is built at all.

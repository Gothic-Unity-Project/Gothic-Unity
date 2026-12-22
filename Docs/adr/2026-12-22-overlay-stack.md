# ADR: NPC animation overlays stack like in the engine

- Date: 2026-12-22
- Technical details: Docs/npc-ai.md > Overlays: which MDS plays an animation, Docs/save-game.md

## Context

Gothic gives a model extra animation sets on top of its own: a walk style (relaxed, tired, arrogant), a mod's fighting style (in The Chronicles of Myrtana Cortez, Big Ben, Volker and the farm bandits fight their own way), a "can't stumble" set for bounty bosses, a set that takes the fists away. The scripts add and remove them at any time, and the engine keeps all of them: an animation comes from the newest set that has it, older sets fill the gaps. The fight talents (one-handed, two-handed, bow, crossbow, each on two levels) are such sets too, put on when the script sets the talent. A set can also switch an animation off for the sets below it.

Our port kept only one set per NPC: drawing a weapon replaced it with the fight talent's set, and a newer set replaced an older one. Mod fighting styles were lost as soon as the NPC drew, a later walk style removed a boss's "can't stumble", and switched-off animations still played.

## Decisions

1. **Every NPC keeps a list of sets, newest wins, like the engine and OpenGothic.** Applying a set again moves it to the top, it's never there twice; removing it brings the older ones back. Not chosen: keeping one set plus special cases for weapons, which is what lost the mod styles.
2. **The fight talents' sets are entries of the same list, set with the talent, not with drawing a weapon.** A new level replaces the old level's set and goes on top; the same level again keeps its place. So a style the scripts apply after the talents wins over them, as in the original. Models without such a set (monsters) get none. Not chosen: putting the talent set on top when drawing, which hides every style.
3. **A set that switches an animation off hides it from the older sets and the model's own: the model doesn't have it then.**
4. **Which set plays an animation is remembered per NPC until its sets change.** The question is asked many times per frame, the answer costs one lookup. Not chosen: walking the list every time (Quest 2).
5. **The whole list is saved, oldest first, in the slot the original save format has for it.** Loading replaces what the NPC's constructor set with it. A talent set the saved talent needs but the save lacks (saves from before this change) is added below all others.

## Consequences

- Mod fighting styles stay when the NPC draws its weapon; walk styles and special sets add up instead of replacing each other, in all games.
- The VR hero body uses the hero's list too.
- Saves of this version also store the talent sets. An older build loading them uses only the newest set, which can be a talent's: the NPC's walk style is gone there until the scripts apply it again.
- Still open: the acrobatics talent's set is not applied, and a timed set on an NPC (not the hero) never ends.

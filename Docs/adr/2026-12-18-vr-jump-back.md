# ADR: VR jump back in a fight

- Date: 2026-12-18
- Technical details: Docs/vr-melee.md

## Context

In Gothic the hero can jump back in a fight: a short hop backwards that is a defence for its whole length - melee hits from the front miss, arrows and spells still hit. Fists, one-handed and two-handed weapons each have their own jump back, with their own distance and speed. In VR the hero had no way to dodge: stepping back with the stick is too slow to get out of a swing.

## Decisions

1. **In a fight, the jump button with the move stick pulled straight back is a jump back instead of a jump.** It uses buttons the player already knows for moving and jumping. Only straight back (within 30 degrees): a push to the side stays a normal jump, so sideways jumps still work for players who want them. Out of a fight (no weapon and no fists raised) it stays a normal jump backwards, e.g. over a gap. Not chosen: a separate button (none left free on the controllers), or a dodge in every direction.
2. **The hero slides back along the ground, he doesn't hop.** A hop moves the camera up and down, which is uncomfortable in VR. The slide is fast at first and slows down to a stop.
3. **Distance and duration come from the hero's own jump back animation of his fight mode.** Fists, one-handed and two-handed weapons dodge as far and as long as in Gothic, and a mod that changes the animations changes the dodge too. Not chosen: one fixed distance for all.
4. **Like the original, the whole jump back protects from melee hits within 90 degrees of where he looked when he jumped.** Arrows and spells still hit. Animals' bites are dodged too, like in the original.
5. **No switch in the Immersion menu.** It's Gothic's own move and only happens on purpose (stick back and jump in a fight).
6. **After a jump back there is a short pause (half a second) before the next one.** Jump backs one after another would be a fast, always protected run backwards, which the original doesn't allow. During the pause, the stick back and jump does nothing, also no normal jump. Not chosen: chaining without a pause.
7. **The jump back stops early, and with it its protection, when the hero can't move (dialog, cutscene), climbs, is teleported or leaves the ground.** He doesn't slide off a ledge or on through a dialog. At a sharp edge he can still slide a little past it before he notices.
8. **The hero and the NPCs pick their jump back by the same rule.** Fists, one-handed and two-handed weapons use their own, everything else the plain jump back. As a result NPC archers and mages that jump back in a fight now really jump (their own version never existed, so they stood still). An NPC the scripts make dodge without a weapon keeps the plain jump back; an NPC fighting without a weapon uses the fists' one.

## Consequences

- Players can dodge a swing, a charge or a bite they see coming, but not keep dodging.
- The jump back has no animation of the hero's VR body and no sound yet.
- Jumping backwards in a fight is no longer a jump: crossing a gap backwards needs the fists or weapon put away first.

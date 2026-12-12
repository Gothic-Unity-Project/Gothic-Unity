# ADR: The VR hero kneels at chests

- Date: 2026-12-12
- Technical details: VR hero body, its kneel worker and comfort vignette (Gothic-VR/Scripts/Adapters/Player), chest kneel service (Gothic-VR/Scripts/Services), chest registration (Gothic-VR/Scripts/Adapters/Vob)

## Context

The crouch button puts the camera at the eyes of the hero's sneak pose, so his feet stay on the floor. Gothic's sneak is only a shallow bend, so the lock of a chest was hard to reach with a key or lock pick without crouching for real, also in sitting mode.

In Gothic the hero never kneels while sneaking. He kneels on one knee only while he uses a chest, in the pose the chest's type gives him (a small or a big chest).

## Decisions

1. **The hero kneels only at a chest:** crouched, standing still, within reach of a chest with a lid and facing it. Locked or not. Moving with the stick sneaks again. Not chosen: kneeling after standing still crouched anywhere (an earlier version of this PR) - Gothic doesn't do it, and it moved the view down every time the player paused while sneaking. Not chosen either: reusing the list of locked chests the hands touch - kneeling is needed at open chests too, and only asked for while crouched.
2. **The pose is the one Gothic uses at that chest,** so the camera goes to the eyes of the small or big chest pose. A hero model without that pose keeps sneaking. Not chosen: one fixed kneel height for all chests.
3. **No new setting.** Kneeling down and getting up again is shown with the comfort vignette when the player has it on, like other movement the player doesn't make with the head. The plain crouch button stays as it was. Not chosen: an on/off option for kneeling - it now only happens where it's needed.

## Consequences

- Lidless containers (graves, mummies), doors and other low objects don't make the hero kneel.
- There is no kneel-down animation yet, only a short blend between the poses.

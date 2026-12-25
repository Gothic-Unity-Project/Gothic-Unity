# ADR: VR melee - every swing is an attack, then the weapon recovers

- Date: 2026-12-04
- Technical details: Docs/vr-melee.md

## Context

In Gothic the player attacks with key combinations: forward, left and right attacks, and a combo when the next key comes inside a time window of the animation. Our VR melee copied that: a swing opened the attack animation's window, and a combo needed the blade to slow down and speed up again inside the next window. In VR the hand is the animation. Players had to fight to a rhythm they couldn't see, side swings back and forth didn't fit it, and hits that landed outside the window did nothing. Pressing keys can't be copied to a headset, but without any pause a sword fight becomes waving the wrist.

## Decisions

1. **Every new swing is an attack, in any direction.** From above, to the left, to the right, a thrust - they all count the same. Not chosen: copying Gothic's forward, left and right attacks and combo windows, which turned VR fighting into hitting a hidden rhythm.
2. **After an attack the weapon recovers: one-handed 0.6 s, two-handed 0.72 s.** That is Gothic's own time until its next side attack can start, read once from its animations and kept as fixed values. Not chosen: values computed from each weapon's animation at runtime, or recovery shortened by weapon skill.
3. **Weapon skill only changes the chance of a full hit, like in Gothic.** A low skill still means many weak hits.
4. **A swing while the weapon recovers is a weak hit by default, or nothing.** The weak hit does Gothic's weak damage whatever the roll, and the recovery starts over, so swinging without pause only gives weak hits. An Immersion option turns it into nothing (no hit, no sound); which one plays better is still to be tested.
5. **The attack hits each NPC once, as long as it lasts.** A blade already in the body when the swing is recognized hits too, and so does a touch shortly before it, because a swing is only recognized near its end.

## Consequences

- Fighting no longer depends on timing a rhythm; the recovery sets the pace instead.
- Gothic's masters attack faster than novices; here they hit fully more often but not faster.
- Gothic.ini `[GOTHIC_VR_IMMERSION] recoverySwing` (1 = weak hit, 0 = nothing), saved with the other options. Nothing new in save games.
- Collisions (how exactly the blade meets the hitbox) and moves of Gothic's weapon masters are left for later.

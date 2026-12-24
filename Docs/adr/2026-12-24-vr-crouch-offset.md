# ADR: The crouch button lowers the view by an offset

- Date: 2026-12-24
- Replaces: the camera part of decision 2 and the last sentence of decision 3 of [The VR hero kneels at chests](2026-12-12-vr-kneel-at-chests.md): the view is no longer held at the eyes of the kneeling pose and the crouch button no longer "stays as it was", the view lands there and then follows the head. When the hero kneels, which pose he takes and the comfort vignette stay in force
- Technical details: VR interaction rig (Gothic-VR/Scripts/Interaction/Backends/Xri), VR hero body and its crouch height (Gothic-VR/Scripts/Adapters/Player)

## Context

The crouch button put the view at one fixed height: the eye height of the hero's sneaking pose. It was held there every moment, so moving the head up or down in reality changed nothing. In the headset that feels wrong: the world no longer follows the head (#533).

The fixed height had a reason. The hero's body keeps its sneaking pose under the player's head, and with the view exactly at that pose's eyes its feet stand on the ground.

## Decisions

1. **The button lowers the view by a fixed distance, measured when it is pressed.** At that moment the view lands at the sneaking pose's eye height. From there it follows the real head: lean down and it goes lower, stretch and it goes higher. Not chosen: the fixed height as before, and a distance measured again every moment, which is the same thing.
2. **The view never goes into the ground because of the button.** A head held very low on top of the button stops the lowering about 30 cm above the floor.
3. **Lying down keeps its fixed view.** Knocked out, dead or asleep, the view stays where the body lies, whatever the head does.

## Consequences

- The head moves the view again while crouched.
- Kneeling at a chest works the same way: the view lands at the kneeling pose's eyes, then follows the head.
- The hero's body follows the head while crouched, so its feet float or sink by as much as the head moved from where the button was pressed. Keeping the feet on the ground is a follow-up for the body, not for the view.
- Pressing the button while already ducking lowers almost nothing. Standing up then gives the full view while the hero still sneaks, until the button is pressed again.

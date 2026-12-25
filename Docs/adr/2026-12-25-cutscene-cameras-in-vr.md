# ADR: Cutscene cameras in VR

- Date: 2026-12-25
- Technical details: Docs/cutscenes.md

## Context

Gothic shows story moments through cutscene cameras: a script triggers a camera, the picture flies along its path for a few seconds and then goes back to the hero. Gothic 2's Irdorath, New Balance's intro (a Gothic 2 mod) and The Chronicles Of Myrtana's prologue on the ship (a Gothic 2 mod) depend on them. Here the cameras did nothing: the player stood next to the scene and missed it. In a scene the hero also plays the script's animations, talks and has his lines shown, and he sometimes talks to himself with nobody around (Dolina Zombie, a Gothic 1 mod). A VR player can't just get a flat camera picture.

## Decisions

1. **A cutscene camera takes over the VR view, behind a developer switch for now.** After a short fade the player sees from the camera and goes along its path, then fades back to the hero. It is a first version for testing in the headset, so it stays off in builds until it is tested. Not chosen: a flat screen in front of the player, which loses what VR is about.
2. **The camera decides where the player is and which way he faces, never up and down.** The horizon stays level, looking around and up and down stays the player's own head. Not chosen: the camera's full rotation, which makes players sick when the picture tilts or rolls by itself.
3. **Only the picture moves.** The hero's body, his hands and what the people around see of him stay where he stands. Lights, fires, faces and the world nearby are picked around the camera, so the scene there is complete. Not chosen: moving the player's whole body to the camera, which would break physics, hands and what NPCs perceive.
4. **The skip button skips what can be skipped and nothing more.** In a dialog it skips the line being said, the scene goes on from line to line. Outside a dialog it ends the camera's picture if the scene is over with it; The Chronicles Of Myrtana's scenes go on without the camera, so there it never ends the picture. With nothing to skip, the button opens the menu as usual, in front of the hero. Skipping ends only the picture: the script, its speech and its next cameras go on (a mod that wants more, like New Balance's intro, gets it in its own change).
5. **The lines of a scene stand in front of the view with the speaker's name**, because the speaker can be far away or out of the picture. What the hero says to himself stands in front of the view too, one line after the other: there is nobody to look at.
6. **The hero plays what the scripts tell him in a scene.** An animation that moves his whole body (lying down, getting up, kneeling) plays on his VR body and his view goes along with his head, with or without a camera, and he can't walk meanwhile. Gestures and short animations play only while a camera shows him from outside: in his own eyes they would only move the player's arms. Not chosen: tying the whole-body animations to the camera switch, which would leave the hero standing while New Balance's intro has him summon and fall.
7. **Nothing of a camera is saved.** A loaded game starts at the hero.

## Consequences

- With the switch on, the story moments of Gothic 2 and the tested mods are shown in VR.
- The fade costs about a third of a second at the start and end of each camera.
- A player who doesn't want to watch can skip most cameras, but not the scenes of The Chronicles Of Myrtana that go on without them.
- Whole-body animations of the hero play in every build, also with the camera switch off.

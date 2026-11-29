# ADR: The hero's jumps, falls and fall damage

- Date: 2026-11-29
- Technical details: the class docs of HeroFallService and HeroAirborneDomain (Core), VrHeroJumpFall, VrHeroLocomotion and VrHeroDownPose (VR)

## Context

In Gothic gravity hurts the hero like everybody else: a drop deeper than his guild's safe height (5 m for humans) costs 20 hit points per meter above it, minus the armor's fall protection, and a very deep fall kills. Until now only NPCs took fall damage; the VR player could jump off any cliff unhurt. The VR hero body also showed no jump at all and its falling animation only from the falling speed, which flickered on stairs.

In the original game the falling animation starts early and the hero then falls for a while without any harm: the falling animation, even the "deep" one, says nothing about the damage. Only the landing does.

## Decisions

1. **The hero takes fall damage like in Gothic, with a developer switch that is on in the released game.** The switch works with or without the combat system, NPCs keep their old behaviour (fall damage only with the combat system). Not chosen: tying it to the combat system, which is still a work-in-progress switch, so a cliff would stay harmless for many players.
2. **The damage is computed once, at the landing, from the measured drop: from the highest point of the jump or fall down to where he lands.** Below the safe height it is zero, above it the engine's rule (meters above the safe height times the damage per meter, minus fall protection, never below zero). Nothing ticks while he is in the air, and the falling animations never decide anything: a fall that plays the falling animation, even falling flat and landing lying, and lands within 5 m costs nothing. A jump on flat ground only counts its own small height. Not chosen: deriving the height from the impact speed like OpenGothic, because the VR rig's top falling speed would cap it at about 20 m, so a 50 m drop would not kill.
3. **No fall damage in water, on teleports, while climbing, while transformed into a monster, while lying, and in god mode.** Water means any water level (wading, swimming, diving); a teleport is any move by the game or the player (teleport, Marvin, scripts, loading, ledge and ladder exits) and also a step no fall can make in one frame; grabbing a ladder or ledge mid-air ends the fall, and letting go starts a new one from there. A transformed hero falls as the monster's puppet: no damage, his monster's own rules are not applied. Not chosen: monster fall rules for the transformed hero, left for later.
4. **Falling plays Gothic's animations on the VR hero body:** the take-off at its own speed, cut short when he lands first (the running jump's from running, Gothic's jump-up from standing or walking - not its standing forward leap, the VR jump goes straight up), the pose in the air, the short landing; the falling pose, then falling flat, the small landing. Stairs, slopes, small steps and slow lifts are no fall.
5. **Deeper than 2 m the hero falls flat and lands lying, the same height NPCs use - not the 5 m where the damage starts.** The first falling pose is almost upright; waiting for 5 m showed the flat fall hardly ever (play test). So a 3 m fall is a flat fall, a lying landing, and no damage: how he lands and what it costs are separate rules. Not chosen: falling flat only above the safe height, which tied the look to the damage. A jump is different: he falls flat only when he lands deeper than the safe height (5 m) below where he jumped off, like OpenGothic - not counting the jump's own rise (1 m), so jumping down a steep slope lands on his feet. The damage height still counts from the top. Not chosen: the 2 m for jumps too, or measured from the top of the jump, which laid him on his face after ordinary running jumps downhill (play tests).
6. **A jump at running speed (the sprint) is Gothic's running jump: a long leap forward at the speed of its animation (about 5 m/s for the hero, scaled with the body), in the direction he ran, until he lands.** The stick doesn't add to it in the air, walls stop it, grabbing a ledge or ladder, a teleport or water end it. The standing and walking jump stays straight up; both rise 1 m. The arms don't flail like in Gothic: they are the player's hands. Not chosen: the plain VR jump at running speed, which was a short hop compared to Gothic's leap.
7. **He falls on his back when he went over the edge moving backwards (against where he faces), otherwise on his face.** Each side has its own landing, lying and getting up; if the hero's model lacks the back set, he falls on his face.
8. **After a fall flat he lands lying, stays down a moment and gets up; walking is locked meanwhile, as long as that side's animations take (about one and a half seconds).** Turning and the hands stay free. Both controllers give a short strong pulse. If the fall kills him, he stays lying on his face or back and the usual death takes over.
9. **A new Immersion option decides the view while he lies after a fall flat: the camera stays at the player's head (default), or it goes down with the body and comes back up while he stands up.** The default spares the player a sudden drop of the view after a long fall. Not chosen: reusing the knockout view option, which is about the game taking the hero down, not about a landing the player caused.

## Consequences

- Nothing new is saved: a loaded game starts on the ground.
- Flat mode can feed the same rules from its own controller once it runs again.
- A knocked-out hero who falls takes no fall damage, and a dialog or video starting mid-fall does not stop the landing's damage.
- The new option needs its texts (label, description, choices) in the localization tables.

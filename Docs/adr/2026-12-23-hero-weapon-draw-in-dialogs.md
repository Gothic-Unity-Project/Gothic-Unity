# ADR: The hero draws his weapon when a script tells him to

- Date: 2026-12-23
- Technical details: Docs/vr-melee.md ("Weapons drawn by scripts")

## Context

Dialogs and cutscenes draw or put away the hero's weapon: in Gothic 2 Rod (a mercenary at Onar's farm) bets that the hero can't lift his two-handed sword, and the hero draws it if he is strong enough; in The Chronicles Of Myrtana (a Gothic 2 mod) the hero draws his weapon to intimidate someone, and many cutscenes show his whole body with the weapon drawn. In Gothic these are commands in the hero's queue that run in order with his lines. In VR nobody ran the hero's queue, so nothing happened.

## Decisions

1. **The hero draws and puts away his weapon like the engine, in the script's order.** The draw happens when the dialog gets there - after "Show me" and Rod's answer, not when the dialog starts. The weapon is the one he has equipped when the script says it, so "equip Rod's sword, then draw" gives Rod's sword. Not chosen: drawing at once when the script runs - the sword would be in the hand before anyone said a word.
2. **In first person the weapon goes into the VR hand, with Gothic's draw sound.** Out of a holster if it hangs there, else out of the backpack, like taking it from the favorites ring; it stays equipped. Melee weapons and crossbows in the right hand, bows in the left; the other hand if that one is busy, nothing if both are - the player's own things are never dropped. Putting it away puts it into the backpack with the sheathe sound. The NPCs see him armed as if he had drawn it himself. Not chosen: forcing it into a busy hand.
3. **When a cutscene camera shows the hero, his body plays Gothic's whole draw animation** for that weapon, the weapon moves from the belt or back into the hand at the right moment, and he stands with it drawn until it's put away the same way back. When the cutscene ends with the weapon drawn, it is in the VR hand.
4. **Every animation a script gives the hero in such a cutscene plays on his body,** in the same order as the draws: the plain animations, the ones with a body state, the waits between them, using an item (without the item itself) and readying a spell. Turning, looking and pointing stay the player's own for now.
5. **Fists and magic only show on the body.** In first person the VR hands are the player's own.

## Consequences

- Nothing new is saved: a weapon in a hand is in the backpack after loading, still equipped.
- The hero's other script animations in a dialog now also wait for the lines before them, which is closer to Gothic.
- Scripts that ask "does the hero have a melee weapon equipped?" now get "yes" for the VR hero when he holds or has equipped one ([The scripts see the weapon the VR hero holds or has equipped](2026-12-23-hero-script-equipped-weapon.md)), so the melee command draws it like the general one.

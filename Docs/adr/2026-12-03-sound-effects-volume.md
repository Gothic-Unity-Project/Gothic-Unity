# ADR: The sound effects slider is Gothic's own volume, and sounds keep Gothic's range

- Date: 2026-12-03

## Context

Gothic's options menu has a sound effects slider, stored in Gothic.ini as the sound volume. In the original game it sets how loud every sound effect plays, and it is at full by default.

Our first version tried to give the slider its own scale: a position at three quarters meant Gothic's own loudness, and the top end was louder. Loud sounds could not get louder than their own level, so the top end did nothing for them. The slider also missed some sounds, because every sound had to be found and turned down by hand.

## Decisions

1. **The slider is Gothic's own global volume: 1 plays every sound at its own Gothic loudness, lower values turn all sound effects down together.** It defaults to 1, like the original and the slider in the menu. Not chosen: a scale where three quarters means Gothic's loudness and the top end is louder; loud sounds cannot get louder than they are, so the top end was silent in practice.
2. **All sound effects go through one sound effects channel, and the slider sets that channel.** Every sound effect follows it, whether it plays on a world object, an animation, a spell or the hero. Not chosen: keeping a list of every sound and multiplying each one's loudness by the slider; a sound that was forgotten ignored the slider, and the list kept growing.
3. **A sound keeps its own Gothic loudness, and the slider only turns it down.** The loudness of an animation sound or a world sound stays what Gothic gives it.
4. **Voices and music are not part of the slider.** Dialog voices of NPCs keep their own level, and music is controlled by its own settings. The hero's hit sounds are still open: they play on the hero's voice for now and do not follow the slider. Interface and video sounds are not in the slider either.
5. **No per-sound range overrides.** A sound's range is Gothic's R: value (centimeters, converted to meters), and it fades linearly to silence at that range, like OpenGothic (OpenAL linear distance model, max distance = range). Hammering keeps its Gothic range of 10 m. An earlier override raised hammering to 24 m so Fellan's hammering would reach Alwin's sheep pen about 18 m away; that override was removed. Not chosen: 60 m, which was heard across the whole harbour. Whether the original engine fades more gently than a linear fade is open in issue #569.

## Consequences

- Moving the slider in the menu changes every sound effect at once, without a restart, and the value is kept in Gothic.ini like the original's settings.
- A sound effect that is added later follows the slider as soon as it uses the sound effects channel; nothing has to be registered.
- The hero's hit sounds and the interface sounds are not yet under the slider.
- Every animation sound fades linearly to silence at its Gothic range. Hammering is heard up to 10 m, so it no longer reaches Alwin's sheep pen about 18 m away; whether the original fades more gently is open in issue #569.

# ADR: The Android app id is org.gothic.unity

- Date: 2026-12-24

## Context

Every Android app has an id. The headset uses it to tell apps apart and to name the app's data folder. Ours was `com.gothic.unity`, while our website is gothic-unity.org.

## Decisions

1. **The app id is `org.gothic.unity`.** The project moved from "com" to "org", and the app follows. Not chosen: keeping `com.gothic.unity` - it doesn't match our domain.
2. **The desktop id changes too.** One id for all platforms. Not chosen: changing Android only, which leaves two ids for one game.

## Consequences

- On Quest and Pico the new version installs next to the old one, with its own data folder `Android/data/org.gothic.unity`. Game files, settings and saves stay in the old folder until the player moves them.
- On PC nothing changes for players.

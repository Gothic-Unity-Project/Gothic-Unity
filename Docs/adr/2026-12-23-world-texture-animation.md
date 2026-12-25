# ADR: Waterfalls and lava animate, mill wheels and boats keep turning

- Date: 2026-12-23
- Technical details: Docs/mobs.md (movers); the texture animation is described in the world shaders' shared include and the world mesh builder (no separate doc yet)

## Context

In the original game a world material can play its texture frames one after another and scroll its texture, like a film strip. Water already did this in our game, with its own shader. The waterfalls of Gothic 2 and The Chronicles Of Myrtana (a Gothic 2 mod) and the lava of The Chronicles Of Myrtana are ordinary solid world surfaces, not water: they stood still. Gothic 1 has no such surfaces outside its water.
Movers of the "loop" kind (windmills, mill wheels, rocking boats, fish) only moved once to their last position and stopped. In the original game they run endlessly once triggered.

## Decisions

1. **The world surfaces animate in the graphics card, from a small table sent once per world.** Each surface vertex carries the number of its animation in a part of its colour no shader used before; the shader looks up the frames and the scrolling and moves the texture itself. Nothing is done per frame on the processor, and no new materials or shader variants are needed. Not chosen: one material per animated surface (more draw calls, breaks the shared world material), or moving the texture every frame from code (processor work every frame).
2. **At most 32 different animations per world.** Surfaces with the same animation share an entry. A 33rd stays still and is logged. Every world we know has far fewer.
3. **Only the visible colour animates.** Depth and shadows keep the first frame: a waterfall's shadow isn't worth the extra work.
4. **A loop mover, once triggered, runs through its positions endlessly; further triggers change nothing,** like the original game (OpenGothic does the same). It goes on where it was after it was out of view, when the trigger came before the mover was built, and after loading a save.
5. **Rocking boats turn slower than other slow movers,** with OpenGothic's own boat factor: with the general one they shook. The boats are known by their names: Gothic 2's harbour boats, and The Chronicles Of Myrtana's own boats in a separate list.

## Consequences

- Gothic 2's and The Chronicles Of Myrtana's waterfalls flow, the mod's lava moves, the windmills, mill wheels and boats turn. Gothic 1 looks the same as before.
- Tested on PCVR only, not on standalone headsets (Quest, Pico): their frame time with the extra shader work isn't measured.
- A world with more than 32 different animations shows the rest still.
- A running loop is saved with the world; nothing else is saved.
- A mod with boats under other names gets the general (faster) turning until its names are added.

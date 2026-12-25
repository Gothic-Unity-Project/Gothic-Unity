# ADR: Mods with Ikarus and LeGo scripts

- Date: 2026-12-20

## Context

Many Gothic mods use Ikarus and LeGo. These script libraries read and change the memory of the original game while it runs, and even bring their own machine code. We have a different engine, so this memory doesn't exist. Such mods started, but their quests never moved on.

## Decisions

1. **We imitate what the scripts need, not the original program.** Scripts get a memory of their own for their lists and objects, and the most used library functions are replaced by our own. Not chosen: copying the original program's memory layout or running its machine code, as that is a project of its own and would not work on standalone headsets.
2. **Loops are rewritten before the scripts run.** The libraries build loops out of tricks with the original script engine. Turning them into normal jumps once is simple and fast. Not chosen: imitating the trick at run time, as our script engine doesn't allow it.
3. **What isn't supported gives an empty answer and a log entry instead of an error.** A mod should go on without a missing detail. Not chosen: stopping the script, as one unsupported call then ends a whole quest.
4. **Each part can be switched off for testing.** Games without these libraries never use it.

## Consequences

- More mods become playable step by step. Functions are added as a mod needs them.
- Mods that live from engine changes in machine code still don't get those changes.
- What scripts keep in this memory is not in a saved game yet.

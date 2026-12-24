# ADR: Cooking and smithing give the finished item, a held stack only gives one

- Date: 2026-12-21
- Technical details: Docs/mobs.md

## Context

In Gothic, a pan, a forge, an anvil, a cooling barrel and a grindstone take one item from the hero and give back the next one: raw meat becomes fried meat, raw steel becomes glowing steel, then a blade, then a sword. The hero's animation does the swap: in Gothic 1 (and at Gothic 2's pan) the item changes while the hero lifts it off, in Gothic 2's forge while he puts it on.

We only looked at the putting-on part. In Gothic 1 every one of these working places gave back exactly what it took: raw meat stayed raw, and the whole smithing chain did nothing. Gothic 2's pan had the same problem.

In VR the hero may also hold the raw meat in his hand, often a whole stack from a chest. The working place took one piece from the inventory, but the stack in the hand stayed as it was, so the held meat was counted twice.

## Decisions

1. **The working place gives the item the animation ends with, whichever part of it does the swap.** That is the original rule, so Gothic 1's cooking and smithing and Gothic 2's pan work like in the game. Not chosen: a list of which working place gives what, which the game's own animation data already says.
2. **A stack held in the hand or carried on the body gives only the pieces that are used, the rest stays where it is.** Frying one of five held pieces leaves four in the hand. Not chosen: taking the whole stack out of the hand, which looks as if the hero lost the rest.
3. **The same goes for scripts that take items from the hero.** When a quest takes one of a held stack, the rest stays in the hand instead of vanishing from it.

## Consequences

- Cooking at a pan, smithing in Gothic 1 and the grindstone give the finished item, one piece per use like in the original.
- Nothing new is saved: the inventory and the held stack already are.
- Gothic 2's forge, anvil, cooling barrel, grindstone, alchemy table and rune table don't change: their swap was already read, or they use the item up.

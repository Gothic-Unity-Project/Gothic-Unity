# Marvin panel

The in-game debug panel of Marvin mode (VR only). Switching Marvin mode on and the console commands: wiki page
`Player/Cheats-and-Marvin-Mode`. Decisions: [2026-12-22-marvin-dev-panel](adr/2026-12-22-marvin-dev-panel.md),
[2026-11-03-ui-and-marvin](adr/2026-11-03-ui-and-marvin.md).

## Pages

`MarvinRootHandler` (prefab `Menu-MarvinMode`, docked on the left controller) shows one of four tabs, listed in its
serialized `_tabButtons` / `_tabContents` (same order):

| Tab | Adapter | What |
|---|---|---|
| Logs | `MarvinLogsTabHandler` | UberLogger view with filters |
| Marvin | `MarvinTabHandler` | typed console (`MarvinCommandService`), page buttons |
| Inspector | `MarvinInspectorTabHandler` | `IMarvinPropertyCollector` values of a grabbed object or the hero |
| Dev | `MarvinDevTabHandler` | test fights fast: switches, spawn, weapons, stats |

The `+` button right of the tabs (`MarvinPanelSizeHandler`, on the prefab root) doubles the panel (`_bigScale`) and
`-` shrinks it back. The top edge stays where it is, so the big panel grows away from the hand, docked or floating.
Docking it back to the hand makes it small again. Runtime only, starts small.

Buttons and rows keep `MarvinUiFactory.Gap` (16) apart: the prefab's tabs and tab rows use the same value, the Dev tab
places its buttons with `MarvinUiFactory.RowX` / `RowButtonWidth`.

Every `Selectable` of the panel ticks in the hand whose laser points at it (`MarvinHoverHaptics`, preset `Touch`).
Static elements are added in `MarvinRootHandler.Start`; a tab that creates elements at runtime adds them with
`MarvinRootHandler.HoverHaptics.AddTo(go)` (`MarvinPropertyListView` and `MarvinUiFactory` do).

## Dev tab

Built in code the first time the tab opens (`MarvinUiFactory` from the debug UI prefabs, like the Inspector's
fields); the prefab only holds the empty `Dev` object with its keyboard anchor. Section buttons on top, one
`MarvinDevSection` each:

| Section | What |
|---|---|
| Switches | hitbox view, freeze of spawned NPCs, god mode, clear spawned NPCs, teleport to the world's quiet spot |
| Spawn | every `C_NPC` instance, keyboard filter (contains), count 1/2/3/5/10, spawned in front of the hero |
| Weapons | melee and ranged weapons of the scripts by group (1H, 2H, bow, crossbow), filter on name and instance |
| Stats | hero (attributes, level, weapon talents) or an NPC (attributes, frozen): the one in focus or the last spawned |

Long lists are `MarvinPagedListView`: a grid of buttons, the page turns by a horizontal swipe with the laser
(drag events; a drag that starts on a button cancels its click). Swiping is only on this tab.

The logic is `MarvinDevService` (Core, ProjectScope). It owns its own `MarvinCheatDomain` for what it shares with
the console (spawn, level-ups, teleport, god mode).

- **Spawn**: `MarvinCheatDomain.InsertNpcs` - up to 10 side by side 2 m in front of the hero, ordinary NPCs, saved
  with the game. The service lists them until the next world load (`WorldSceneLoaded`); after loading a save the
  clear button doesn't know the old ones.
- **Freeze**: `NpcProperties.IsDevFrozen` (runtime only). `AiHandler` then only plays the queued actions out - no
  perceptions, no states. Freezing clears the AI queue and stands the NPC up (a downed one stays down).
  `FightService.ReactToHurt` skips the stumble (the sound stays), `DamagePerceptionDomain.ReactToDamage` returns:
  damage is taken, there is no reaction. The switch also freezes NPCs spawned later.
- **Weapons**: `MarvinDevService.GetWeapons` initializes every `C_Item` instance once per VM, spread over frames,
  and keeps the ones with a weapon state (`ItemInstanceExtension.GetWeaponState`). A tap creates the item at the free
  hand (`VRPlayerService.GetFreeHandSide`: the right one first) and grabs it a frame later (`TryPutIntoHand`), which
  counts it into the inventory like any grab. A bow or crossbow adds 50 of its `munition` to the inventory.
- **Stats**: `MarvinProperty` lists, shown by `MarvinPropertyListView` (shared with the Inspector) and refreshed
  every 0.25 s without calling the setters. Attributes go through `NpcService.SetAttribute`; level up =
  `MarvinCheatDomain.AddLevels` (learning points, maximum hit points), down = only the number. Weapon talents: with
  `B_AddFightSkill` in the scripts (G2) one percent slider, `NpcHelperService.SetTalentPercent` hands it the
  difference (hit chance and skill tier). G1 has no such helper: its `B_GiveSkill` sets the skill tier (0-2, picks
  the fight animations) and the talent value apart, so there are two sliders per talent that write them directly,
  without learning points or the one-step rule.
- **Quiet spot**: `IContextGameVersionService.TryGetDevSpot(world)`. G1 `WORLD`: `WP_INTRO_WI01` (the plateau above
  the game start, nobody within 50 m). G2 `NEWWORLD`: `NW_BIGFARM_CROSS` (open crossing by Onar's fields, field
  raiders and farmers about 40 m off). Other worlds have none; the button says so. Picked in play mode by checking
  live NPC positions around flat waypoints - loader positions alone missed the zombies of the cave by Xardas.

## Hitbox view

`MarvinService.IsViewOn(MarvinView.Hitboxes)` / `SetView`, event `GlobalEventDispatcher.MarvinViewChanged`; start
value `DeveloperConfig.ShowNpcColliders`; console `show hitboxes`; not saved, stays when Marvin mode ends.

| Shape | Who draws it | Color |
|---|---|---|
| NPC body box (`WeaponHitboxCollider`) | `NpcColliderDebugAdapter` | grey off, green hittable, red being hit |
| NPC melee reach fan (drawn weapon) | `NpcColliderDebugAdapter`, from `FightService.GetMeleeHitZone` | orange, red with the hero inside |
| Hero fists | `VRFistHitbox` | red |
| Weapon in hand (melee) | `VRWeaponHitboxDebugView` on the rig | blue |

The colors are named values on `ColliderDebugVisual`; the legend in the Dev tab is generated from them
(`ColliderDebugVisual.BuildLegend()`), so this table is the only place to update by hand.

NPCs hit the hero by distance and angle (`AttackPlayAni.TryFireHit`: reach from `GetPreferredAttackDistance`,
`FightConst.NpcMeleeHitMaxAngle` = 60 degrees to each side), so the fan is the real rule, not a collider.

## Gaps

- VR only; the Flat module has no Marvin panel.
- The Inspector's and the stats' labels show the value from when the list was built in brackets; the number on the
  right is the current one.

# Co-op

Decision record: [adr/2026-12-20-coop-host-runs-the-story.md](adr/2026-12-20-coop-host-runs-the-story.md).

The host runs the story (scripts, AI, time, spawns, triggers, saves). A spectator runs none of it: it loads the host's
save and shows the host's world. This proof of concept has one kind of guest, the spectator ghost.

## Setup (GameSettings.json / GameSettings.dev.json)

```json
"Coop": { "Role": "Host", "HostAddress": "127.0.0.1", "Port": 7777, "Nickname": "Boro" }
```

- `Role`: `Off` (default), `Host` or `Spectator`.
- Both play the same game, version and mod (checked at join: protocol, game version, mod cache suffix).
- Same PC: Editor as host, a build as spectator (or the other way round). LAN or a VPN between two PCs.

Security: the connection key is fixed in the code and nothing is encrypted - LAN or VPN only. Anyone who reaches the
port gets the host's save.

## Flow

1. Host listens on `Port` at boot. Spectator connects once the main menu shows (game chosen) and sends Hello.
2. Host accepts (a refused spectator gets the reason and is disconnected), saves into slot 98 as soon as Gothic allows saving (no dialog, alive), writes the net id table right
   after saving (positions = saved ones) and sends the slot files in 16 KB chunks.
3. Spectator writes them into `savegame99.coop`, swaps that into slot 99 and loads it. Once the world runs: Ready.
4. Host sends the id table, the time and the running animations; the spectator matches its NPCs by symbol and
   position (max 1 m).
5. Steady state, see the message table.

## Map

| What | Where |
|---|---|
| Role, `IsScriptAuthority`, `IsWorldRunning` (the rest of the session state lives in the domain that changes it) | `Services/Coop/CoopService.cs` |
| Transport (LiteNetLib, polled each frame) | `Services/Coop/CoopNetworkService.cs` |
| Host side: joining (Hello, save, Ready, id table; owns the peers) | `Domain/Coop/CoopHostJoinDomain.cs` |
| Host side: broadcasting (poses, animations, lines, dialog, time, avatar) | `Domain/Coop/CoopHostBroadcastDomain.cs` |
| Spectator side | `Domain/Coop/CoopSpectatorDomain.cs` |
| Save transfer | `Domain/Coop/CoopSaveTransferDomain.cs` |
| Net ids (NPCs) | `Domain/Coop/CoopNetIdDomain.cs`, `Models/Coop/CoopNetIds.cs` |
| NPC puppets | `Domain/Coop/CoopPuppetDomain.cs`, `Adapters/Coop/CoopNpcPresenter.cs` |
| Head, hands, held items (both roles) | `Domain/Coop/CoopAvatarDomain.cs`, VR: `Gothic-VR/.../VRContextCoopService.cs` |
| Avatar prefab | `Gothic-VR/Resources/VR/Prefabs/Coop/CoopAvatar.prefab` |
| Mirrored dialog box | `VRDialog.ShowMirror/HighlightMirror/HideMirror` |

## IsScriptAuthority

`CoopService.IsScriptAuthority` is false on a spectator. The story is closed at its entry points, not at each feature:
this list is the only place to look, and new code that changes the story without passing one of them gets its own
line here.

| Entry point | Where | On a spectator |
|---|---|---|
| NPC AI tick (states, queue, active perceptions) | `AiHandler.Update` | doesn't run |
| Perceptions (passive, active, the hero's, single) | `NpcAiService.ExecutePerception`, `BroadcastPassivePerception`, `ExecuteSinglePerception` | dropped |
| Daily routines | `NpcRoutineService.Init` | the minute tick isn't registered |
| Trigger zones the player walks into or hits | `TriggerZoneHandler.FireTarget` | don't fire |
| Trigger scripts (`Wld_SendTrigger`, mob, hit) | `TriggerScriptHandler.Trigger` | don't run |
| World change | `BootstrapService` (`LevelChangeTriggered`) | ignored |
| Dialogs | `DialogService.StartDialog` | don't start |
| Hits | `FightService.OnHit` | no damage |
| Item use (`on_state`, food, potions) | `ItemUseService.UseItem/CallItemFunction` | doesn't run |
| Saving | `SaveGameService.CanSave` | blocked |

Not closed on purpose: loading a save (its world's init scripts run), the menus and the VR rig. The hero's own
perceptions (`HeroPerceptionService`: rooms, steps, theft, mobs) run up to `NpcAiService`, where they're dropped.
`CoopService.Init` runs first in `BootstrapService.InitPhase1` so the services after it know the role;
`StartSession` (network, domains) runs last.

## Messages

| Type | Direction | Channel | Content |
|---|---|---|---|
| Hello / Welcome | S -> H / H -> S | reliable | protocol, game, mod, nickname / accepted, reason |
| SaveBegin, SaveFile, SaveChunk, SaveEnd | H -> S | reliable | world, file count, bytes / path / bytes |
| Ready | S -> H | reliable | - |
| IdTable | H -> S | reliable | NPCs (id, symbol, position) |
| NpcPoses | H -> S | sequenced, 10 Hz, changed only (all every 2 s) | id, position, yaw |
| NpcAnimationPlayed / Stopped | H -> S | reliable | id, animation |
| Output | H -> S | reliable | speaker id (-1 = host's hero), line name |
| GameTime | H -> S | reliable, each game minute | day, hour, minute |
| AvatarPose | both | sequenced, 30 Hz | head, hands |
| AvatarItems | both | reliable, on change | item instance name per hand |
| DialogShown / Hovered / Hidden | H -> S | reliable | NPC id, choices / index / - |

A new connection is a new session: LiteNetLib drops the old peer's messages, so no generation number is needed. Repair =
the spectator restarts and joins again (fresh save).

## Loot is per player

World items and chest contents exist once per player, like in an instanced-loot game: what one player takes, moves or
drops changes only his own copy, nobody fights over loot (user decision 2026-12-20). The other player sees the item only in
the avatar's hand. Nothing about items goes over the network except the names in the hands.

## Pitfalls

- The spectator's NPC table only covers the NPCs of the save. Spawned after the join: not mirrored (logged as
  not matched on the next join).
- NPCs culled on the host don't move for the spectator. The host doesn't keep NPCs near the ghost awake.
- Root motion is off for puppets (`AnimationSystem.IsCoopPuppet`); their rigidbody is kinematic.
- Dialog and cutscene choices are the host's only: the spectator's box has no click listeners.
- If a world loads on the spectator when the host's save arrives (New game / Load clicked there), the host's save waits
  until the loading screen is gone. Started earlier - even from WorldSceneLoaded - the first world's surroundings were
  still being built: the second world came without its mesh (void, the player fell) or crashed natively (2026-12-20).
- World change on the host (or a loaded save): the spectator is disconnected with "the host changed the world - rejoin"
  and restarts to join again.
- One spectator at a time: a second one is refused ("only one spectator in this proof of concept").
- Not covered: Flat, fights and hp bars, music.

## Save/load

- Host: slot 98 is overwritten at every join. Nothing new in the save.
- Spectator: never saves (`CanSave`), loads only slot 99.

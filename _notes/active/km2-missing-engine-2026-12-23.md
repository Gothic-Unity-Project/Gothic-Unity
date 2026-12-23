# The Chronicles Of Myrtana 2.0 - engine gaps, round 2 (2026-12-23)

Branch `fix/km-missing-engine-2` (worktree `GU-km-missing-2`, from `local/stream-build` ea9d6fc21). Not pushed.
Follows `km2-engine-gaps-2026-12-22.md` (24 gaps). KM = The Chronicles Of Myrtana 2.0, a Gothic 2 mod (Ikarus/LeGo).

## Method
- Static scan of `GOTHIC_2.0.DAT` against the current code (scratchpad `kmgaps/`):
  - declared externals vs every name we register/override (`reg_all.txt`): **0 called externals missing** now
    (the 68 left are never called by KM).
  - Ikarus `CALL__*` wrappers not overridden (`eng_now.txt`, 126; most are LeGo UI/file/clipboard plumbing).
  - every `HookEngineF` registration (`hooks_now.txt`, 115) resolved to its function; for each unrun hook a
    depth-3 call graph looked for quest symbols (`hookq.py`).
  - quest roots (Q*/SQ*/QA*/QM*/KQ*/MG*/PQ*/GQ*/FMQ*, 10 026 functions) -> which unhandled wrappers they reach
    (`questgaps.py`).
  - startup reads without an instance (`initreads.py`).
- Logs: build logs 2026-12-22 21:30 .. 2026-12-23 00:22 (6 KM sessions). Editor.log has no KM session now.

## What the logs show
- `C_NPC.AIVAR without an instance` (114x) = `RESTORENPCNAMES` and `B_AFTERBURNONDAMAGE_CLEANONLOAD` (INIT_GLOBAL)
  touching NPCs not in the world yet: harmless (they set names/flags of absent NPCs). Old gap 21 closed.
- `C_ITEM.HP/FLAGS/... without an instance`: `INIT_ITEMGROUPS_MEAT` writes into never created `ITGR_*` instances -
  harmless, the instance code sets the same fields when Itm_GetPtr creates them. FLAGS/DAMAGETYPE come from OnDamage
  hooks reading `Npc_GetReadiedWeapon` of an unarmed attacker - harmless.
- `illegal access of unbound member C_SVM.*` (thousands): ZenKit's SvmInstance doesn't bind KM's own SVM entries;
  `OutputSvm` already falls back to `SVM_<voice>_<key>`. Log noise only (ZenKit native, not fixable here).
- `[Music] Zone ...` never appears in any KM session - only `DEFAULT_DEF` music ever played, also while in Silbach
  (22:34 session). Zone detection seems not to work in KM (G2 works). Cause not proven - see item 3.
- `LOCALS() not supported` (102x, PermMem's new/create/delete), `LOG_MOVETOTOP not implemented` (23x): see table.

## Ranked list

| # | Gap | Quest functions (evidence) | Impact | Effort | Status |
|---|-----|----------------------------|--------|--------|--------|
| 1 | `Npc_DropUnconscious` (oCNpc::DropUnconscious) no-op | `Q514_DROPWARRIOROUTOFTHEFIGHT`, `Q515_ESCAPE_DRAWWEAPON_DELAY` (Riordian), `Q515_ESCAPERIORDIAN_DELAY_01_APPLY`, `ONDAMAGE_2H/TIMEDSTR_MINIMALDAMAGE_DEALDAMAGE`, `ONDAMAGE_DAMAGEREBOUND`, `B_MINDSPELL_ATTACKEVERYONE`, `FIREMAGIC_AFTERBURNDMG_*` | CRITICAL: story NPCs don't go down in Q514/Q515 cutscenes, OnDamage hooks' "minimal damage" can't knock humans out | S | **FIXED** 9259cf363 |
| 2 | `VOLFZACKEWARRIOR_INFOMANAGER_UPDATE_HOOK` (oCInformationManager::Update) never runs | Q514 "Podziemia Vardhal": `DIA_VOLFZACKWARRIOR_PUZZLE_*`: only the hover calls `..._FUNC` (Npc_ExchangeRoutine to the plate), picking the field only marks it and says a line | CRITICAL: the tomb's chess puzzle can't be solved, main quest Q514 stuck | S | **FIXED** 8f1222b5a |
| 3 | `ONZONEMUSICCHANGEDHOOK` (zone music theme change, EDX = theme name) never runs; KM zones apparently never detected | `SQ512_CHECKBRENDAONSWAMP` / `SQ512_BRENDAONSWAMP` (CURRENTMUSICZONE must start "SWP_"), `Q102_BLOCKTIMESILBACH` / `Q102_ENABLETIMESILBACH`, `B_LOCATIONENTRYCHECK` (Q201/Q312 city/haven no-entry cutscenes), `B_WATERCIRCLECHECK` (SQ504), `B_CHECKARMORFORENDING`, `UPDATESCALINGFACTOR` | CRITICAL: SQ512 Brenda says "wrong way" everywhere; Q102 time skip; anti sequence-break cutscenes | S (+ unknown for detection) | **FIXED** 592acaba2 (hook); zone detection: diagnostic + player re-lookup, **needs a runtime check** |
| 4 | Other `oCInformationManager::Update` hooks: `TICKTACTOE_`, `FIGARO_` (barber), `HOUSECRAFT_` | hover only previews (board animation, hair, furniture); picking the line calls the same `_FUNC` | LATER: no preview, the choice still works | M | open |
| 5 | Typed answers (`OCINFORMATIONMANAGER__UPDATE_HOOK` + `ZCVIEWDIALOGCHOICE__HANDLEEVENT_HOOK`, keyboard into `INFOMANAGERANSWER`) | `DIA_GUMBERT_SQ127_FINISH` (name the wine), `DIA_GRAVETAKER_SQ515_GRAVE` (grave name), `DIA_DOGGO_NAME` | IMPORTANT: the "?..." choice runs its `_WRITE` with an empty name; quests go on | M (VR keyboard) | decision |
| 6 | LeGo PermMem not saved (old 23) | `BUFF_APPLYEXT`, `FF_APPLYONCEEXTGT` timers of cutscenes (Q515 escape, SQ514 coward farmer), PersistentStrings (wine/dog/grave names) | IMPORTANT/maybe CRITICAL: a save during a timed cutscene step loses the timer on load | M-L | decision |
| 7 | `Torch_GetSlotItem` -> `TORCH_HEROHOLDINGTORCH` always FALSE | `EVENTSMANAGER_SQ511` (light OR torch), 66 `B_MARVIN_USEFAKE*` (hide torch) | IMPORTANT: SQ511 needs the light spell (works: Spell_Cast_Light sets LIGHTSPELL_ISACTIVE) - a torch alone doesn't count | S-M (Core port for the VR hands' torch) | open |
| 8 | `SetHoldTime` writes the engine's hold-time flag (0xAB0888) | 44 fns: cutscenes, `PC_SLEEP`, `SQ417_*`, `Q102_*` | IMPORTANT: game time runs on during cutscenes | S (map the address to GameTimeService) | open |
| 9 | `CREATEFALLDAMAGE_HOOK` | `MIS_SQ510` anti-cheat (`TOMCZAKTRAP_APPLY`), no-fall-damage potion buff | LATER | S | open |
| 10 | `ZCCSCAMERA__ON(UN)TRIGGER_HOOK` | cutscene start: kill summons, weapons away, dog visual; end: enable save/load (`SQ420_WATCHINGFIGHT`) | IMPORTANT (needs our cutscene camera, #584) | M | open |
| 11 | `OCNPC__DROPUNCONSCIOUS/DODIE/OPENDEADNPC_HOOK` | `Q306_ONDROPUNCONSCIOUS` / `Q205_ONDROPUNCONSCIOUS` only decide "hero keeps his weapon" | LATER (the VR hero drops nothing) | S | open |
| 12 | `Npc_AddEffect/RemoveEffect`, `oCNpc_PutInSlot/RemoveFromSlot/DropFromSlot`, `Torch_Equip` | `BUFF_*`, `COWARDFARMER_SQ514_LOSTWEAPON_APPLY`, `KQ403_SWORD_APPLY`, `DIA_BRENDA_SQ512_FIREPLACE_*` | IMPORTANT: visuals in hands/cutscenes | M | open (old 13/14) |
| 13 | `MOB_STARTANIMATION`, `MORPHMESH_STARTANIMATION` | cup game, dice master, tic-tac-toe board, `EVT_Q404_GATE` / monastery wheels (visual; the gates open by Wld_SendTrigger), MG101/SQ117 falling trees | IMPORTANT: minigame props don't move | M | open (old 8) |
| 14 | `StartRainNow`, `CloseInventory`, `StopAllSounds`, `LOG_MOVETOTOP` | Q101/Q102/SQ515 rain, QM302/Q105 inventory lock | LATER | S each | open (old 16/17) |
| 15 | `oCZoneMusic.enabled` (ENABLEMUSICZONE), snow (`SNOW_*`) | KQ407, Karin's lute | LATER | M | open (old 8 rest) |
| 16 | `LOCALS()` (LeGo recursion) | PermMem new/create/delete, `_HT_FOREACH`, `MEM_ARRAYFOREACHCOND` | LATER: only wrong when such a function really recurses; watch for PermMem handle bugs | M | open |
| 17 | Hero animation checks (old 20) | `MG102_CHECKHEROANIMS` only stands the hero up, `ONDAMAGE_PLAYERFELLDOWN`, `SQ424_SLEEPINGONLOWBED_CHECK` | LATER: nothing found that blocks | design | open |
| 18 | ZenKit SvmInstance log spam (`C_SVM.*` unbound) | every KM SVM | LATER: noise, audio works by the fallback | native | open |

Closed since the last report: AI_ShootAt, Snd_Play3d, Wld_RemoveItem, Npc_GetLastHitSpell*, AI_SetNpcsToState,
movers' MEM_SearchVobByName, ONDAMAGE hooks, MEM_Timer, OCNPCINVENTORY__INSERT hook, crafting view, music override.

## Implemented
1. **9259cf363** `fix: scripts knock NPCs and the hero out (Npc_DropUnconscious)`
   - `VmEngineCallDomain` overrides `NPC_DROPUNCONSCIOUS(npc, attacker)` -> `FightService.KnockOutByScript`:
     NPC: drops the readied weapon + `NpcKnockoutDomain.KnockOutNpc` (ZS_Unconscious, unconscious XP like a hit);
     hero: `KnockOutHero`. Skipped (logged) for somebody already down.
   - A hit whose own OnDamage hooks knocked the victim out: `MeleeDamageDomain` does 0 damage, `FightService.OnHit`
     no second knockout / no stumble.
   - Log: `[FightService] X knocked out by the scripts (attacker Y)`, `... was knocked out by the hit's hooks`.
2. **8f1222b5a** `fix: KM's Volfzacke puzzle warriors walk to the highlighted field (Q514)`
   - New `Domain/Vm/KmChoicePreviewDomain.cs` (owned by `VmExternalService`, like `KmCraftingViewDomain`): on
     `DialogOptionHighlighted` of a choice, in `ARCHOLOS_VOLFZACKE_ZEN`, `C_VOLFZACK_IAMWARRIOR(self)`, the line's
     text = a `CHOICE_VZ_WARRIOR_PUZZLE_*` constant -> its `DIA_VOLFZACKWARRIOR_PUZZLE_*_FUNC`; "WRÓĆ" with
     `Q514_PUZZLEHERODIALOG == 1` -> `..._BACK_FUNC`. Same line twice does nothing (the hook's lastChoice).
   - Log: `[KmChoicePreview] The scripts preview ...` at start, `'<text>' highlighted - <func>` on use.
3. **592acaba2** `fix: KM's scripts learn which music zone the hero is in (SQ512, Q102, entry cutscenes)`
   - `MusicDomain` raises `GlobalEventDispatcher.MusicZoneChanged(zoneName)` on every zone change and at the world's
     start; re-finds the player if he wasn't there at the start; logs `[Music] World start: N zones, default ...,
     player found/not found yet, zone ...`.
   - `VmEngineCallDomain` (if the scripts hooked 0x6407C2 with ONZONEMUSICCHANGEDHOOK): writes the theme name
     (`VIL_DAY_STD`: zone's last part, DAY/NGT, STD) as a zString, sets LeGo's `EDX`, runs the hooks, restores EDX.
     Log: `[Ikarus] Music zone 'X' - theme 'Y' given to N hook(s)`.
   - EditMode test `Gothic-Tests/EditMode/Vm/ZoneMusicThemeNameTest.cs`.
   - New files have no `.meta` yet (`KmChoicePreviewDomain.cs`, `ZoneMusicThemeNameTest.cs`): Unity makes them.

Offline compile (cc-coop-locked.sh): Gothic.Core, Gothic.VR, Gothic1/2, Flat, EditMode tests - 0 errors.

## Open decisions for the user
1. Typed answers (5): (a) leave it - empty names; (b) a default name when the answer is empty (cheap: set
   `INFOMANAGERANSWER` to e.g. "Wino Marvina" / the dog's default before `_WRITE`); (c) a VR keyboard on the
   dialog box. Recommendation: (b) now, (c) never unless co-op/flat needs it.
2. PermMem save (6): serialize LeGo PermMem handles (buffs, FrameFunctions, PersistentStrings) into
   UNITYSAVE.json as an `ISaveStateSection`. Recommendation: do it before players save in late chapters; until then
   check whether KM blocks saving during those cutscenes (`ENABLESAVEGAME(FALSE)` is used by cutscene hooks - which we
   don't run either, item 10).
3. Zone detection in KM (3): if the new `[Music] World start` line says `0 zones` or the zone never changes in
   Silbach, the bug is in reading KM's binary oCZoneMusic bounding boxes (ZenKit) - then a separate fix. Without it
   CURRENTMUSICZONE stays "DEF_..." and SQ512's Brenda still says "wrong way".

## Save/load
- 1: the knockout is the same state as a hit's (ZS_Unconscious, BodyState) - saved/restored like those. No new state.
- 2: `Npc_ExchangeRoutine` + script variables (AIVAR 26, ONPLATE, button states) - saved by the savegame. The
  domain keeps only the last highlighted line (reset with the VM).
- 3: CURRENTMUSICZONE etc. are script globals - saved; after a load the hook runs again at the world's start with
  the zone the hero stands in (like the engine processing the zone after a load). Q102's time functions are
  idempotent (same speed, same hold flag); `B_LocationEntryCheck` guards its cutscenes with its own flags. The theme
  zString is VM memory, made again per VM.

## How to test (KM 2.0)
1. Any KM start: log `[KmChoicePreview] The scripts preview the Volfzacke puzzle's highlighted field` (no warning
   about missing symbols) and `[Music] World start: N zones, default 'DEFAULT_DEF', player ...`.
2. Zones (save 3 = Silbach, or mine 11 Silbach gate): walk into Silbach - `[Music] Zone '...' -> 'SILBACH_VIL'` and
   `[Ikarus] Music zone 'SILBACH_VIL' - theme 'VIL_DAY_STD' given to 1 hook(s)`; music should change from
   THENEWWORLD_12. If no zone line appears: report the World start line (decision 3).
3. Knockout: beat a human (e.g. a Silbach militia man in a fight, save 3) with a 2H weapon / with the "minimal
   damage" bonus - he must go down and lie (log `knocked out by the hit's hooks` or the normal knockout), not stand at
   1 HP. Late chapters: Q515 escape cutscene - Riordian goes down; Q514 - warriors leave the fight.
4. Q514 (chapter 5, Volfzacke tomb): in a warrior's puzzle dialog point at "Górne pole." - the warrior walks to
   the plate (`[KmChoicePreview] 'Górne pole.' highlighted - DIA_VOLFZACKWARRIOR_PUZZLE_OUTSIDE_UP_FUNC`), pick it -
   he stays; "WRÓĆ" before picking - he comes back. Needs a late save (Marvin teleport to the tomb otherwise).

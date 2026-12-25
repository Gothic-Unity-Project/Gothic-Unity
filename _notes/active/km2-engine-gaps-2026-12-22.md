# The Chronicles Of Myrtana 2.0 - engine gaps that block finishing the game (2026-12-22)

Branch `fix/km-engine-gaps` (worktree `GU-km-gaps`, from `local/stream-build` 8ea61c6c4). Not pushed.
Not covered here (other agents): Mob_CreateItems / AI_Snd_Play / Wld_StopEffect / MusicSystem_DisableTrackOverride,
overlay stack + aniDisable, ONDAMAGE_HOOK, bestiary/wanted log pages, face anim range + Hlp_GetInstanceID of
Itm_GetPtr, save audit + achievements + KM options. Hardcore: ignored.

## Method
- Static analysis of `GOTHIC_2.0.DAT` (KM 2.0, 239 342 symbols): every external declared vs. every name we register
  (`Register*`/`Override*` in Gothic-Core/Gothic-VR), every Ikarus `CALL__thiscall/stdcall/cdecl` wrapper (the engine
  function behind it; machine code never runs here, so these are silent no-ops returning 0), every `HookEngineF`
  registration (registered in `VmIkarusLeGoDomain.RegisterEngineHook`, never run), field reads/writes after
  `MEM_SearchVobByName`/`MEM_PtrToInst`, and a call-graph walk (depth 4) from all chapter-1 main quest code (Q10x/Q11x).
  Tools: scratchpad `kmgaps/` (`dat_lib.py`, `externals.py`, `xref.py`, `enginecalls.py`, `hooks.py`, `vobfields.py`,
  `moverstate.py`, `useclass.py`, `questgaps.py`).
- Logs: Editor.log KM session (39 k lines) and the build session log `Gothic-Unity_2026-12-21_22-01-49.log.txt`.
  - 1x `Info_AddChoice threw: Previous Dialog wasn't cleared` (Folkard SQ109) -> gap 2.
  - ~42 distinct "Virtual memory access out of range" addresses, each logged once: mostly engine *code* bytes the mod
    patches (CATINV inventory, EquipBestWeapons, PatchFightCombos - harmless), null pointer + offset (0x0..0x1C, 0x9AC =
    reading fields of a vob that `MEM_SearchVobByName` returned as 0 -> gap 8), oCInformationManager+0x20 (ZSTALKBUGFIX,
    emulated by KmLibEmulationDomain), oCNpcFocus::focuslist (pick-lock spell), zTimer, zOptions, GameMan.
  - 19x `C_NPC.AIVAR without an instance` during `NpcInitializerDomain.CallInitScripts` (startup reads an NPC that isn't
    inserted yet), 18x `ZCVIEW.ALPHA`, 9x `C_ITEM.HP`, 5x `OWORLD.SKYCONTROLEROUTDOOR` (snow) - see gap 21.
  - "not yet implemented" (DefaultExternal) is an editor-only log and did not appear in these sessions: the static list
    below replaces it. Only 7 called externals were missing at all.

## Ranked list

| # | Gap | Where in scripts | What we did | Impact | Effort | Status |
|---|-----|------------------|-------------|--------|--------|--------|
| 1 | Engine hook `oCNpcInventory::Insert` -> `OCNPCINVENTORY__INSERT_HOOK` -> `B_OnItemTaken(item)` never ran | `INIT_ONITEMTAKEN` (0x70C8A8); `B_ONITEMTAKEN` calls ~110 handlers: `SQ118_ONITEMTAKEN_HOOK` (ch.1 Lokvar's weeds: counted only here), `TELEPORT_*_GOTRUNE` (teleport runes incl. Silbach), `WULSTAN_CIRCLE2..4_PICKUP` (mage path letters), `CONVERTITEMS_*` (Q205 lockpicks, TRAP112/116 items), `Q205_ONITEMTAKEN_HOOK`, `QM303_PACKET_*`, `Q402_BOLT*`, `Q404_GAURRING`, `Q514_*`, `LEGENDARYITEMS_*`, `Q603_HEAD_*` | `VmIkarusLeGoDomain.RegisterEngineHook` only registered it | **Blocks SQ118 (ch.1)**, teleport runes, mage circle letters, item conversions, legendary bonuses | S | **FIXED** 29ae749f1 |
| 2 | `Info_AddChoice` for another info threw, `Info_ClearChoices` of another info wiped the running choices | `DIA_FOLKARD_SQ109_STARTQUEST` fills `..._START` and `..._TAKEQUEST` | `DialogService.ExtInfoAddChoice` threw (DialogService.cs:435) | **SQ109 (ch.1) loses its "with gold/without gold" choices**; any mod/vanilla info doing the same | S | **FIXED** b9b0cdd04 |
| 3 | `SetDialogueToldProperty(info, told)` (oCInfoManager::GetInformation -> oCInfo.told) no-op | `Q108_TELEPORTKURT` (ch.1, resets `DIA_KURT_Q108_AFTERPLANTS`), `DIA_LOKVAR_Q108_PLANTS_INFO`, `DIA_ALBYN_Q104_FRATERNALASSISTANCE4_INFO`, `Q101_SHIP_JUMP_FADESCREEN`, `DIA_KURT_GQ001_*`, `Q205_TILLTRAP_START`, `QA401_TRAPCUTSCENE_START`, `EVENTSMANAGER_MG103`, ~28 quest fns + 140 StoryHelper fns | CALL__thiscall, nothing | **Ch.1 Q108 dialog not offered again**, other dialogs shown/hidden wrong | S | **FIXED** 29ae749f1 |
| 4 | `Wld_RemoveItem` missing external (212 calls) | `B_ASSESSTALK_READDOC` (SQ424 docs), `DIA_BASTIAN_SQ101_FINISH_INFO` (wood packs), `DIA_KURT_Q106_START_INFO`, `DIA_ARWID_MARVINWON_INFO`, `DIA_EMER_SQ423_*`, `CORTEZHAVEN_*` | DefaultExternal (0) | Quest items stay in the world (duplicates, re-takeable quest items) | S | **DONE** by fix/km-missing-externals (in local/stream-build 8a65dd9b5; my duplicate commit was dropped) |
| 5 | `AniIsActive(npc, ani)` (zCModel::IsAnimationActive) always 0 | 642 refs / 108 fns; 27 fns check `== TRUE`: `KQ403_SWORD_APPLY`, `WULSTAN_TELESCOPE_APPLY`, `VOLKER_Q603_KILL_CHECKANIM_APPLY`, `Q603_VOLKERFIRE_ANIMATION`, `Q515_ESCAPERIORDIAN_CHECKHP`, `MG104_MAGE_FLYSTATUS_*`, `ZS_CONCERT_WATCH_*`, `ZS_SIT_FLUTE_*`, `ZS_PLAY_LUTE_KARIN_LOOP`, `COALSAW_CHECKANI`, `HERALD_STOPREAD`; 69 fns check `== FALSE` (passed by luck) | CALL__thiscall, 0 | Quest steps waiting for an NPC animation never fire; NPC loops restart animations | S | **FIXED** 29ae749f1 (NPCs; hero see 20) |
| 6 | `Npc_StartAnimation(npc, ani)` (zCModel::StartAnimation) no-op | 254 refs / 122 fns: `DIALOGGESTURE_ANIM_01..17`, `ZS_SIT_FLUTE_LOOP`, `Q503_BOSSFIGHT_*DAMAGE`, `ULRYK_Q515_CHANGECAMERA_*`, `GASPAR_SQ514_PREACH_CAMERA_05`, `B_MINDSPELL_ATTACKEVERYONE` | nothing | NPC animations missing (gestures, cutscenes, boss reactions) - the "extra NPC animations" | S | **FIXED** 29ae749f1 |
| 7 | `Mob_ChangeFocusName(vob, nameSymbol)` (writes oCMob.name via MEM_SearchAllVobsByName) no-op | 836 refs / 304 fns: `MINING_*_CHANGENAME/REFRESH`, `B_WOODCUTTING_CHANGENAME`, `B_FISHING_CHANGENAME`, `PQ107_BLOCKSEARCHING`, `SQ125_*`, `KQ402_CHANGENAMEWOODCHEST`, `QA305_TAKEBARREL_APPLY`, `Q105_WINECHEST_S0`, `EVT_Q105_DIG`, `SQ221_*ROCKSNAME` | search returned 0, loop empty | Wrong mob names (depleted veins, already searched spots keep their "search" name) | S | **FIXED** 29ae749f1 (name only; whether an empty name should block use: not done) |
| 8 | `MEM_SearchVobByName`/`MEM_SearchAllVobsByName` return 0 - no engine vob objects | 440 fns: 1566 reads of `zCMover.moverState` (all "!= OPENING && != CLOSING": 0 = OPEN, so waits end at once - collision switches before the mover finished, not a blocker); writes lost: `zCMover.moveSpeed` (MG102/MG104/PART8 slow-downs), `oCZoneMusic.enabled` (`ENABLEMUSICZONE`: KQ407, Karin's lute), `SNOW_START/STOP`; `MOB_STARTANIMATION` (244 refs: cup game, dice master minigames), `MORPHMESH_STARTANIMATION` (MG101/SQ117 falling trees), `TELEPORTHEROTOVOB` | `VmIkarusLeGoDomain.cs:1336` returns 0 | Visual mostly; minigame cups/dice don't move; music zone switching | M-L (engine object proxy blocks + write-back for moverState/moveSpeed/focus) | open |
| 9 | `AI_ShootAt` missing | 15 fns: `Q205_TILLCROSSBOWATTACK_START`, `Q304_KILLGONZALO` (has a safety net `Q304_ISGONZALOREALLYDEAD` -> B_KillNpc), `Q405_FOUNDJORN_SACHS_START`, `Q406_CROSSBOW_*`, `EVENTSMANAGER_Q406`, `Q515_ESCAPE_*`, `Q603_BAESKILLSINGOLF_START`, `QA401_FINALCUTSCENE_START`, `GQ001_GONZALODEATHCUTSCENE_START` | DefaultExternal | Cutscene shots don't happen (later chapters); check Q406/Q515 for a missing safety net | M | **DONE** by fix/km-missing-externals (ShootAt action) |
| 10 | Other engine hooks registered but never run | `OCINFORMATIONMANAGER__UPDATE`: `TICKTACTOE_`, `HOUSECRAFT_`, `FIGARO_`, `VOLFZACKEWARRIOR_INFOMANAGER_UPDATE_HOOK` (dialog-driven minigames, player house building, barber); `OCNPC__EV_TAKEVOB_HOOK` + `OCAIHUMAN__PC_DIVING_HOOK` (gathering underwater); `OCNPC__DODIE/DROPUNCONSCIOUS/OPENDEADNPC_HOOK`; `EV_FINISHINGMOVE_HOOK`; `OCNPC__CHANGEATTRIBUTE_HOOK`; `CREATEFALLDAMAGE_HOOK`; `DOSHOOTARROW_HOOK`/`ARROWCOLLISION_HOOK`; `OCNPC__GETNEXTENEMY_REPLACEHOOK`; `OCNPCSTATES_CHANGEROUTINE_HOOK`; `ZCCSCAMERA__ON(UN)TRIGGER_HOOK` (cutscene: kill summons, weapons away); `INIT_RANDOMIZEPICKLOCKS` / `BREAKLOCKPICKCHANCE` | registry only | Minigames/house crafting likely unusable; rest gameplay polish | per hook S-M | open (check house crafting + tic-tac-toe first) |
| 11 | `Npc_DropUnconscious(npc, attacker)` (oCNpc::DropUnconscious) no-op | 142 refs / 49 fns: `B_MINDSPELL_ATTACKEVERYONE`, `ONDAMAGE_*`, `FIREMAGIC_AFTERBURNDMG_*`, `ZS_SWAMPDRONEDAMAGE` | nothing | Scripted knockouts don't happen (fights, spells) | S (NpcKnockoutDomain) | open (overlaps the ONDAMAGE agent) |
| 12 | `Npc_GetLastHitSpellID/Cat` missing | `B_ASSESSMAGIC` (also vanilla G2), `B_RESTARTBURN/FREEZE/WHIRLWIND/VOMIT/...`, `B_MM_ASSESSDAMAGE` | 0 = SPL_PalLight | NPC reactions to spells (freeze, whirlwind, burn restart) missing - G2 too | S-M | **DONE** by fix/km-missing-externals |
| 13 | `Npc_AddEffect/RemoveEffect` (oCNpc::AddEffect) no-op | 72/180 refs: `BUFF_*` (light spell, speed, mark, slow) | nothing | Buff visuals | S-M | open |
| 14 | `oCNpc_PutInSlot/RemoveFromSlot/DropFromSlot`, `Torch_*` no-op | 73/84/8 refs: `BUFF_*`, `EXPIRIENCEDMERCENERY_PREPAREWEAPONS`, `DESPERATEFARMER_CAMERA_02`, torch fixes | nothing | Items in hands in cutscenes, torch after load | M | open |
| 15 | `Snd_Play3d` (55 calls) / `AI_Snd_Play3d` (12) missing | `G_PICKLOCK`, `SPELL_LOGIC_PICKLOCK`, `Q503_BOSSFIGHT_*`, `B_USEFAKECHEST`, `QA401_TRAPCUTSCENE_APPLY` | DefaultExternal | Sounds | S | **DONE** by fix/km-missing-externals |
| 16 | `StartRainNow` no-op | `DIA_JORN_Q101_HELLO_INFO`, `Q102_FIREPLACE_FADESCREEN`, `SILBACHFIRSTSLEEP_FADESCREEN`, `B_ENTER_ARCHOLOS_ULRYK`, `SQ515_FUNERAL_START` | nothing | Scripted rain | S (SkyService) | open |
| 17 | `CloseInventory` no-op | `QM302_LOCKINVENTORY`, `Q105_JORNBANDIT_AFTERFIGHT_CUTSCENE_START`, `SQ230_BLOCKOTHERWPN`, `USE_EVENT_JOINT` | nothing | VR backpack stays usable in cutscenes | S | open |
| 18 | `AI_SetNpcsToState` missing | `ZS_DEAD` (swamp drone), `SPELL_CAST_FEAR`, `SWAMPDRONEDAMAGE_TEST` | DefaultExternal | Fear spell / drone cloud don't affect others | S | **DONE** by fix/km-missing-externals |
| 19 | `ChangeWorld*` (oCGame::TriggerChangeLevel) no-op | only console commands and `STORYHELPER_*` | nothing | none for the story (worlds change through oCTriggerChangeLevel) | - | not needed |
| 20 | Hero animation checks in VR | `MG102_CHECKHEROANIMS`, `SQ424_SLEEPINGONLOWBED_CHECK`, `ONDAMAGE_PLAYERFELLDOWN`, hero `AniIsActive == TRUE` checks | VR hero plays no Gothic animations | Steps waiting for the hero to pray/read/sit in an animation never fire | design | open (map VR actions to animation names?) |
| 21 | Startup reads of NPCs not inserted yet | 19x `C_NPC.AIVAR without an instance` in `CallInitScripts` | ZenKit error, value 0 | unknown - find the INIT function (log has no Daedalus stack) | S to find | open |
| 22 | `MEM_Timer` read through the zero-filled engine block | 41 `ZS_GOSSIP_*_LOOP`, `ZS_SMALLTALK*_LOOP`, `ZS_PREACH_*_LOOP`, `ZS_SPEECH_*`, `CATINV_DELAYMOBCAMERA`, `SCALETIME` | `Timer()`/`TimerGT()` overridden, `MEM_Timer.frameTime*` reads 0 | Ambient smalltalk/gossip/preach lines never said (NPC behaviour) | S | **FIXED** c8b0fe496 (factorMotion = 1.0 in the zCTimer block; 36 loops check `MEM_Timer.factorMotion == 1.0` before B_Say_SmallTalk) |

| 23 | LeGo PermMem never saved/loaded (BW_*/BR_*; from the save audit agent) | `BUFF_APPLYEXT` (76 sites), one-shot delayed FrameFunctions, PersistentStrings | `OpenLeGoSave` returns "no file" | A save during a timed buff makes it permanent; delayed one-shot events lost on load - can break quest timers | M-L (serialize PermMem handles into UNITYSAVE.json) | open |
| 24 | Music override (KmLib) | `MUSIC_OVERRIDETRACK/DISABLEOVERRIDE` (133/91 refs) | - | music | - | **DONE** by fix/km-missing-externals |

Gaps 1-3, 5-7 and 22 are fixed on this branch (b9b0cdd04, 29ae749f1, c8b0fe496; merged with local/stream-build 8a65dd9b5
in 5cc9e0750), compiled offline (0 errors), not tested in the game yet. New file `VmEngineCallDomain.cs` has no `.meta`
yet - Unity makes it on import.

Next by priority: 10 (house crafting / tic-tac-toe / barber hooks - check which are needed for quests), 23 (PermMem
save), 8 (engine vob proxies: minigame cups/dice, mover speed, music zones), 11 (scripted knockouts, overlaps the
ONDAMAGE agent), 20 (hero animation checks in VR), 21.

## Save/load
- 1: changes come from the scripts (Daedalus variables, items) - saved. Not run while the startup scripts of a loaded
  world run again (`IsRunningInitScriptsOfRestoredWorld`), only while the scripts have the hook registered.
- 2: choices kept for another info are not saved (like the dialog's own choices); they survive dialogs in a session.
- 3: told states are the savegame's info states - saved.
- 22: no state (written at every start).
- 5/6: no state.
- 7: written to the VOB's FocusName - saved with the world.

## How to test (KM 2.0, new game)
1. Folkard (SQ109, Silbach guard): accept - the "Za odpowiednią zapłatą... / Czemu nie" choice must come; log
   `[Dialog] Choice '...' kept for info 138836`.
2. Lokvar's SQ118 (weeds): pick up a weed - it turns into the other item, XP, after 12 the log entry; log line from
   `B_OnItemTaken` handlers (PrintD) and no `[Ikarus] B_ONITEMTAKEN ... failed`.
3. A teleport rune lying in the world (e.g. Silbach's): taking it learns the teleport (log entry "Runy teleportacyjne").
4. Q108: after the plants, Kurt's dialog is offered again (`[Dialog] Info DIA_KURT_Q108_AFTERPLANTS is not told now`).
5. A mining spot after mining it out: its name changes (`[VobVisibility] '...' (n): focus name MOBNAME_...`).
6. Talk to an NPC who gestures (DialogGesture) / the Silbach flute player: animations play.
7. Silbach: villagers in ZS_SmallTalk say lines to each other again (B_Say_SmallTalk).

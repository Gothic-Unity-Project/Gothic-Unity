using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Services;
using Gothic.Core.Services.Config;
using Gothic.Core.Creator;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Services.World;
using Gothic.Core.Models.UI;
using Gothic.Core.Models.Vm;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// Handles Ikarus and LeGo modding framework compatibility.
    ///
    /// Ikarus/LeGo are Daedalus scripting libraries that treat Gothic's memory as directly
    /// addressable. Since Gothic Unity has no real Gothic executable memory, we maintain a
    /// virtual heap and map Daedalus symbols to fake addresses so that the most
    /// common Ikarus patterns (alloc → ptr-to-inst → field access, math, string ops,
    /// config reads, dynamic calls) work without modification.
    ///
    /// The memory itself is <see cref="VmVirtualMemory"/>, the loops are <see cref="IkarusLoopCompiler"/>, LeGo's
    /// screen (views, texts, item renders) is <see cref="VmLeGoScreenDomain"/>, Itm_GetPtr
    /// <see cref="VmLeGoItemDomain"/>, The Chronicles Of Myrtana's quest log pages <see cref="KmLogPagesDomain"/>,
    /// script helpers around engine calls and the inventory hook <see cref="VmEngineCallDomain"/>.
    ///
    /// Known limitations:
    ///   - MEM_Goto (labels as numbers): not implemented
    ///   - LOCALS (recursive functions): a function calling itself overwrites its variables
    ///   - Machine code the scripts build (ASM_*, CALL_*): never runs, the functions using it are replaced one by one
    /// </summary>
    public class VmIkarusLeGoDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        private VmVirtualMemory _memory;
        private VmLeGoFrameFunctionsDomain _frameFunctions;
        private KmLibEmulationDomain _kmLib;
        private readonly VmLeGoScreenDomain _screen = new();
        private readonly VmLeGoItemDomain _items = new();
        private readonly KmLogPagesDomain _logPages = new();
        private readonly VmEngineCallDomain _engineCalls = new();

        // HookEngine*: engine address -> the Daedalus functions scripts hooked there (registered, not run yet).
        private readonly Dictionary<int, List<string>> _engineHooks = new();
        // Gothic 2's CGameManager::ApplySomeSettings and its end: the engine runs it when the options menu closes, LeGo
        // mods hook it to read their options again (The Chronicles Of Myrtana: summon bar, untasted dishes, vomiting).
        private static readonly int[] _applySettingsHookAddresses = { 0x4276B0, 0x42926A };
        private VmExternalGuard _guard;

        // Maps symbol index → fake address; used for MEM_InstToPtr round-trips.
        private readonly Dictionary<int, int> _instancePtrMap = new();

        // Stubs warn once per topic - the scripts call some of them every frame.

        // MEM_PrintStackTrace dumps the whole VM state (dozens of log lines). Only the first ones are worth it.
        private const int _maxStackTraces = 3;
        private int _stackTraceCount;

        private const int _maxNestedCalls = 64;
        private int _nestedCalls;

        // PrintS messages: percent of the screen, as LeGo's defaults (PF_PrintY, PF_FadeInTime + PF_WaitTime + fade out).
        private const string _messageFont = "FONT_OLD_20_WHITE.TGA";
        private const int _messageBottom = 61;
        private const int _messageLineHeight = 6;
        private const int _maxMessageLines = 6;
        private const float _messageSeconds = 5f;
        private int _messageLine;
        private float _messagesEndTime;

        private const int _maxReportedAddresses = 256;
        private int _reportedAddressCount;

        private readonly List<Coroutine> _coroutines = new();

        // Gothic 1's oCZoneMusic::s_herostatus and the zone playing.
        private const int _heroMusicStatusAddress = 9299208;
        private const int _musicZoneAddress = 9299212;

        // The Chronicles Of Myrtana's AIV_ArmorRefresh: the armor Npc_ChangeArmor put on.
        private const int _armorRefreshAiVar = 48;

        // Gothic 2's oCNpc::player (Ikarus' oCNpc__player): the pointer to the player's oCNpc.
        private const int _playerPointerAddress = 11216516;
        // The oCMobInter block behind the player's focus_vob (SeedPlayerFocusMob), 0 if there is none.
        private int _playerFocusMobAddress;


        public VmIkarusLeGoDomain()
        {
            this.Inject();
        }

        public void Init(KmLibEmulationDomain kmLib)
        {
            _kmLib = kmLib;
            _memory = new VmVirtualMemory(ReportEngineAccess, () => _gameStateService.Encoding);
            _guard = new VmExternalGuard(_gameStateService.GothicVm, () => _gameStateService.Encoding);

            if (_configService.Dev.EnableIkarusMemory)
            {
                VmSymbolTable.Create(_gameStateService.GothicVm, _memory);
                SeedEngineTimer();
                SeedEngineMemory();
                if (_kmLib.IsKmLib)
                    SeedPlayerFocusMob();
            }

            SetupCoreFunctions();
            SetupMemoryFunctions();
            SetupDirectFunctions();
            SetupMathFunctions();
            SetupStringFunctions();
            SetupConfigFunctions();
            SetupDiagnosticFunctions();
            SetupHookEngineFunctions();
            SetupVisualFunctions();
            if (_playerFocusMobAddress != 0)
                SafeOverride<int, int>("HLP_IS_OCMOBINTER", address => IsMobInter(address));
            _screen.Init(_guard, _memory);
            _items.Init(_guard, _memory);
            _logPages.Init(_guard, _memory);
            _engineCalls.Init(_guard, (address, function) => IsHooked(address, function) != 0);
            SetupTrialogeFunctions();
            SetupFrameFunctions();
            SetupKmLibFunctions();
            SetupCMusicFunctions();
            SafeOverride<int, int, int, int>("SETSKYSTATEPRESETLIGHT", (state, red, green, blue) =>
                ReflexProjectInstaller.DIContainer.Resolve<SkyService>().SetStateLight(state, red, green, blue));
            StartLoopGuard();
            GlobalEventDispatcher.MenuClosed.AddListener(RunApplySettingsHooks);
        }

        /// <summary>
        /// The engine objects Ikarus' MEM_InitGlobalInst reads from fixed addresses, as zero-filled blocks: the oCGame
        /// (MEM_Game) with its world and its three status bars, each with their two zCViews. Without them MEM_Game stays
        /// unset and every script touching it (LeGo's screen fades: bars' alpha) logs errors every frame. Zeros are what
        /// the fields hold when nothing is shown. Also the scratch oCNpc of the compiled scripts
        /// (<see cref="IkarusLoopCompiler.ScratchNpcAddress"/>): its movement lock bits start cleared.
        /// </summary>
        private void SeedEngineMemory()
        {
            var vm = _gameStateService.GothicVm;
            var gamePointer = vm.GetSymbolByName("MEMINT_OGAME_POINTER_ADDRESS");
            if (gamePointer?.Type != DaedalusDataType.Int)
                return;

            var game = AllocEngineObject("OCGAME");
            if (game == 0)
                return;

            _memory.WriteInt(gamePointer.GetInt(0), game);
            SetEngineField(game, "OCGAME._ZCSESSION_WORLD", AllocEngineObject("OWORLD"));
            foreach (var bar in new[] { "OCGAME.HPBAR", "OCGAME.FOCUSBAR", "OCGAME.MANABAR" })
            {
                var barAddress = AllocEngineObject("OCVIEWSTATUSBAR");
                SetEngineField(game, bar, barAddress);
                SetEngineField(barAddress, "OCVIEWSTATUSBAR.RANGE_BAR", AllocEngineObject("ZCVIEW"));
                SetEngineField(barAddress, "OCVIEWSTATUSBAR.VALUE_BAR", AllocEngineObject("ZCVIEW"));
            }

            var bitfield = vm.GetSymbolByName("OCNPC.BITFIELD");
            if (bitfield != null)
                _memory.WriteInt(IkarusLoopCompiler.ScratchNpcAddress + (int)bitfield.OffsetAsMember, 0);
        }

        /// <summary>
        /// The engine's zCTimer (Ikarus' MEM_Timer is the object at MEMINT_zTimer_Address, not a pointer): factorMotion
        /// 1 - the game runs at normal speed. Read as 0, The Chronicles Of Myrtana's smalltalk, gossip and preach loops
        /// (ZS_SmallTalk_Loop: "MEM_Timer.factorMotion == 1.0") never said a line.
        /// </summary>
        private void SeedEngineTimer()
        {
            var vm = _gameStateService.GothicVm;
            var timer = vm.GetSymbolByName("MEMINT_ZTIMER_ADDRESS");
            var factorMotion = vm.GetSymbolByName("ZCTIMER.FACTORMOTION");
            if (timer?.Type != DaedalusDataType.Int || factorMotion == null)
                return;

            _memory.WriteInt(timer.GetInt(0) + (int)factorMotion.OffsetAsMember, BitConverter.SingleToInt32Bits(1f));
        }

        /// <summary>
        /// The player's oCNpc with its focus_vob, the mob he uses (HeroPerceptionService.HeroDetectedMob). The engine
        /// calls PLAYER_MOB_MISSING_ITEM when the hero lacks a mob's useWithItem: The Chronicles Of Myrtana's version
        /// reads the item from there (oCNpc::player -> focus_vob -> useWithItem) to print "Brak mi odpowiedniego
        /// przedmiotu: Wędka" and say "$MISSINGITEM" ("Czym?"). Read as 0, it said nothing at a fishing spot without a
        /// rod. Only for KmLib's mod: no other script reads the player pointer, and a zero-filled oCNpc there could
        /// change what other mods' scripts do with it.
        /// </summary>
        private void SeedPlayerFocusMob()
        {
            var player = AllocEngineObject("OCNPC");
            var focusMob = AllocEngineObject("OCMOBINTER");
            var focusVob = _gameStateService.GothicVm.GetSymbolByName("OCNPC.FOCUS_VOB");
            if (player == 0 || focusMob == 0 || focusVob == null)
            {
                Logger.LogWarning("[Ikarus] No oCNpc/oCMobInter classes in the scripts - the player's focus mob " +
                                  "stays unknown to them (PLAYER_MOB_MISSING_ITEM says nothing).", LogCat.ZenKit);
                return;
            }

            _playerFocusMobAddress = focusMob;
            _memory.WriteInt(_playerPointerAddress, player);
            _memory.WriteInt(player + (int)focusVob.OffsetAsMember, focusMob);
            Logger.Log("[Ikarus] The player's oCNpc and focus mob are in the scripts' memory.", LogCat.ZenKit);
        }

        /// <summary>
        /// Hlp_Is_oCMobInter(ptr): Ikarus asks the engine object for its class (MEM_GetClassDef, machine code that
        /// never runs here - false for every pointer). The player's focus mob is one while he uses a mob. The engine
        /// keeps its fields up to date, here they are copied when a script checks it: KM reads its useWithItem next.
        /// </summary>
        private int IsMobInter(int address)
        {
            if (address == 0 || address != _playerFocusMobAddress)
                return 0;

            // Resolved when called - injected, the NPC services closed a DI cycle through VmExternalService.
            var mob = ReflexProjectInstaller.DIContainer.Resolve<HeroPerceptionService>().HeroDetectedMob;
            if (mob == null)
                return 0;

            var useWithItem = _gameStateService.GothicVm.GetSymbolByName("OCMOBINTER.USEWITHITEM");
            if (useWithItem != null)
                _memory.WriteString(address + (int)useWithItem.OffsetAsMember, mob.Item ?? string.Empty);
            return 1;
        }

        private int AllocEngineObject(string className)
        {
            var symbol = _gameStateService.GothicVm.GetSymbolByName(className);
            return symbol is { Type: DaedalusDataType.Class } ? _memory.Alloc((int)symbol.ClassSize) : 0;
        }

        private void SetEngineField(int address, string field, int value)
        {
            var symbol = _gameStateService.GothicVm.GetSymbolByName(field);
            if (symbol != null && value != 0)
                _memory.WriteInt(address + (int)symbol.OffsetAsMember, value);
        }

        /// <summary>
        /// The scripts are replaced (another game start, a save, a mod): nothing of them may go on, or leave its mark on
        /// the next ones - a save loaded in a black scene would stay black.
        /// </summary>
        public void Stop()
        {
            foreach (var coroutine in _coroutines)
                _unityMonoService.StopCoroutine(coroutine);
            _coroutines.Clear();

            GlobalEventDispatcher.MenuClosed.RemoveListener(RunApplySettingsHooks);
            _frameFunctions?.Stop();
            _screen.Stop();
            _items.Stop();
            _logPages.Stop();
            _engineCalls.Stop();
            GlobalEventDispatcher.ScriptFadeChanged.Invoke(0f);
            Logger.AreStackTracesOff = false;
        }

        /// <summary>
        /// The compiled loops count their rounds (IkarusLoopCompiler). Start again every frame: only a loop that never ends
        /// gets to the limit.
        /// </summary>
        private void StartLoopGuard()
        {
            var counter = _gameStateService.GothicVm.GetSymbolByName(IkarusLoopCompiler.CounterSymbol);
            if (counter != null)
                _coroutines.Add(_unityMonoService.StartCoroutine(GuardLoops(counter)));
            // The Chronicles Of Myrtana draw a black picture over the screen, this is how black it is (0..255).
            if (_gameStateService.GothicVm.GetSymbolByName("FADESCREENCURRA") is { Type: DaedalusDataType.Int } fade)
                _coroutines.Add(_unityMonoService.StartCoroutine(PublishFade(fade)));
        }

        private IEnumerator PublishFade(DaedalusSymbol fade)
        {
            var last = 0;
            while (true)
            {
                var value = fade.GetInt(0);
                if (value != last)
                    GlobalEventDispatcher.ScriptFadeChanged.Invoke(Math.Clamp(value, 0, 255) / 255f);
                last = value;
                yield return null;
            }
        }

        private IEnumerator GuardLoops(DaedalusSymbol counter)
        {
            while (true)
            {
                if (counter.GetInt(0) >= IkarusLoopCompiler.MaxRounds)
                    LogWarningLimited($"[Ikarus] A script loop was left after {IkarusLoopCompiler.MaxRounds} rounds - " +
                                      "it never ended.", LogCat.ZenKit);
                counter.SetInt(0, 0);
                yield return null;
            }
        }

        /// <summary>
        /// LeGo puts the objects behind its handles (PermMem) into a file next to the savegame, written from an engine
        /// hook - we have none. "No file" (0) is LeGo's own way to start with empty ones. Told it was open, it read
        /// lines forever when a savegame was loaded. What gets lost: buffs running out later (timed potions), texts and
        /// bars on the screen, names the player gave (The Chronicles Of Myrtana: wine, dog).
        /// </summary>
        private int OpenLeGoSave()
        {
            // The Chronicles' handle of those names: it would point to another object now.
            _gameStateService.GothicVm.GetSymbolByName("PERSISTENTSTRINGSHANDLE")?.SetInt(0, 0);
            Logger.Log("[LeGo] Savegame loaded without LeGo's own objects (buffs, screen texts).", LogCat.ZenKit);
            return 0;
        }

        private void ReportEngineAccess(int address, int size)
        {
            if (_reportedAddressCount >= _maxReportedAddresses)
                return;
            // Engine addresses are read again and again - each one is logged once.
            if (Logger.LogWarningOnce($"Ikarus.VMem.0x{address:X}",
                    $"[Ikarus] Virtual memory access out of range: 0x{address:X} ({size} bytes) - logged once per address.",
                    LogCat.ZenKit))
                _reportedAddressCount++;
        }

        /// <summary>
        /// The Chronicles Of Myrtana's own library (KmLib.dll: music, Steam), called by machine code its scripts build
        /// (KmLibEmulationDomain). The music is MusicDomain's, Steam statistics and achievements are left out.
        /// </summary>
        private void SetupKmLibFunctions()
        {
            Logger.AreStackTracesOff = _kmLib.IsKmLib;
            foreach (var name in _kmLib.NativeFunctions)
                SafeOverride(name, () => { });
            if (!_kmLib.IsKmLib)
                return;
            // The scripts' wrappers call KmLib's MusicSystem_* by machine code (CALL__cdecl) - they're replaced whole.
            SafeOverride<int>(KmLibEmulationDomain.MusicOverrideFunction, _kmLib.OverrideMusicTrack);
            SafeOverride(KmLibEmulationDomain.MusicDisableOverrideFunction, _kmLib.DisableMusicOverride);
        }


        /// <summary>
        /// "CMusic" (Dolina Zombie, Gothic 1 mod): scripts pick OGG files by place, time and fight and play them with
        /// their own CMusic.dll. They read the music zone and the hero's situation from the engine's memory.
        /// </summary>
        private void SetupCMusicFunctions()
        {
            if (_gameStateService.GothicVm.GetSymbolByName("CMUSIC_PLAY") == null)
                return;

            // Resolved when called: injected, the service closes a DI cycle through VmExternalService.
            SafeOverride("CMUSIC_INIT", () => { });
            SafeOverride("CMUSIC_TIDY", () => { });
            SafeOverride<string>("CMUSIC_SETFOLDER", _ => { });
            SafeOverride<string, int, int>("CMUSIC_PLAY", (file, _, isInstant) =>
                ReflexProjectInstaller.DIContainer.Resolve<AudioService>().PlayScriptMusic(file, isInstant != 0));
            SafeOverride<int>("CMUSIC_SETVOLUME", volume =>
                ReflexProjectInstaller.DIContainer.Resolve<AudioService>()
                    .SetScriptMusicVolume(BitConverter.Int32BitsToSingle(volume)));
            _coroutines.Add(_unityMonoService.StartCoroutine(PublishMusicState()));
        }

        private IEnumerator PublishMusicState()
        {
            var audioService = ReflexProjectInstaller.DIContainer.Resolve<AudioService>();
            while (true)
            {
                var (zone, situation) = audioService.GetScriptMusicState();
                _memory.WriteInt(_heroMusicStatusAddress, situation);
                _memory.WriteInt(_musicZoneAddress, zone);
                yield return null;
            }
        }


        // ─────────────────────────────────────────────────────────────
        // Core / exception handling / init stubs
        // ─────────────────────────────────────────────────────────────

        private void SetupCoreFunctions()
        {
            var vm = _guard;

            vm.OverrideFunction("MEMINT_SetupExceptionHandler", () => { });
            vm.OverrideFunction("MEMINT_ReplaceSlowFunctions", () => { });

            vm.OverrideFunction("MEM_InitStatArrs", () => { });
            vm.OverrideFunction("MEM_InitRepeat", () => { });
            vm.OverrideFunction("MEM_GetAddress_Init", () => { });
            vm.OverrideFunction<string>("MEM_GetCommandLine", () => string.Empty);

            // LeGo PermMem — enables recursive local variables on the calling function.
            // Full implementation needs current-PC access to find the calling symbol.
            vm.OverrideFunction("LOCALS", () =>
                LogWarningLimited("[LeGo] LOCALS() — recursive local variables not yet supported (needs PC access).", LogCat.ZenKit));

            SafeOverride<int>("FINAL", () =>
            {
                LogWarningLimited("[LeGo] FINAL() is not implemented.", LogCat.ZenKit);
                return 0;
            });

            // Loop control — requires unsafe_jump + PC access, not yet in the ZenKit C# API.
            // They take their arguments off the stack like the scripts declare them (repeat(var, limit), while(cond),
            // MEM_Goto(label)), otherwise every call leaves them behind.
            SafeOverride<int, int>("repeat", (_, _) =>
                WarnOnce("repeat", "repeat() loop control not implemented (needs unsafe_jump) - the body runs once."));
            SafeOverride<int>("while", _ =>
                WarnOnce("while", "while() loop control not implemented (needs unsafe_jump) - the body runs once."));
            SafeOverride<int>("mem_goto", _ =>
                WarnOnce("mem_goto", "mem_goto() not implemented (needs unsafe_jump)."));

            // Functions that patch assembly or need sorted NPC lists — safe to NOP
            SafeOverride<int, int>("WRITENOP", (_, _) => { });
            SafeOverride<string, int, int>("MEM_SETKEYS", (_, _, _) => { });
            SafeOverride("INIT_QUIVERS_ALWAYS", () => { });

            SafeOverride("_RENDER_INIT", () =>
                LogWarningLimited("[Ikarus] _RENDER_INIT — not implemented.", LogCat.ZenKit));

            // Patches asm code of zCView::PrintTimed* for text coloring — safe to ignore
            SafeOverride("PRINT_FIXPS", () => { });

            // Messages to the player ("... received", experience, log entry): PrintS, AI_PrintS, AI_PrintScreenS end here.
            SafeOverride<string, int>("PRINTS_EXT", (text, _) => PrintMessage(text));
            // The Chronicles Of Myrtana 2.0 (Gothic 2 mod): its own PrintS copy for "Quest started/done/failed".
            SafeOverride<string, int>("PRINTS_EXT_QUEST", (text, _) => PrintMessage(text));

            // Called by Ikarus startup; real init is handled through our overrides
            SafeOverride("MEM_InitAll", () => { });

            // ASM emulation: allocate a fake internal stack and wire up the symbol address
            SafeOverride("ASMINT_Init", AsmInt_Init);
            SafeOverride("ASMINT_MyExternal", () => { });
            SafeOverride("ASMINT_CallMyExternal", () =>
                WarnOnce("ASMINT_CallMyExternal", "ASMINT_CallMyExternal — CPU emulation not supported."));
        }

        private void AsmInt_Init()
        {
            const int stackSize = 1024 * 4;
            var stackAddr = _memory.Alloc(stackSize);

            var stackSym = _gameStateService.GothicVm.GetSymbolByName("ASMINT_InternalStack");
            if (stackSym?.Type == DaedalusDataType.Int)
                stackSym.SetInt(stackAddr, 0);

            var callTargetAddr = _memory.Alloc(4);
            var callTargetSym = _gameStateService.GothicVm.GetSymbolByName("ASMINT_CallTarget");
            if (callTargetSym?.Type == DaedalusDataType.Int)
                callTargetSym.SetInt(callTargetAddr, 0);
        }


        // ─────────────────────────────────────────────────────────────
        // Virtual memory: Alloc / Free / Realloc / Read / Write
        // ─────────────────────────────────────────────────────────────

        private void SetupMemoryFunctions()
        {
            var vm = _guard;

            vm.OverrideFunction<int, int>("MEM_Alloc", amount =>
            {
                if (amount <= 0)
                {
                    LogWarningLimited($"[Ikarus] MEM_Alloc: non-positive size {amount}.", LogCat.ZenKit);
                    return 0;
                }
                return _memory.Alloc(amount);
            });

            vm.OverrideFunction<int>("MEM_Free", address =>
            {
                if (!_memory.Free(address))
                    LogWarningLimited($"[Ikarus] MEM_Free(0x{address:X}): address not found in virtual heap.", LogCat.ZenKit);
            });

            // oldSize is part of the Ikarus signature but unused in our allocator
            vm.OverrideFunction<int, int, int, int>("MEM_Realloc", (address, _, newSize) =>
                _memory.Realloc(address, newSize));

            vm.OverrideFunction<int, int>("MEM_ReadInt", address => _memory.ReadInt(address));

            vm.OverrideFunction<int, int>("MEM_WriteInt", (address, value) =>
                _memory.WriteInt(address, value));

            vm.OverrideFunction<int, int, int>("MEM_CopyBytes", (src, dst, size) =>
                _memory.CopyBytes(src, dst, size));

            vm.OverrideFunction<string, int>("MEM_ReadString", address =>
                _memory.ReadString(address));

            SafeOverride<int, string>("MEM_WriteString", (address, value) => _memory.WriteString(address, value));
            SafeOverride<int, int>("MEM_ReadByte", address => _memory.ReadByte(address));
            SafeOverride<int, int>("MEM_WriteByte", (address, value) => _memory.WriteByte(address, value));
            SafeOverride<int, int>("MEM_Clear", (address, size) => _memory.Clear(address, size));
            SafeOverride<int, int, int>("MEM_SwapBytes", (first, second, size) => _memory.SwapBytes(first, second, size));
            // Milliseconds from the system's clock; LeGo's TimerGT stands still while the game is paused
            SafeOverride<int>("MEM_GetSystemTime", () => (int)(UnityEngine.Time.realtimeSinceStartupAsDouble * 1000));
            SafeOverride<int>("Timer", () => (int)(UnityEngine.Time.unscaledTimeAsDouble * 1000));
            SafeOverride<int>("TimerGT", () => (int)(UnityEngine.Time.timeAsDouble * 1000));
            // LeGo's hash tables: a CRC32 of the key in the original, any spread of the keys does
            SafeOverride<int, int>("HASH", key => key & int.MaxValue);
            SafeOverride<int, string>("BR_OPENFILE", _ => OpenLeGoSave());

            // Elements of a script array. The array is handed over as a variable, not as its value: it's taken off the
            // stack here, below the parameters.
            if (vm.GetSymbolByName("MEM_READSTATARR") is { Type: DaedalusDataType.Function, Size: 2 })
                vm.OverrideFunction<int, int>("MEM_READSTATARR", offset =>
                {
                    var array = _gameStateService.GothicVm.PopReference(out var start, out var owner);
                    return array == null ? 0 : _memory.ReadInt(_memory.AddressOf(array, start, owner) + 4 * offset);
                });
            if (vm.GetSymbolByName("MEM_WRITESTATARR") is { Type: DaedalusDataType.Function, Size: 3 })
                vm.OverrideFunction<int, int>("MEM_WRITESTATARR", (offset, value) =>
                {
                    var array = _gameStateService.GothicVm.PopReference(out var start, out var owner);
                    if (array != null)
                        _memory.WriteInt(_memory.AddressOf(array, start, owner) + 4 * offset, value);
                });

            SetupVariableAddresses();
        }

        /// <summary>
        /// DeveloperConfig.EnableIkarusMemory: _@(variable) is an address that reads and writes the variable. The Chronicles
        /// Of Myrtana hand every quest's state over like that: LOG_SetStatus(_@(MIS_Q101), ...). 0 otherwise.
        /// </summary>
        private void SetupVariableAddresses()
        {
            foreach (var name in new[] { "_@", "MEM_GetIntAddress" })
                OverrideAddressOf<int>(name);
            foreach (var name in new[] { "_@s", "MEM_GetStringAddress", "STR_GetAddress" })
                OverrideAddressOf<string>(name);
            foreach (var name in new[] { "_@f", "MEM_GetFloatAddress" })
                OverrideAddressOf<float>(name);
        }

        private void OverrideAddressOf<T>(string name)
        {
            var vm = _gameStateService.GothicVm;
            if (!_configService.Dev.EnableIkarusMemory)
            {
                SafeOverride<int, T>(name, _ =>
                {
                    WarnOnce(name, $"{name}() — variable address not supported (DeveloperConfig.EnableIkarusMemory).");
                    return 0;
                });
                return;
            }

            if (!vm.HasSignature(name, typeof(int), typeof(T)))
                return;

            // Declared with one parameter, but taken off the stack here: the variable, not its value.
            _guard.OverrideFunction(name, () =>
            {
                var symbol = vm.PopReference(out var element, out var owner);
                return symbol == null ? 0 : _memory.AddressOf(symbol, element, owner);
            });
        }


        // ─────────────────────────────────────────────────────────────
        // Pointer ↔ instance conversion and dynamic calls
        // ─────────────────────────────────────────────────────────────

        private void SetupDirectFunctions()
        {
            var vm = _guard;

            // MEM_PtrToInst / _^ — a script class over the memory at an address
            vm.OverrideFunction<DaedalusInstance, int>("MEM_PtrToInst", address => _memory.InstanceAt(address));
            vm.OverrideFunction<DaedalusInstance, int>("_^", address => _memory.InstanceAt(address));

            vm.OverrideFunction<int, int>("MEM_InstToPtr", GetInstanceAddress);

            vm.OverrideFunction<int, int>("MEM_AssignInst", (symId, address) =>
            {
                var sym = _gameStateService.GothicVm.GetSymbolByIndex(symId);
                if (sym == null || sym.Type != DaedalusDataType.Instance)
                {
                    LogWarningLimited($"[Ikarus] MEM_AssignInst: symbol {symId} is not an instance.", LogCat.ZenKit);
                    return;
                }
                _instancePtrMap[symId] = address;
                if (address != 0)
                    sym.SetInstance(_memory.InstanceAt(address));
            });

            // LeGo's create(instance): memory of the class' size with the instance's constructor run on it
            SafeOverride<int, int>("create", CreateInstance);
            SafeOverride<int, int>("sizeof", symId => (int)(GetClass(symId)?.ClassSize ?? 0));

            // DeveloperConfig.EnableIkarusFuncCalls: a "var func" parameter is the function's symbol index - no need for
            // Ikarus' stack reading, which fails here. The Chronicles Of Myrtana's quest event manager calls every
            // quest event with MEM_Call: none ran.
            if (_configService.Dev.EnableIkarusFuncCalls)
                SetupFuncCallFunctions();

            // MEM_GetFuncIdByOffset — the function that starts at a bytecode address (see MEM_GetFuncOffset)
            vm.OverrideFunction<int, int>("MEM_GetFuncIdByOffset", offset =>
            {
                var sym = _gameStateService.GothicVm.GetSymbolByAddress(offset);
                if (sym is { Type: DaedalusDataType.Function })
                    return sym.Index;

                WarnOnce($"MEM_GetFuncIdByOffset {offset}", $"MEM_GetFuncIdByOffset({offset}): no function there.");
                return -1;
            });

            // MEM_GetFuncID / MEM_GetFuncPtr / MEM_GetFuncOffset(var func f) — Ikarus reads the parser's symbol table
            // from engine memory for them, which we don't have. A func argument arrives as a symbol index.
            SafeOverride<int, int>("MEM_GetFuncID", GetFuncId);
            SafeOverride<int, int>("MEM_GetFuncPtr", symId => GetFuncAddress("MEM_GetFuncPtr", symId));
            SafeOverride<int, int>("MEM_GetFuncOffset", symId => GetFuncAddress("MEM_GetFuncOffset", symId));

            // MEM_FindParserSymbol / MEM_GetSymbolIndex(name) — a symbol's index, -1 if there is none
            SafeOverride<int, string>("MEM_FindParserSymbol", FindSymbolIndex);
            SafeOverride<int, string>("MEM_GetSymbolIndex", FindSymbolIndex);

            // MEM_CallByID — call a Daedalus function by symbol index
            vm.OverrideFunction<int>("MEM_CallByID", symId =>
            {
                var sym = _gameStateService.GothicVm.GetSymbolByIndex(symId);
                if (sym is not { Type: DaedalusDataType.Function })
                {
                    LogWarningLimited($"[Ikarus] MEM_CallByID({symId}): symbol is not callable.", LogCat.ZenKit);
                    return;
                }
                CallNested(sym);
            });

            // MEM_ArrayForeachCond (newer LeGo, e.g. The Chronicles Of Myrtana 2.0, a Gothic 2 mod): foreachHndl and
            // MEM_ArrayForeach end here. Its script needs recursive locals (LOCALS) and stack tricks - Anim8 never
            // ran, fades stayed black.
            SafeOverride<int, int, int>("MEM_ArrayForeachCond", ArrayForeachCond);
            // MEM_ArraySortFunc: Ikarus' quicksort calls the compare function through MEM_ReplaceFunc, with labels
            // and recursive locals - none of it works here, nothing was sorted.
            SafeOverride<int, int>("MEM_ArraySortFunc", ArraySortFunc);

            // MEM_CallByPtr — call a Daedalus function by its bytecode address
            vm.OverrideFunction<int>("MEM_CallByPtr", address =>
            {
                var sym = _gameStateService.GothicVm.GetSymbolByAddress(address);
                if (sym is not { Type: DaedalusDataType.Function })
                {
                    LogWarningLimited($"[Ikarus] MEM_CallByPtr(0x{address:X}): no callable symbol at that address.", LogCat.ZenKit);
                    return;
                }
                CallNested(sym);
            });

            // Raw stack push/pop. MEMINT_StackPushInt ("return val" - the value stays on the stack), MEMINT_PopString
            // and MEM_Pop*Result (a bare return of what is on the stack) are plain Daedalus that runs as is in our VM -
            // no override. Pushing a variable by its address isn't possible: take the argument, push nothing.
            // An override's return value stays on the stack.
            if (vm.GetSymbolByName("MEMINT_STACKPUSHINST") is { Type: DaedalusDataType.Function, Size: 1 })
                vm.OverrideFunction<DaedalusInstance, int>("MEMINT_STACKPUSHINST", symId =>
                    _gameStateService.GothicVm.GetSymbolByIndex(symId)?.GetInstance());
            SafeOverride<int>("memint_stackpushvar", _ =>
                WarnOnce("memint_stackpushvar", "memint_stackpushvar — raw variable push not supported."));
        }


        // ─────────────────────────────────────────────────────────────
        // Math: float-as-int (IEEE 754 bit reinterpretation)
        // ─────────────────────────────────────────────────────────────

        private void SetupMathFunctions()
        {
            var vm = _guard;

            // MKF: int → float bits (treat the int value as a float and return its bit pattern)
            vm.OverrideFunction<int, int>("MKF", v => BitConverter.SingleToInt32Bits((float)v));

            // TRUNCF/ROUNDF: float bits → truncate/round → return as plain int (not bits)
            vm.OverrideFunction<int, int>("TRUNCF", v =>
                (int)MathF.Truncate(BitConverter.Int32BitsToSingle(v)));

            vm.OverrideFunction<int, int>("ROUNDF", v =>
                (int)MathF.Round(BitConverter.Int32BitsToSingle(v)));

            vm.OverrideFunction<int, int, int>("ADDF", (a, b) =>
                BitConverter.SingleToInt32Bits(
                    BitConverter.Int32BitsToSingle(a) + BitConverter.Int32BitsToSingle(b)));

            vm.OverrideFunction<int, int, int>("SUBF", (a, b) =>
                BitConverter.SingleToInt32Bits(
                    BitConverter.Int32BitsToSingle(a) - BitConverter.Int32BitsToSingle(b)));

            vm.OverrideFunction<int, int, int>("MULF", (a, b) =>
                BitConverter.SingleToInt32Bits(
                    BitConverter.Int32BitsToSingle(a) * BitConverter.Int32BitsToSingle(b)));

            vm.OverrideFunction<int, int, int>("DIVF", (a, b) =>
            {
                var fb = BitConverter.Int32BitsToSingle(b);
                if (fb == 0f)
                {
                    Logger.LogError("[Ikarus] DIVF: division by zero.", LogCat.ZenKit);
                    return 0;
                }
                return BitConverter.SingleToInt32Bits(BitConverter.Int32BitsToSingle(a) / fb);
            });
        }


        // ─────────────────────────────────────────────────────────────
        // Strings
        // ─────────────────────────────────────────────────────────────

        private void SetupStringFunctions()
        {
            var vm = _guard;

            vm.OverrideFunction<string, string, int, int>("STR_SubStr", (str, start, count) =>
            {
                if (start < 0 || count < 0)
                {
                    Logger.LogError("[Ikarus] STR_SubStr: start and count must not be negative.", LogCat.ZenKit);
                    return string.Empty;
                }
                if (start >= str.Length)
                {
                    Logger.LogError("[Ikarus] STR_SubStr: start lies beyond end of string.", LogCat.ZenKit);
                    return string.Empty;
                }
                return str.Substring(start, Math.Min(count, str.Length - start));
            });

            vm.OverrideFunction<string, string>("STR_Upper", str => str.ToUpperInvariant());

            // These fill a string by its address or call the engine - both don't work in scripts here
            SafeOverride<int, string, string>("STR_Compare", (first, second) =>
                Math.Sign(string.CompareOrdinal(first, second)));
            SafeOverride<string, int>("STR_FromChar", address => _memory.ReadString(address));
            SafeOverride<int, string, string>("STR_SplitCount", (text, separator) =>
                separator.Length == 1 ? text.Split(separator[0]).Length : 0);
            SafeOverride<string, string, string, int>("STR_Split", (text, separator, index) =>
            {
                var parts = separator.Length == 1 ? text.Split(separator[0]) : Array.Empty<string>();
                return index >= 0 && index < parts.Length ? parts[index] : string.Empty;
            });

            // SB_TOSTRING — LeGo StringBuilder: _SB_CURRENT holds a pointer to a {ptr, len, cap} struct
            SafeOverride<string>("SB_TOSTRING", () =>
            {
                var sbSym = _gameStateService.GothicVm.GetSymbolByName("_SB_CURRENT");
                if (sbSym?.Type != DaedalusDataType.Int)
                    return string.Empty;

                var ptr = sbSym.GetInt(0);
                if (ptr == 0)
                    return string.Empty;

                var dataPtr = _memory.ReadInt(ptr);
                var len = _memory.ReadInt(ptr + 4);
                if (dataPtr == 0 || len <= 0)
                    return string.Empty;

                return _memory.ReadBytes(dataPtr, len);
            });
        }


        // ─────────────────────────────────────────────────────────────
        // Gothic.ini / mod config bridge
        // ─────────────────────────────────────────────────────────────

        private void SetupConfigFunctions()
        {
            var vm = _guard;

            // Section is ignored since our config is a flat key→value dictionary. Options VR can't use are off for
            // the scripts (KmLibEmulationDomain).
            vm.OverrideFunction<string, string, string>("MEM_GetGothOpt", (_, key) =>
                _kmLib.TryGetForcedOption(key, out var forced)
                    ? forced
                    : _configService.Gothic.GetString(key, string.Empty));

            // Ikarus: MEM_SetGothOpt(var string sectionname, var string optionname, var string value).
            // Stored as given (like zCOption) and written into Gothic.ini, a missing key is created there.
            vm.OverrideFunction<string, string, string>("MEM_SetGothOpt", (section, key, value) =>
            {
                // Some mods set their options again and again: only a change touches the file.
                if (_configService.Gothic.GetString(key, null) == value)
                    return;

                Logger.Log($"[Ikarus] MEM_SetGothOpt([{section}] {key}={value})", LogCat.ZenKit);
                _configService.Gothic.SetString(section, key, value);
            });

            vm.OverrideFunction<int, string>("MEM_GothOptSectionExists", section =>
            {
                // We have no section-level metadata; return true to prevent mod fallback paths
                LogWarningLimited($"[Ikarus] MEM_GothOptSectionExists({section}) — section granularity not supported, returning true.", LogCat.ZenKit);
                return 1;
            });

            vm.OverrideFunction<int, string, string>("MEM_GothOptExists", (section, key) =>
            {
                // Fake Union activation so Ikarus skips unpatched-G2 workarounds
                if (section == "INTERNAL" && key == "UnionActivated")
                    return 1;

                return string.IsNullOrEmpty(_configService.Gothic.GetString(key, null)) ? 0 : 1;
            });

            vm.OverrideFunction<string, string, string>("MEM_GetModOpt", (section, key) =>
            {
                LogWarningLimited($"[Ikarus] MEM_GetModOpt({section}, {key}) — not supported.", LogCat.ZenKit);
                return string.Empty;
            });

            vm.OverrideFunction<int, string>("MEM_ModOptSectionExists", section =>
            {
                LogWarningLimited($"[Ikarus] MEM_ModOptSectionExists({section}) — not supported.", LogCat.ZenKit);
                return 0;
            });

            vm.OverrideFunction<int, string, string>("MEM_ModOptExists", (section, key) =>
            {
                LogWarningLimited($"[Ikarus] MEM_ModOptExists({section}, {key}) — not supported.", LogCat.ZenKit);
                return 0;
            });
        }


        // ─────────────────────────────────────────────────────────────
        // Diagnostics: stack trace, ZSpy output, function replacement
        // ─────────────────────────────────────────────────────────────

        private void SetupDiagnosticFunctions()
        {
            var vm = _guard;

            // Ikarus prints it with every MEM_Warn/MEM_Error (whose text arrives through MEM_SendToSpy).
            vm.OverrideFunction("MEM_PrintStackTrace", PrintStackTrace);

            vm.OverrideFunction<int, string>("MEM_SendToSpy", (channel, message) =>
                Logger.Log($"[zSpy ch{channel}] {message}", LogCat.ZenKit));

            // MEM_ReplaceFunc — runtime function redirection; not supported, log the attempt
            vm.OverrideFunction<int, int>("MEM_ReplaceFunc", (destSymId, srcSymId) =>
            {
                var dest = _gameStateService.GothicVm.GetSymbolByIndex(destSymId);
                var src = _gameStateService.GothicVm.GetSymbolByIndex(srcSymId);
                LogWarningLimited(
                    $"[Ikarus] MEM_ReplaceFunc({dest?.Name ?? $"#{destSymId}"} → {src?.Name ?? $"#{srcSymId}"}) — runtime function replacement not supported.",
                    LogCat.ZenKit);
            });
        }


        // ─────────────────────────────────────────────────────────────
        // Hook engine, console registration, WP teleport
        // ─────────────────────────────────────────────────────────────

        private void SetupHookEngineFunctions()
        {
            // HookEngineI — patches a native code address; not applicable in Gothic Unity
            SafeOverride<int, int, int>("HookEngineI", (address, _, funcSymId) =>
                RegisterEngineHook("HookEngineI", address, GetFunctionName(funcSymId)));

            // DeveloperConfig.EnableHookEngineRegistry: the other hook functions are registered instead of run. LeGo's
            // HookEngineF went through MEM_GetFuncID, which fails here - the error ended the whole INIT_GLOBAL of
            // The Chronicles Of Myrtana (INIT_ALWAYS and its quest event manager never ran).
            if (_configService.Dev.EnableHookEngineRegistry)
                SetupHookEngineRegistry();

            SafeOverride<string>("LOG_MOVETOTOP", topic =>
                LogWarningLimited($"[LeGo] LOG_MOVETOTOP({topic}) — not implemented.", LogCat.ZenKit));

            // DeveloperConfig.EnableIkarusTeleportNpcToWp: TeleportNpcToWp(npc, wp) beams the NPC right away (Ikarus:
            // oCNpc::BeamTo). The Chronicles Of Myrtana calls it 2728 times: the start on the ship, fast travel,
            // cutscenes. Stubbed otherwise.
            if (_configService.Dev.EnableIkarusTeleportNpcToWp)
            {
                if (HasParameters("TELEPORTNPCTOWP", 2))
                    SafeOverride<int, string>("TELEPORTNPCTOWP", TeleportNpcToWp);
            }
            else
            {
                SafeOverride<int, string>("TELEPORTNPCTOWP", (npcSymId, wpName) =>
                    LogWarningLimited($"[Ikarus] TELEPORTNPCTOWP(#{npcSymId}, {wpName}) — not yet implemented.",
                        LogCat.ZenKit));
            }
        }

        /// <param name="npcIndex">The NPC's symbol: the function is declared with "var int npcInstance" and asks
        /// Hlp_GetNpc itself. Taken as an NpcInstance it was always null - nobody was ever moved.</param>
        private void TeleportNpcToWp(int npcIndex, string waypointName)
        {
            var npc = _gameStateService.GothicVm.GetSymbolByIndex(npcIndex)?.GetInstance() as NpcInstance;
            var container = npc?.GetUserData();
            // Resolved when called - injected, these services closed a DI cycle through VmExternalService.
            var waypoint = ReflexProjectInstaller.DIContainer.Resolve<WayNetService>().GetWayNetPoint(waypointName);
            if (container == null || waypoint == null)
            {
                LogWarningLimited($"[Ikarus] TeleportNpcToWp({npc?.GetName(NpcNameSlot.Slot0) ?? "null"}, " +
                                  $"{waypointName}): {(container == null ? "NPC" : "waypoint")} not found.", LogCat.ZenKit);
                return;
            }

            if (container.PrefabProps != null && container.PrefabProps.IsHero())
            {
                ReflexProjectInstaller.DIContainer.Resolve<ContextInteractionService>()
                    .TeleportPlayerTo(waypoint.Position, waypoint.Rotation);
                Logger.Log($"[Ikarus] TeleportNpcToWp: hero -> {waypointName}", LogCat.ZenKit);
            }
            else if (container.Go != null)
            {
                container.Go.transform.SetPositionAndRotation(waypoint.Position, waypoint.Rotation);
                // A waypoint isn't as high above the floor as the NPC's root: feet in the floor, he fell through it.
                container.PrefabProps?.AnimationSystem?.SnapToGround();
                // His next walk starts here (GoToWp), not at the waypoint he was beamed away from.
                container.Props.CurrentWayPoint = waypoint as Models.Vob.WayNet.WayPoint;
                Logger.Log($"[Ikarus] TeleportNpcToWp: {npc.GetName(NpcNameSlot.Slot0)} -> {waypointName}", LogCat.ZenKit);
            }
        }


        /// <summary>
        /// LeGo's PrintS: each message moves the older ones up. Here a new one gets the next line above those still shown.
        /// </summary>
        private void PrintMessage(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            if (Time.time > _messagesEndTime)
                _messageLine = 0;
            _messagesEndTime = Time.time + _messageSeconds;
            GlobalEventDispatcher.PrintScreen.Invoke(new PrintScreenMessage(text, PrintScreenMessage.Centered,
                _messageBottom - _messageLine * _messageLineHeight, _messageFont, _messageSeconds));
            _messageLine = (_messageLine + 1) % _maxMessageLines;
            Logger.Log($"[LeGo] Message: {text}", LogCat.Dialog);
        }

        private void SetupHookEngineRegistry()
        {
            var vm = _gameStateService.GothicVm;
            if (HasParameters("HOOKENGINEF", 3))
                vm.OverrideFunction<int, int, int>("HOOKENGINEF", (address, _, function) =>
                    RegisterEngineHook("HookEngineF", address, GetFunctionName(function)));
            if (HasParameters("HOOKENGINE", 3))
                vm.OverrideFunction<int, int, string>("HOOKENGINE", (address, _, function) =>
                    RegisterEngineHook("HookEngine", address, function));
            if (HasParameters("HOOKENGINES", 3))
                vm.OverrideFunction<int, int, string>("HOOKENGINES", (address, _, function) =>
                    RegisterEngineHook("HookEngineS", address, function));
            if (HasParameters("REPLACEENGINEFUNC", 3))
                vm.OverrideFunction<int, int, string>("REPLACEENGINEFUNC", (address, _, function) =>
                    RegisterEngineHook("ReplaceEngineFunc", address, function));
            if (HasParameters("REPLACEENGINEFUNCF", 3))
                vm.OverrideFunction<int, int, int>("REPLACEENGINEFUNCF", (address, _, function) =>
                    RegisterEngineHook("ReplaceEngineFuncF", address, GetFunctionName(function)));
            if (HasParameters("REPLACEENGINEFUNCI", 3))
                vm.OverrideFunction<int, int, int>("REPLACEENGINEFUNCI", (address, _, function) =>
                    RegisterEngineHook("ReplaceEngineFuncI", address, GetFunctionName(function)));
            if (HasParameters("DISABLEENGINEFUNC", 2))
                vm.OverrideFunction<int, int>("DISABLEENGINEFUNC", (address, _) =>
                    RegisterEngineHook("DisableEngineFunc", address, string.Empty));

            if (HasParameters("ISHOOKED", 1))
                vm.OverrideFunction<int, int>("ISHOOKED", address => _engineHooks.ContainsKey(address) ? 1 : 0);
            if (HasParameters("ISHOOK", 2))
                vm.OverrideFunction<int, int, string>("ISHOOK", (address, function) => IsHooked(address, function));
            if (HasParameters("ISHOOKF", 2))
                vm.OverrideFunction<int, int, int>("ISHOOKF", (address, function) =>
                    IsHooked(address, GetFunctionName(function)));
            if (HasParameters("ISHOOKI", 2))
                vm.OverrideFunction<int, int, int>("ISHOOKI", (address, function) =>
                    IsHooked(address, GetFunctionName(function)));

            if (HasParameters("REMOVEHOOK", 3))
                vm.OverrideFunction<int, int, string>("REMOVEHOOK", (address, _, function) =>
                    RemoveEngineHook(address, function));
            if (HasParameters("REMOVEHOOKF", 3))
                vm.OverrideFunction<int, int, int>("REMOVEHOOKF", (address, _, function) =>
                    RemoveEngineHook(address, GetFunctionName(function)));
            if (HasParameters("REMOVEHOOKI", 3))
                vm.OverrideFunction<int, int, int>("REMOVEHOOKI", (address, _, function) =>
                    RemoveEngineHook(address, GetFunctionName(function)));
        }

        private void RegisterEngineHook(string api, int address, string function)
        {
            if (!_engineHooks.TryGetValue(address, out var functions))
                _engineHooks[address] = functions = new List<string>();
            if (functions.Contains(function, StringComparer.OrdinalIgnoreCase))
                return;
            functions.Add(function);
            Logger.Log($"[LeGo] {api}(0x{address:X}) -> {function} registered (engine hooks don't run in Gothic Unity)",
                LogCat.ZenKit);
        }

        /// <summary>
        /// The menu closed: like the engine's CGameManager::ApplySomeSettings, the functions hooked there run, so an
        /// option changed in our menu applies right away - before, only at the next game start or load (the scripts
        /// read their options once, INIT_GAMESTART). Only while a game runs: the hooks touch the hero's world.
        /// </summary>
        private void RunApplySettingsHooks()
        {
            var vm = _gameStateService.GothicVm;
            if (vm?.GlobalHero == null)
                return;

            var count = 0;
            foreach (var address in _applySettingsHookAddresses)
            {
                if (!_engineHooks.TryGetValue(address, out var functions))
                    continue;

                foreach (var function in functions.ToList())
                {
                    if (vm.GetSymbolByName(function) is not { Type: DaedalusDataType.Function, Size: 0 } symbol)
                        continue;
                    try
                    {
                        vm.Call(symbol.Index);
                        count++;
                    }
                    catch (Exception e)
                    {
                        Logger.LogError($"[LeGo] ApplySomeSettings hook {function} failed: {e.Message}", LogCat.ZenKit);
                    }
                }
            }

            if (count > 0)
                Logger.Log($"[LeGo] Menu closed - {count} ApplySomeSettings hooks ran (options read again).",
                    LogCat.ZenKit);
        }

        private int IsHooked(int address, string function)
        {
            return _engineHooks.TryGetValue(address, out var functions) &&
                   functions.Contains(function, StringComparer.OrdinalIgnoreCase) ? 1 : 0;
        }

        private void RemoveEngineHook(int address, string function)
        {
            if (_engineHooks.TryGetValue(address, out var functions))
                functions.RemoveAll(f => f.EqualsIgnoreCase(function));
        }


        /// <summary>
        /// The address behind an instance variable: the memory it was made from. NPCs, items, ... of the game have none
        /// in scripts' memory - each variable gets a stable one, what scripts read there is 0.
        /// </summary>
        private int GetInstanceAddress(int symbolIndex)
        {
            var instance = _gameStateService.GothicVm.GetSymbolByIndex(symbolIndex)?.GetInstance();
            var classSymbol = GetClass(symbolIndex);
            if (instance != null && classSymbol != null &&
                _gameStateService.GothicVm.GetSymbolByIndex(classSymbol.Index + 1) is { IsMember: true } firstField &&
                _memory.TryGetAddress(instance, firstField, out var address))
                return address;

            if (instance is { Type: DaedalusInstanceType.Item })
                return _memory.AddressOfItem(instance);

            if (!_instancePtrMap.TryGetValue(symbolIndex, out address))
                _instancePtrMap[symbolIndex] = address = _memory.Alloc(4);
            return address;
        }

        private int CreateInstance(int symbolIndex)
        {
            var vm = _gameStateService.GothicVm;
            var symbol = vm.GetSymbolByIndex(symbolIndex);
            var classSymbol = GetClass(symbolIndex);
            if (symbol is not { Type: DaedalusDataType.Instance } || classSymbol == null)
            {
                LogWarningLimited($"[LeGo] create(#{symbolIndex}): no instance.", LogCat.ZenKit);
                return 0;
            }

            var address = _memory.Alloc((int)classSymbol.ClassSize);
            symbol.SetInstance(_memory.InstanceAt(address));
            var constructor = vm.GetSymbolByName(IkarusLoopCompiler.GetConstructorFunction(symbolIndex));
            if (constructor != null)
                vm.CallByIndexWithOverrides(constructor.Index);
            return address;
        }

        private DaedalusSymbol GetClass(int symbolIndex)
        {
            var vm = _gameStateService.GothicVm;
            var symbol = vm.GetSymbolByIndex(symbolIndex);
            while (symbol != null && symbol.Type != DaedalusDataType.Class)
                symbol = symbol.Parent < 0 ? null : vm.GetSymbolByIndex(symbol.Parent);
            return symbol;
        }

        private void SetupFuncCallFunctions()
        {
            var vm = _gameStateService.GothicVm;
            if (HasParameters("MEM_GETFUNCID", 1))
                vm.OverrideFunction<int, int>("MEM_GETFUNCID", ResolveFunction);
            if (HasParameters("MEM_GETFUNCPTR", 1))
                vm.OverrideFunction<int, int>("MEM_GETFUNCPTR", function => GetFunctionAddress(function));
            if (HasParameters("MEM_GETFUNCOFFSET", 1))
                vm.OverrideFunction<int, int>("MEM_GETFUNCOFFSET", function => GetFunctionAddress(function));
            if (HasParameters("MEM_CALL", 1))
                vm.OverrideFunction<int>("MEM_CALL", CallFunction);
            if (HasParameters("MEM_CALLBYSTRING", 1))
                vm.OverrideFunction<string>("MEM_CALLBYSTRING", name =>
                {
                    var symbol = vm.GetSymbolByName(name);
                    if (symbol != null)
                        CallFunction(symbol.Index);
                    else
                        LogWarningLimited($"[Ikarus] MEM_CallByString({name}): no such function.", LogCat.ZenKit);
                });
            if (HasParameters("MEM_FINDPARSERSYMBOL", 1))
                vm.OverrideFunction<int, string>("MEM_FINDPARSERSYMBOL", name => vm.GetSymbolByName(name)?.Index ?? -1);
            if (HasParameters("MEM_GETSYMBOLINDEX", 1))
                vm.OverrideFunction<int, string>("MEM_GETSYMBOLINDEX", name => vm.GetSymbolByName(name)?.Index ?? -1);
        }

        private int GetFunctionAddress(int symbolIndex)
        {
            var symbol = _gameStateService.GothicVm.GetSymbolByIndex(ResolveFunction(symbolIndex));
            return symbol is { Type: DaedalusDataType.Function } ? symbol.Address : 0;
        }

        /// <summary>
        /// A script function called by a script through us. Functions calling each other without an end overflow our
        /// stack, which ends the whole program (Mono can't go on after that) - stop long before.
        /// </summary>
        private void CallNested(DaedalusSymbol function)
        {
            if (_nestedCalls >= _maxNestedCalls)
            {
                WarnOnce($"Nested {function.Name}", $"{function.Name} is called {_maxNestedCalls} levels deep - stopped.");
                return;
            }

            _nestedCalls++;
            try
            {
                var vm = _gameStateService.GothicVm;
                // A function with parameters finds its arguments on the VM stack, pushed by the script - only the
                // script body can take them from there.
                if (function.Size == 0)
                    vm.CallByIndexWithOverrides(function.Index);
                else
                    vm.Call(function.Index);
            }
            finally
            {
                _nestedCalls--;
            }
        }

        /// <summary>
        /// Calls fnc(element) for every element of the zCArray at stream for which cond(element) is true, over a copy
        /// (fnc may change the array). A fnc returning rBreak stops.
        /// </summary>
        private void ArrayForeachCond(int stream, int fnc, int cond)
        {
            var vm = _gameStateService.GothicVm;
            var function = GetFuncId(fnc) is var f and >= 0 ? vm.GetSymbolByIndex(f) : null;
            var condition = GetFuncId(cond) is var c and >= 0 ? vm.GetSymbolByIndex(c) : null;
            if (stream == 0 || function is not { Type: DaedalusDataType.Function, Size: 1 } ||
                condition is not { Type: DaedalusDataType.Function, Size: 1, HasReturn: true })
            {
                LogWarningLimited($"[LeGo] MEM_ArrayForeachCond({function?.Name}, {condition?.Name}): not callable.",
                    LogCat.ZenKit);
                return;
            }
            if (_nestedCalls >= _maxNestedCalls)
            {
                WarnOnce($"Nested {function.Name}", $"{function.Name} is called {_maxNestedCalls} levels deep - stopped.");
                return;
            }

            var arrayOffset = (int)vm.GetSymbolByName("ZCARRAY.ARRAY").OffsetAsMember;
            var countOffset = (int)vm.GetSymbolByName("ZCARRAY.NUMINARRAY").OffsetAsMember;
            var array = _memory.ReadInt(stream + arrayOffset);
            var elements = new int[Math.Max(0, _memory.ReadInt(stream + countOffset))];
            for (var i = 0; i < elements.Length; i++)
                elements[i] = _memory.ReadInt(array + i * 4);
            var breakValue = vm.GetSymbolByName("RBREAK")?.GetInt(0) ?? -42;

            _nestedCalls++;
            try
            {
                foreach (var element in elements)
                {
                    if (vm.CallByIndexWithOverridesReturning<int, int>(condition.Index, element) == 0)
                        continue;
                    if (!function.HasReturn)
                        vm.CallByIndexWithOverrides(function.Index, element);
                    else if (vm.CallByIndexWithOverridesReturning<int, int>(function.Index, element) == breakValue)
                        break;
                }
            }
            finally
            {
                _nestedCalls--;
            }
        }

        /// <summary>
        /// Sorts the zCArray at stream by fnc(a, b): below 0 a comes first, above 0 b, like Ikarus' quicksort. Stable,
        /// so equal elements keep their order.
        /// </summary>
        private void ArraySortFunc(int stream, int fnc)
        {
            var vm = _gameStateService.GothicVm;
            var function = GetFuncId(fnc) is var f and >= 0 ? vm.GetSymbolByIndex(f) : null;
            if (stream == 0 || function is not { Type: DaedalusDataType.Function, Size: 2, HasReturn: true })
            {
                LogWarningLimited($"[Ikarus] MEM_ArraySortFunc({function?.Name ?? fnc.ToString()}): not callable.",
                    LogCat.ZenKit);
                return;
            }

            var array = _memory.ReadInt(stream + (int)vm.GetSymbolByName("ZCARRAY.ARRAY").OffsetAsMember);
            var count = _memory.ReadInt(stream + (int)vm.GetSymbolByName("ZCARRAY.NUMINARRAY").OffsetAsMember);
            var elements = new int[Math.Max(0, count)];
            for (var i = 0; i < elements.Length; i++)
                elements[i] = _memory.ReadInt(array + i * 4);

            // The script body: a call by index doesn't run overrides, and fnc is the mod's own function.
            var order = Comparer<int>.Create((a, b) => Math.Sign(vm.Call<int, int, int>(function.Index, a, b)));
            var sorted = elements.OrderBy(element => element, order).ToArray();
            for (var i = 0; i < sorted.Length; i++)
                _memory.WriteInt(array + i * 4, sorted[i]);
        }

        private void CallFunction(int symbolIndex)
        {
            symbolIndex = ResolveFunction(symbolIndex);
            var symbol = _gameStateService.GothicVm.GetSymbolByIndex(symbolIndex);
            if (symbol is not { Type: DaedalusDataType.Function })
            {
                LogWarningLimited($"[Ikarus] MEM_Call(#{symbolIndex}): symbol is not callable.", LogCat.ZenKit);
                return;
            }
            CallNested(symbol);
        }

        /// <summary>
        /// Ikarus warnings repeat every frame in mods (see Logger.ShouldLogRepeated).
        /// </summary>
        private static void LogWarningLimited(string message, LogCat cat)
        {
            if (Logger.ShouldLogRepeated(ref message))
                Logger.LogWarning(message, cat);
        }


        // ─────────────────────────────────────────────────────────────
        // FrameFunctions (LeGo: functions called every frame / every n ms)
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// DeveloperConfig.EnableLeGoFrameFunctions: FF_* run by VmLeGoFrameFunctionsDomain (see there). Only for scripts
        /// with LeGo's FrameFunctions - vanilla G1/G2 have none.
        /// </summary>
        private void SetupFrameFunctions()
        {
            var vm = _gameStateService.GothicVm;
            if (!_configService.Dev.EnableLeGoFrameFunctions || vm.GetSymbolByName("FF_APPLYEXTDATA") == null)
                return;

            _frameFunctions = new VmLeGoFrameFunctionsDomain(_kmLib);
            _frameFunctions.Init();
            var ff = _frameFunctions;

            // FF_Apply*(function [, delay, cycles] [, data]); "Once": not if already scheduled; "GT": game time.
            foreach (var isGameTime in new[] { false, true })
            {
                var gt = isGameTime ? "GT" : "";
                foreach (var isOnce in new[] { false, true })
                {
                    var once = isOnce ? "ONCE" : "";
                    var gameTime = isGameTime;
                    var onlyOnce = isOnce;

                    var name = $"FF_APPLY{once}{gt}";
                    if (HasParameters(name, 1))
                        vm.OverrideFunction<int>(name, f => ff.Apply(ResolveFunction(f), 0, -1, gameTime, onlyOnce, false, 0, name));
                    var extName = $"FF_APPLY{once}EXT{gt}";
                    if (HasParameters(extName, 3))
                        vm.OverrideFunction<int, int, int>(extName, (f, delay, cycles) =>
                            ff.Apply(ResolveFunction(f), delay, cycles, gameTime, onlyOnce, false, 0, extName));
                    var dataName = $"FF_APPLY{once}DATA{gt}";
                    if (HasParameters(dataName, 2))
                        vm.OverrideFunction<int, int>(dataName, (f, data) =>
                            ff.Apply(ResolveFunction(f), 0, -1, gameTime, onlyOnce, true, data, dataName));
                    var extDataName = $"FF_APPLY{once}EXTDATA{gt}";
                    if (HasParameters(extDataName, 4))
                        vm.OverrideFunction<int, int, int, int>(extDataName, (f, delay, cycles, data) =>
                            ff.Apply(ResolveFunction(f), delay, cycles, gameTime, onlyOnce, true, data, extDataName));
                }
            }

            if (HasParameters("FF_ACTIVE", 1))
                vm.OverrideFunction<int, int>("FF_ACTIVE", f => ff.IsActive(ResolveFunction(f)) ? 1 : 0);
            if (HasParameters("FF_ACTIVEDATA", 2))
                vm.OverrideFunction<int, int, int>("FF_ACTIVEDATA", (f, data) => ff.IsActive(ResolveFunction(f), true, data) ? 1 : 0);
            if (HasParameters("FF_REMOVE", 1))
                vm.OverrideFunction<int>("FF_REMOVE", f => ff.Remove(ResolveFunction(f), false));
            if (HasParameters("FF_REMOVEALL", 1))
                vm.OverrideFunction<int>("FF_REMOVEALL", f => ff.Remove(ResolveFunction(f), true));
            if (HasParameters("FF_REMOVEDATA", 2))
                vm.OverrideFunction<int, int>("FF_REMOVEDATA", (f, data) => ff.Remove(ResolveFunction(f), false, true, data));

            Logger.Log("[LeGo] FrameFunctions run in C#", LogCat.ZenKit);
        }

        /// <summary>
        /// Only replace a script function with the parameters we expect - a different signature breaks the VM's stack.
        /// </summary>
        private bool HasParameters(string name, int count)
        {
            var symbol = _gameStateService.GothicVm.GetSymbolByName(name);
            if (symbol == null)
                return false;
            if (symbol.Size == count)
                return true;
            LogWarningLimited($"[LeGo] {name} has {symbol.Size} parameters, expected {count} - not replaced.",
                LogCat.ZenKit);
            return false;
        }

        private string GetFunctionName(int symbolIndex)
        {
            symbolIndex = ResolveFunction(symbolIndex);
            return _gameStateService.GothicVm.GetSymbolByIndex(symbolIndex)?.Name ?? $"#{symbolIndex}";
        }

        /// <summary>
        /// A function passed on through a "var func" variable (CallAfterWorldLoaded(var func function) ->
        /// FF_ApplyOnceExtGT(function, ...)) arrives as that variable's symbol - the function is its value.
        /// </summary>
        private int ResolveFunction(int symbolIndex)
        {
            var vm = _gameStateService.GothicVm;
            for (var depth = 0; depth < 4; depth++)
            {
                var symbol = vm.GetSymbolByIndex(symbolIndex);
                if (symbol is not { Type: DaedalusDataType.Function } || symbol.IsConst)
                    return symbolIndex;
                try
                {
                    symbolIndex = symbol.GetInt(0);
                }
                catch (Exception)
                {
                    return symbolIndex;
                }
            }
            return symbolIndex;
        }


        /// <summary>
        /// Npc_ChangeArmor, Npc_ChangeFace (Chronicles): they read the NPC's body out of the engine's memory (oCNpc) to call
        /// Mdl_SetVisualBody with it. The exception ended the whole quest event manager - Jorn never talked again.
        /// Npc_ChangeArmor also keeps the armor in AIV_ArmorRefresh for B_RefreshAtInsert, like the script. Only script
        /// calls (the VM's call instruction) come here - ZenKit's Call() from C# runs the script's own code, which still
        /// can't read the oCNpc.
        /// </summary>
        private void SetupVisualFunctions()
        {
            SafeOverride<NpcInstance, int>("NPC_CHANGEARMOR", (npc, armor) =>
            {
                ChangeBody(npc, body =>
                {
                    body.Armor = armor;
                    return body;
                });
                npc?.SetAiVar(_armorRefreshAiVar, armor);
            });
            SafeOverride<NpcInstance, int>("NPC_CHANGEFACE", (npc, headTexture) => ChangeBody(npc, body =>
            {
                body.HeadTexNr = headTexture;
                // 0 takes the armor off in the script's call, but the engine keeps it - like no armor given.
                body.Armor = -1;
                return body;
            }));
        }

        private static void ChangeBody(NpcInstance npc, Func<ExtSetVisualBodyData, ExtSetVisualBodyData> change)
        {
            var props = npc?.GetUserData()?.Props;
            if (props == null)
            {
                Logger.LogWarning("[Ikarus] Armor or face of an NPC that isn't in the world not changed.", LogCat.ZenKit);
                return;
            }

            var body = change(props.BodyData);
            body.Npc = npc;
            // Resolved when called - injected, these services closed a DI cycle through VmExternalService.
            ReflexProjectInstaller.DIContainer.Resolve<NpcService>().ExtSetVisualBody(body);
        }

        // ─────────────────────────────────────────────────────────────
        // Trialoge (LeGo multi-NPC dialogue system)
        // ─────────────────────────────────────────────────────────────

        private void SetupTrialogeFunctions()
        {
            // Resolved when called, see below.
            SafeOverride<NpcInstance, int>("EquipWeapon", (npc, item) =>
                ReflexProjectInstaller.DIContainer.Resolve<NpcInventoryService>().ExtEquipItem(npc, item));
            if (HasParameters("CHANGEVOBCOLLISION", 5))
                _gameStateService.GothicVm.OverrideFunction<string, int, int, int, int>("CHANGEVOBCOLLISION",
                    (name, _, collStatic, collDynamic, isVisible) =>
                        ReflexProjectInstaller.DIContainer.Resolve<VobService>().Visibility
                            .SetState(name, collStatic != 0 || collDynamic != 0, isVisible != 0));
            // Pointers to engine objects: none. Scripts that read one get zeros.
            SafeOverride<int, string>("MEM_SearchVobByName", name =>
            {
                WarnOnce($"SearchVob {name}", $"MEM_SearchVobByName({name}): no engine objects - null.");
                return 0;
            });

            // Resolved when called - injected, the dialogs closed a DI cycle through VmExternalService.
            static TrialogueDomain Trialogue() =>
                ReflexProjectInstaller.DIContainer.Resolve<DialogService>().Trialogue;

            SafeOverride<NpcInstance>("TRIA_Invite", npc => Trialogue().Invite(npc));
            SafeOverride("TRIA_Start", () => Trialogue().Start(true));
            SafeOverride<int>("TRIA_StartExt", isTurning => Trialogue().Start(isTurning != 0));
            SafeOverride<NpcInstance>("TRIA_Next", npc => Trialogue().Next(npc));
            SafeOverride("TRIA_Finish", () => Trialogue().Finish());
            // The speakers wait for each other by themselves (TrialogueWait)
            SafeOverride("TRIA_Wait", () => { });
            SafeOverride("TRIA_Barrier", () => { });
        }


        /// <summary>
        /// The function a func argument means: a function itself, or a func variable/parameter that holds one
        /// (Ikarus follows the variable's content the same way). -1 if it leads to no function.
        /// </summary>
        private int GetFuncId(int symId)
        {
            var vm = _gameStateService.GothicVm;
            var id = symId;
            for (var hops = 0; hops < 16; hops++)
            {
                var sym = vm.GetSymbolByIndex(id);
                if (sym is not { Type: DaedalusDataType.Function })
                    break;
                if (sym.IsConst)
                    return sym.Index;

                id = sym.GetInt(0);
            }

            WarnOnce($"MEM_GetFuncID {symId}",
                $"MEM_GetFuncID({vm.GetSymbolByIndex(symId)?.Name ?? $"#{symId}"}): no function behind it.");
            return -1;
        }

        /// <summary>
        /// Our "pointer" to a function is its bytecode address - MEM_CallByPtr and MEM_GetFuncIdByOffset take it back.
        /// </summary>
        private int GetFuncAddress(string caller, int symId)
        {
            var funcId = GetFuncId(symId);
            if (funcId < 0)
                return 0;

            var sym = _gameStateService.GothicVm.GetSymbolByIndex(funcId);
            if (sym.IsExternal)
                WarnOnce($"{caller} {sym.Name}", $"{caller}({sym.Name}): an external has no bytecode address.");
            return sym.Address;
        }

        private int FindSymbolIndex(string name)
        {
            return _gameStateService.GothicVm.GetSymbolByName(name)?.Index ?? -1;
        }

        private void PrintStackTrace()
        {
            _stackTraceCount++;
            if (_stackTraceCount <= _maxStackTraces)
                _gameStateService.GothicVm.PrintStackTrace();
            if (_stackTraceCount == _maxStackTraces)
                LogWarningLimited($"[Ikarus] MEM_PrintStackTrace: {_maxStackTraces} stack traces printed - " +
                                  "further ones are skipped.", LogCat.ZenKit);
        }

        private void WarnOnce(string topic, string message)
        {
            Logger.LogWarningOnce($"Ikarus.{topic}", $"[Ikarus] {message} (logged once)", LogCat.ZenKit);
        }


        // ─────────────────────────────────────────────────────────────
        // SafeOverride helpers — skip if the symbol is not in the scripts or declared with another signature
        // ─────────────────────────────────────────────────────────────

        private void SafeOverride(string name, Action handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, null))
                return;
            _guard.OverrideFunction(name, () => handler());
        }

        private void SafeOverride<TP0>(string name, Action<TP0> handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, null, typeof(TP0)))
                return;
            _guard.OverrideFunction<TP0>(name, p0 => handler(p0));
        }

        private void SafeOverride<TP0, TP1>(string name, Action<TP0, TP1> handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, null, typeof(TP0), typeof(TP1)))
                return;
            _guard.OverrideFunction<TP0, TP1>(name, (p0, p1) => handler(p0, p1));
        }

        private void SafeOverride<TP0, TP1, TP2>(string name, Action<TP0, TP1, TP2> handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, null, typeof(TP0), typeof(TP1), typeof(TP2)))
                return;
            _guard.OverrideFunction<TP0, TP1, TP2>(name, (p0, p1, p2) => handler(p0, p1, p2));
        }

        private void SafeOverride<TP0, TP1, TP2, TP3>(string name, Action<TP0, TP1, TP2, TP3> handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, null, typeof(TP0), typeof(TP1), typeof(TP2), typeof(TP3)))
                return;
            _guard.OverrideFunction<TP0, TP1, TP2, TP3>(name, (p0, p1, p2, p3) => handler(p0, p1, p2, p3));
        }

        private void SafeOverride<TR>(string name, Func<TR> handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, typeof(TR)))
                return;
            _guard.OverrideFunction(name, () => handler());
        }

        private void SafeOverride<TR, TP0>(string name, Func<TP0, TR> handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, typeof(TR), typeof(TP0)))
                return;
            _guard.OverrideFunction(name, (TP0 p0) => handler(p0));
        }

        private void SafeOverride<TR, TP0, TP1>(string name, Func<TP0, TP1, TR> handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, typeof(TR), typeof(TP0), typeof(TP1)))
                return;
            _guard.OverrideFunction(name, (TP0 p0, TP1 p1) => handler(p0, p1));
        }

        private void SafeOverride<TR, TP0, TP1, TP2>(string name, Func<TP0, TP1, TP2, TR> handler)
        {
            if (!_gameStateService.GothicVm.HasSignature(name, typeof(TR), typeof(TP0), typeof(TP1), typeof(TP2)))
                return;
            _guard.OverrideFunction(name, (TP0 p0, TP1 p1, TP2 p2) => handler(p0, p1, p2));
        }
    }
}

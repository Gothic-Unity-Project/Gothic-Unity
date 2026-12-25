using System;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// Script helpers built around an engine function the scripts call through Ikarus' CALL__thiscall - machine code
    /// that never runs here, so they did nothing - done in C#, and the engine hook on the hero's inventory. The
    /// Chronicles Of Myrtana (a Gothic 2 mod) needs them for quests:
    ///   - AniIsActive(npc, ani): zCModel::IsAniActive - its OnDamage hooks read it: the weapon combo, a victim lying
    ///     on the ground (Big Ben's special attack, boss tactics), the hero's fist attacks.
    ///   - Npc_StartAnimation(npc, ani): zCModel::StartAnimation - gestures, the flute player, cutscene moves.
    ///   - SetDialogueToldProperty(info, told): oCInfo.told - Q108 offers Kurt's dialog again.
    ///   - Mob_ChangeFocusName(vob, name): oCMob.name - mining spots run dry, searched places say "nothing".
    ///   - oCNpcInventory::Insert hooked to B_OnItemTaken(item): SQ118's weeds, teleport runes, item conversions.
    ///   - Npc_DropUnconscious(npc, attacker): oCNpc::DropUnconscious - Q514's warriors out of the fight, Q515's
    ///     Riordian, the OnDamage hooks' minimal damage (humans go down), the mind spell.
    ///   - the music zone's theme change hooked to ONZONEMUSICCHANGEDHOOK: CURRENTMUSICZONE (SQ512's Brenda follows
    ///     only on the swamp), Q102's time in Silbach, the "no entry" cutscenes of the city and the haven.
    ///   - B_FuckItemFlags / B_UnfuckItemFlags(npc): its loot lock walks oCNpc.inventory2 (an engine list we don't
    ///     have) - empty here, NpcInventoryService.IsUnlootable locks the loot instead.
    /// Each one only when the scripts declare it with the expected signature. One per Gothic VM, owned by
    /// VmIkarusLeGoDomain.
    /// </summary>
    public class VmEngineCallDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly SaveGameService _saveGameService;
        // Injected when the scripts are loaded (VmIkarusLeGoDomain, built by VmExternalService.RegisterIkarusLeGo):
        // the services are built by then, no DI cycle.
        [Inject] private readonly DialogService _dialogService;
        [Inject] private readonly FightService _fightService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly GameTimeService _gameTimeService;

        private const string _inventoryInsertHook = "OCNPCINVENTORY__INSERT_HOOK";
        private const string _itemTakenFunction = "B_ONITEMTAKEN";
        private const string _zoneMusicHook = "ONZONEMUSICCHANGEDHOOK";
        // Its oCNpc::DropUnconscious hook marks every item of a trader or party member as armor (the plunder screen
        // hides armor), ZS_Unconscious_End and B_RefreshAtInsert take the mark off again. The hook doesn't run here.
        private static readonly string[] _itemFlagsLockFunctions = { "B_FUCKITEMFLAGS", "B_UNFUCKITEMFLAGS" };
        // LeGo's register variable the hook reads the theme's zString from.
        private const string _edxRegister = "EDX";
        private const int _zStringSize = 20;

        // B_OnItemTaken converts items (removes one, creates another): that runs it again. Deeper is a loop.
        private const int _maxItemTakenDepth = 4;

        private DaedalusVm _vm;
        private Func<int, string, bool> _isEngineHooked;
        private Func<int, int> _runHooks;
        private VmVirtualMemory _memory;
        // The zString the zone music hook reads, one per VM.
        private int _themeAddress;
        private DaedalusSymbol _itemTaken;
        private int _itemTakenDepth;

        public VmEngineCallDomain()
        {
            this.Inject();
        }

        /// <param name="isEngineHooked">Whether the scripts hooked that engine address with that function.</param>
        /// <param name="runHooks">Runs the scripts' hooks of that engine address, returns how many ran.</param>
        public void Init(VmExternalGuard guard, VmVirtualMemory memory, Func<int, string, bool> isEngineHooked,
            Func<int, int> runHooks)
        {
            _vm = _gameStateService.GothicVm;
            _memory = memory;
            _isEngineHooked = isEngineHooked;
            _runHooks = runHooks;
            GlobalEventDispatcher.MusicZoneChanged.AddListener(OnMusicZoneChanged);

            if (_vm.HasSignature("ANIISACTIVE", typeof(int), typeof(NpcInstance), typeof(string)))
                guard.OverrideFunction<int, NpcInstance, string>("ANIISACTIVE", IsAniActive);
            if (_vm.HasSignature("NPC_STARTANIMATION", typeof(int), typeof(NpcInstance), typeof(string)))
                guard.OverrideFunction<int, NpcInstance, string>("NPC_STARTANIMATION", StartAnimation);
            if (_vm.HasSignature("SETDIALOGUETOLDPROPERTY", null, typeof(int), typeof(int)))
                guard.OverrideFunction<int, int>("SETDIALOGUETOLDPROPERTY", SetDialogueTold);
            if (_vm.HasSignature("MOB_CHANGEFOCUSNAME", typeof(int), typeof(string), typeof(string)))
                guard.OverrideFunction<int, string, string>("MOB_CHANGEFOCUSNAME", ChangeFocusName);
            if (_vm.HasSignature("NPC_DROPUNCONSCIOUS", null, typeof(NpcInstance), typeof(NpcInstance)))
                guard.OverrideFunction<NpcInstance, NpcInstance>("NPC_DROPUNCONSCIOUS", DropUnconscious);
            foreach (var name in _itemFlagsLockFunctions)
            {
                if (_vm.HasSignature(name, null, typeof(NpcInstance)))
                    guard.OverrideFunction<NpcInstance>(name, npc => SkipItemFlagsLock(name, npc));
            }

            if (_vm.HasSignature(_itemTakenFunction, null, typeof(ItemInstance)))
            {
                _itemTaken = _vm.GetSymbolByName(_itemTakenFunction);
                GlobalEventDispatcher.HeroItemsReceived.AddListener(OnHeroItemsReceived);
            }
        }

        public void Stop()
        {
            GlobalEventDispatcher.HeroItemsReceived.RemoveListener(OnHeroItemsReceived);
            GlobalEventDispatcher.MusicZoneChanged.RemoveListener(OnMusicZoneChanged);
            _itemTaken = null;
            _themeAddress = 0;
            _itemTakenDepth = 0;
        }

        /// <summary>
        /// An NPC's animation plays (AnimationSystem). The VR hero has no animated body: only the attack animation of
        /// his swing or melee hit (NpcProperties.HeroAttackAnimation, set by FightService).
        /// </summary>
        private int IsAniActive(NpcInstance npc, string animationName)
        {
            var container = npc?.GetUserData();
            if (container?.Props == null || string.IsNullOrEmpty(animationName))
                return 0;
            if (npc.IsHero(_vm))
                return container.Props.IsHeroAttackAnimationPlaying(animationName) ? 1 : 0;
            var animationSystem = container.PrefabProps?.AnimationSystem;
            return animationSystem != null && animationSystem.IsPlaying(animationName) ? 1 : 0;
        }

        /// <summary>
        /// Plays the animation right away, not queued - like Npc_PlayAni (gestures in talks, the flute player, bosses
        /// reacting to a hit).
        /// </summary>
        private int StartAnimation(NpcInstance npc, string animationName)
        {
            var animationSystem = npc?.GetUserData()?.PrefabProps?.AnimationSystem;
            return animationSystem != null && animationSystem.PlayAnimation(animationName) ? 1 : 0;
        }

        private void SetDialogueTold(int info, int isTold)
        {
            _dialogService.SetInfoTold(info, isTold != 0);
        }

        /// <summary>
        /// The mark never gets set (the DropUnconscious hook doesn't run), so there is nothing to take off - the
        /// scripts' own walk over the engine's inventory list only failed (unbound
        /// OCNPC.INVENTORY2_OCITEMCONTAINER_CONTENTS).
        /// </summary>
        private static void SkipItemFlagsLock(string function, NpcInstance npc)
        {
            Logger.LogEditor($"[Ikarus] {function}({npc?.GetName(NpcNameSlot.Slot0)}) skipped - the loot lock is " +
                             "NpcInventoryService.IsUnlootable", LogCat.ZenKit);
        }

        /// <summary>
        /// Knocked out like by a hit (FightService.KnockOutByScript). The engine's float parameter (Ikarus passes 0)
        /// is the time he stays down - ZS_Unconscious decides that here.
        /// </summary>
        private void DropUnconscious(NpcInstance npc, NpcInstance attacker)
        {
            var victim = npc?.GetUserData();
            if (victim == null)
            {
                Logger.LogWarning("[Ikarus] Npc_DropUnconscious: no NPC in the world - nothing happens.",
                    LogCat.ZenKit);
                return;
            }

            _fightService.KnockOutByScript(victim, attacker?.GetUserData());
        }

        /// <returns>FALSE if the name is no symbol of the scripts (the script's own answer), else TRUE.</returns>
        private int ChangeFocusName(string vobName, string nameSymbol)
        {
            if (_vm.GetSymbolByName(nameSymbol) == null)
                return 0;

            _vobService.Visibility.SetFocusName(vobName, nameSymbol);
            return 1;
        }

        /// <summary>
        /// Like the engine's hooked oCNpcInventory::Insert: the scripts see each new item the hero gets
        /// (NpcInventoryService.ExtCreateInvItems) - not his own put back (VR backpack, holsters, a trade's offer
        /// returned: PutBackInvItems), not a loaded save's inventory (ZenKit's VOB, no Insert), not while the world
        /// startup scripts of a loaded save run again - those items were taken before. Called from inside the external
        /// that gave the item (CreateInvItems): self/other/item are the caller's again afterwards.
        /// </summary>
        private void OnHeroItemsReceived(int itemIndex, int amount)
        {
            if (_itemTaken == null || _saveGameService.IsRunningInitScriptsOfRestoredWorld ||
                !_isEngineHooked(ZenGineAddresses.InventoryInsert, _inventoryInsertHook))
                return;

            if (_itemTakenDepth >= _maxItemTakenDepth)
            {
                Logger.LogWarningOnce($"ItemTaken.Depth.{itemIndex}",
                    $"[Ikarus] {_itemTakenFunction} runs {_maxItemTakenDepth} levels deep - item {itemIndex} skipped.",
                    LogCat.ZenKit);
                return;
            }

            var item = _vmCacheService.TryGetItemData(itemIndex);
            if (item == null)
                return;

            Logger.Log($"[Ikarus] {_itemTakenFunction}({item.Name} x{amount})", LogCat.ZenKit);
            _itemTakenDepth++;
            try
            {
                using (VmGlobalsScope.Keep(_vm))
                    _vm.Call(_itemTaken.Index, item);
            }
            catch (Exception e)
            {
                Logger.LogError($"[Ikarus] {_itemTakenFunction}({item.Name}) failed: {e.Message}", LogCat.ZenKit);
            }
            finally
            {
                _itemTakenDepth--;
            }
        }

        /// <summary>
        /// Like the engine's oCZoneMusic when another zone's theme starts: the scripts' hook reads the theme's name
        /// from EDX (The Chronicles Of Myrtana: CURRENTMUSICZONE, B_LocationEntryCheck, Q102_BlockTimeSilbach). Run
        /// when another zone plays, not when only the time of day or the fight changes the theme - the scripts only
        /// check the zone's part ("VIL_", "SWP_"). EDX is the caller's again afterwards.
        /// </summary>
        private void OnMusicZoneChanged(string zoneName)
        {
            if (_memory == null || string.IsNullOrEmpty(zoneName) ||
                !_isEngineHooked(ZenGineAddresses.ZoneMusicChanged, _zoneMusicHook))
                return;

            var edx = _vm.GetSymbolByName(_edxRegister);
            if (edx is not { Type: DaedalusDataType.Int })
            {
                Logger.LogWarningOnce("ZoneMusicHook.Edx", $"[Ikarus] {_zoneMusicHook}: the scripts have no LeGo " +
                                                           $"{_edxRegister} - not run (logged once).", LogCat.ZenKit);
                return;
            }

            var isDay = ReflexProjectInstaller.DIContainer.Resolve<GameTimeService>().IsDay();
            var theme = ToThemeName(zoneName, isDay);
            if (_themeAddress == 0)
                _themeAddress = _memory.Alloc(_zStringSize);
            _memory.WriteString(_themeAddress, theme);

            var oldEdx = edx.GetInt(0);
            edx.SetInt(_themeAddress, 0);
            try
            {
                var count = _runHooks(ZenGineAddresses.ZoneMusicChanged);
                Logger.Log($"[Ikarus] Music zone '{zoneName}' - theme '{theme}' given to {count} hook(s)",
                    LogCat.ZenKit);
            }
            finally
            {
                edx.SetInt(oldEdx, 0);
            }
        }

        /// <summary>
        /// The engine's theme name: the zone's last part (SILBACH_VIL -> VIL, KmLib and the engine agree for the
        /// mod's zones), the time of day, the standard situation - e.g. "VIL_DAY_STD".
        /// </summary>
        public static string ToThemeName(string zoneName, bool isDay)
        {
            var key = zoneName.Substring(zoneName.LastIndexOf('_') + 1).ToUpperInvariant();
            return $"{key}_{(isDay ? "DAY" : "NGT")}_STD";
        }
    }
}

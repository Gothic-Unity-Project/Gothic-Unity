using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;
using Descriptor = Gothic.Core.Const.ZenGineAddresses.DamageDescriptorOffsets;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// LeGo's HookEngine (HookEngineF and friends): scripts hook an engine function by its address, LeGo patches the
    /// machine code to call them. We have no machine code: the hooks are registered, and the ones of engine functions
    /// we have a place for run from there - oCNpc::OnDamage (<see cref="RunDamageHooks"/>, before the damage is taken)
    /// and the place after the hit points are taken (<see cref="RunDamageAppliedHooks"/>). The Chronicles Of Myrtana
    /// 2.0 (Gothic 2 mod) hooks both: boss tactics, weapon and spell buffs, life steal, quest bosses.
    ///
    /// A hook reads the engine's registers and stack (LeGo's ECX, ESP variables): ECX is the victim's oCNpc, ESP+4 the
    /// pointer to the oSDamageDescriptor. Both are given in our memory: the descriptor as the engine's struct, the NPCs
    /// as addresses whose "pointer to instance" is the game's NPC (VmVirtualMemory.AddressOfGameObject). What a hook
    /// changes in the descriptor goes back into the hit; what it writes into the NPCs' instances (hit points,
    /// protection) is copied to their VOBs.
    /// One per Gothic VM, owned by VmIkarusLeGoDomain.
    /// </summary>
    public class VmLeGoHookEngineDomain
    {
        [Inject] private readonly GameStateService _gameStateService;

        // A hook's stack: [ESP] the return address, [ESP + 4] the descriptor.
        private const int _stackSize = 16;
        private const int _argumentOffset = 4;

        // A hook's damage hits again (a spell it casts): hooks inside hooks, but not forever.
        private const int _maxDepth = 4;

        private DaedalusVm _vm;
        private VmVirtualMemory _memory;
        private NpcService _npcService;
        private int _npcSize;
        private int _depth;

        // Engine address -> the Daedalus functions scripts hooked there.
        private readonly Dictionary<int, List<string>> _hooks = new();
        // The engine addresses whose hooks ran, logged once each.
        private readonly HashSet<int> _runLogged = new();
        // The descriptor of a hit between its two hook points.
        private readonly Dictionary<DamageDescriptor, int> _descriptors = new();
        // The hit whose hooks run now, the hero's attack animation of his last melee hit.
        private DamageDescriptor _currentHit;
        private string _heroAttackAnimation;

        public VmLeGoHookEngineDomain()
        {
            this.Inject();
        }

        public void Init(VmVirtualMemory memory, Func<string, int, bool> hasParameters,
            Func<int, string> getFunctionName)
        {
            _vm = _gameStateService.GothicVm;
            _memory = memory;
            _npcSize = _vm.GetSymbolByName("OCNPC") is { Type: DaedalusDataType.Class } npcClass
                ? (int)npcClass.ClassSize
                : 4;
            SetupRegistry(hasParameters, getFunctionName);
            GlobalEventDispatcher.SettingsMenuClosed.RemoveListener(OnSettingsMenuClosed);
            GlobalEventDispatcher.SettingsMenuClosed.AddListener(OnSettingsMenuClosed);
        }

        public void Stop()
        {
            GlobalEventDispatcher.SettingsMenuClosed.RemoveListener(OnSettingsMenuClosed);
            _hooks.Clear();
            _descriptors.Clear();
            _currentHit = null;
            _heroAttackAnimation = null;
        }

        /// <summary>
        /// The VR hero has no animated body: scripts asking for his attack animation (The Chronicles' weapon combo:
        /// AniIsActive(hero, "S_1HATTACK")) get it during his melee hit and while his swing lasts (MeleePrehitUntil,
        /// set by every swing) - the animation of the weapon he hit with last (S_FISTATTACK, S_1HATTACK, S_2HATTACK).
        /// </summary>
        public bool IsHeroAttackAnimation(NpcContainer hero, string animationName)
        {
            if (_heroAttackAnimation == null || !_heroAttackAnimation.EqualsIgnoreCase(animationName))
                return false;
            return _currentHit?.Attacker == hero || (hero.Props != null && Time.time <= hero.Props.MeleePrehitUntil);
        }

        private void RememberHeroAttack(DamageDescriptor descriptor)
        {
            if (descriptor.Attacker == null || !descriptor.Attacker.Instance.IsHero(_vm))
                return;

            _heroAttackAnimation = descriptor.WeaponMode switch
            {
                DamageWeaponMode.Fist => "S_FISTATTACK",
                DamageWeaponMode.Melee when descriptor.Weapon != null &&
                                            ((VmGothicEnums.ItemFlags)descriptor.Weapon.Flags &
                                             (VmGothicEnums.ItemFlags.Item2HdSwd |
                                              VmGothicEnums.ItemFlags.Item2HdAxe)) != 0 => "S_2HATTACK",
                DamageWeaponMode.Melee => "S_1HATTACK",
                _ => null
            };
        }

        /// <summary>
        /// HookEngine*, ReplaceEngineFunc*: the hook is remembered, IsHooked* and RemoveHook* see it.
        /// </summary>
        public void Register(string api, int address, string function)
        {
            if (!_hooks.TryGetValue(address, out var functions))
                _hooks[address] = functions = new List<string>();
            if (functions.Contains(function, StringComparer.OrdinalIgnoreCase))
                return;
            functions.Add(function);
            Logger.Log($"[LeGo] {api}(0x{address:X}) -> {function} registered ({GetRunPlace(address)} in Gothic " +
                       "Unity)", LogCat.ZenKit);
        }

        private static string GetRunPlace(int address)
        {
            if (address is ZenGineAddresses.OnDamage or ZenGineAddresses.OnDamageApplied)
                return "runs on every hit";
            return Array.IndexOf(ZenGineAddresses.ApplySomeSettings, address) >= 0
                ? "runs when the options menu closes"
                : "doesn't run";
        }

        /// <summary>
        /// The engine reached this address: the functions the scripts hooked there run, like LeGo's patched machine
        /// code calls them. self/other/victim/item are the caller's again afterwards. A failing hook is logged, the
        /// others still run.
        /// </summary>
        /// <returns>How many ran.</returns>
        public int RunHooks(int engineAddress)
        {
            if (!HasHooks(engineAddress))
                return 0;

            using (VmGlobalsScope.Keep(_vm))
                return CallHooks(engineAddress);
        }

        /// <summary>
        /// Like the engine's CGameManager::ApplySomeSettings when its options menu closes: the scripts' hooks read
        /// their options again, so an option changed in our menu applies right away - before, only at the next game
        /// start or load (INIT_GAMESTART). Only in a running world: the hooks touch the hero. The event isn't raised
        /// for a new game's menus, so no hook runs while a game is being loaded.
        /// </summary>
        private void OnSettingsMenuClosed()
        {
            if (_vm.GetHeroContainer()?.Go == null)
                return;

            var count = 0;
            foreach (var address in ZenGineAddresses.ApplySomeSettings)
                count += RunHooks(address);
            if (count > 0)
                Logger.Log($"[LeGo] Options menu closed - {count} ApplySomeSettings hooks ran (options read again).",
                    LogCat.ZenKit);
        }

        /// <summary>
        /// oCNpc::OnDamage: before the damage is taken. Hooks may change the descriptor's damage and "don't kill".
        /// </summary>
        public void RunDamageHooks(DamageDescriptor descriptor)
        {
            // No registry without DeveloperConfig.EnableHookEngineRegistry: only HookEngineI registers.
            if (_vm == null || (!HasHooks(ZenGineAddresses.OnDamage) && !HasHooks(ZenGineAddresses.OnDamageApplied)))
                return;

            RememberHeroAttack(descriptor);
            var address = WriteDescriptor(descriptor);
            _descriptors[descriptor] = address;
            if (!HasHooks(ZenGineAddresses.OnDamage))
                return;

            Run(ZenGineAddresses.OnDamage, descriptor, address);
            ReadDescriptor(descriptor, address);
        }

        /// <summary>
        /// After the hit points are taken (life steal, minimal damage, falling down). Ends the hit's descriptor.
        /// </summary>
        public void RunDamageAppliedHooks(DamageDescriptor descriptor)
        {
            if (!_descriptors.Remove(descriptor, out var address))
                return;

            if (HasHooks(ZenGineAddresses.OnDamageApplied))
                Run(ZenGineAddresses.OnDamageApplied, descriptor, address);
            _memory.Free(address);
        }

        private bool HasHooks(int address)
        {
            return _hooks.TryGetValue(address, out var functions) && functions.Count > 0;
        }

        private void Run(int engineAddress, DamageDescriptor descriptor, int descriptorAddress)
        {
            var ecx = _vm.GetSymbolByName("ECX");
            var esp = _vm.GetSymbolByName("ESP");
            if (ecx is not { Type: DaedalusDataType.Int } || esp is not { Type: DaedalusDataType.Int })
            {
                Logger.LogWarningOnce("LeGo.Hook.Registers", "[LeGo] Engine hooks need LeGo's ECX/ESP variables - " +
                                                             "the scripts have none, no hook runs.", LogCat.ZenKit);
                return;
            }
            if (_depth >= _maxDepth)
            {
                Logger.LogWarningOnce($"LeGo.Hook.Depth.{engineAddress}",
                    $"[LeGo] Engine hooks of 0x{engineAddress:X} hit {_maxDepth} times inside each other - stopped " +
                    "(logged once).", LogCat.ZenKit);
                return;
            }

            var oldEcx = ecx.GetInt(0);
            var oldEsp = esp.GetInt(0);
            var stack = _memory.Alloc(_stackSize);
            _memory.WriteInt(stack + _argumentOffset, descriptorAddress);
            ecx.SetInt(AddressOfNpc(descriptor.Victim), 0);
            esp.SetInt(stack, 0);

            var npcs = TakeStats(descriptor);
            var outerHit = _currentHit;
            _currentHit = descriptor;
            _depth++;
            try
            {
                using (new VmGlobalsScope(_vm, descriptor.Victim.Instance, descriptor.Attacker.Instance,
                           descriptor.Victim.Instance))
                    CallHooks(engineAddress);
            }
            finally
            {
                _depth--;
                _currentHit = outerHit;
                ecx.SetInt(oldEcx, 0);
                esp.SetInt(oldEsp, 0);
                _memory.Free(stack);
            }

            ApplyScriptChanges(npcs, descriptor.Victim);
        }

        /// <summary>
        /// Over a copy: a hook may hook or unhook more.
        /// </summary>
        private int CallHooks(int engineAddress)
        {
            var count = 0;
            foreach (var function in _hooks[engineAddress].ToArray())
            {
                if (Call(engineAddress, function))
                    count++;
            }
            return count;
        }

        private bool Call(int engineAddress, string function)
        {
            var symbol = _vm.GetSymbolByName(function);
            if (symbol is not { Type: DaedalusDataType.Function } || symbol.Size != 0)
            {
                Logger.LogWarningOnce($"LeGo.Hook.{function}", $"[LeGo] Engine hook {function} (0x{engineAddress:X}) " +
                                      "isn't a function without parameters - not run (logged once).", LogCat.ZenKit);
                return false;
            }

            try
            {
                _vm.CallByIndexWithOverrides(symbol.Index);
            }
            catch (Exception e)
            {
                Logger.LogWarningOnce($"LeGo.Hook.Error.{function}", $"[LeGo] Engine hook {function} " +
                                      $"(0x{engineAddress:X}) failed: {e.Message} (logged once).", LogCat.ZenKit);
                return false;
            }

            if (_runLogged.Add(engineAddress))
                Logger.Log($"[LeGo] Engine hook {function} (0x{engineAddress:X}) runs (logged once per address).",
                    LogCat.ZenKit);
            return true;
        }

        private int AddressOfNpc(NpcContainer npc)
        {
            return npc?.Instance == null ? 0 : _memory.AddressOfGameObject(npc.Instance, _npcSize);
        }

        private int WriteDescriptor(DamageDescriptor descriptor)
        {
            var address = _memory.Alloc(Descriptor.Size);
            var attacker = AddressOfNpc(descriptor.Attacker);
            _memory.WriteInt(address + Descriptor.VobAttacker, attacker);
            _memory.WriteInt(address + Descriptor.NpcAttacker, attacker);
            _memory.WriteInt(address + Descriptor.VobHit, AddressOfNpc(descriptor.Victim));
            _memory.WriteInt(address + Descriptor.ItemWeapon,
                descriptor.Weapon != null ? _memory.AddressOfItem(descriptor.Weapon) : 0);
            _memory.WriteInt(address + Descriptor.SpellId, descriptor.SpellId);
            _memory.WriteInt(address + Descriptor.SpellCategory, descriptor.SpellCategory);
            _memory.WriteInt(address + Descriptor.SpellLevel, descriptor.SpellLevel);
            _memory.WriteInt(address + Descriptor.DamageTypes, descriptor.DamageTypes);
            _memory.WriteInt(address + Descriptor.WeaponMode, (int)descriptor.WeaponMode);

            var total = 0;
            for (var i = 0; i < FightConst.DamageTypeCount; i++)
            {
                _memory.WriteInt(address + Descriptor.Damage + i * 4, descriptor.Damage[i]);
                if ((descriptor.DamageTypes & (1 << i)) != 0)
                    total += descriptor.Damage[i];
            }
            _memory.WriteInt(address + Descriptor.DamageTotal, BitConverter.SingleToInt32Bits(total));
            _memory.WriteInt(address + Descriptor.DamageMultiplier, BitConverter.SingleToInt32Bits(1f));
            return address;
        }

        /// <summary>
        /// What the hooks changed: the damage of each type, the types that count, "don't kill". fDamageTotal is left
        /// out - the engine's use of it isn't known, The Chronicles add the same bonus to a type's damage too.
        /// </summary>
        private void ReadDescriptor(DamageDescriptor descriptor, int address)
        {
            for (var i = 0; i < FightConst.DamageTypeCount; i++)
                descriptor.Damage[i] = _memory.ReadInt(address + Descriptor.Damage + i * 4);
            descriptor.DamageTypes = _memory.ReadInt(address + Descriptor.DamageTypes);
            descriptor.IsDamageDontKill = _memory.ReadInt(address + Descriptor.DamageDontKill) != 0;
        }

        /// <summary>
        /// Hit points and protection of the hit's NPCs and the hero, as the scripts see them before the hooks run.
        /// </summary>
        private List<(NpcContainer Npc, int[] Attributes, int[] Protections)> TakeStats(DamageDescriptor descriptor)
        {
            var npcs = new List<(NpcContainer, int[], int[])>(3);
            foreach (var npc in new[] { descriptor.Victim, descriptor.Attacker, _vm.GetHeroContainer() })
            {
                if (npc?.Instance == null || npc.Vob == null || npcs.Exists(entry => entry.Item1 == npc))
                    continue;

                var attributes = new int[DaedalusConst.AttributeCount];
                var protections = new int[FightConst.DamageTypeCount];
                for (var i = 0; i < DaedalusConst.AttributeCount; i++)
                    attributes[i] = npc.Instance.GetAttribute((NpcAttribute)i);
                for (var i = 0; i < FightConst.DamageTypeCount; i++)
                    protections[i] = npc.Instance.GetProtection((DamageType)i);
                npcs.Add((npc, attributes, protections));
            }
            return npcs;
        }

        /// <summary>
        /// The engine has one oCNpc, we have the instance and the VOB: what a hook wrote into an instance (life steal
        /// heals the hero, a buff raises protection) is copied to the VOB, which our damage and health bars read.
        /// Only the values the hook changed - others may differ on purpose. An NPC other than the victim the hooks
        /// took the last hit points of goes down (the victim's caller decides about it).
        /// </summary>
        private void ApplyScriptChanges(List<(NpcContainer Npc, int[] Attributes, int[] Protections)> npcs,
            NpcContainer victim)
        {
            // Resolved when called: injected, the NPC services closed a DI cycle through VmExternalService.
            _npcService ??= ReflexProjectInstaller.DIContainer.Resolve<NpcService>();
            foreach (var (npc, attributes, protections) in npcs)
            {
                var hadHitPoints = npc.Vob.GetAttribute((int)NpcAttribute.HitPoints) > 0;
                for (var i = 0; i < DaedalusConst.AttributeCount; i++)
                {
                    var value = npc.Instance.GetAttribute((NpcAttribute)i);
                    if (value != attributes[i])
                        _npcService.SetAttribute(npc, (NpcAttribute)i, value);
                }
                for (var i = 0; i < FightConst.DamageTypeCount; i++)
                {
                    var value = npc.Instance.GetProtection((DamageType)i);
                    if (value != protections[i])
                        npc.Vob.SetProtection(i, value);
                }

                if (npc != victim && hadHitPoints && npc.Vob.GetAttribute((int)NpcAttribute.HitPoints) <= 0)
                    GlobalEventDispatcher.HitPointsDepleted.Invoke(npc);
            }
        }

        private void SetupRegistry(Func<string, int, bool> hasParameters, Func<int, string> getFunctionName)
        {
            if (hasParameters("HOOKENGINEF", 3))
                _vm.OverrideFunction<int, int, int>("HOOKENGINEF", (address, _, function) =>
                    Register("HookEngineF", address, getFunctionName(function)));
            if (hasParameters("HOOKENGINE", 3))
                _vm.OverrideFunction<int, int, string>("HOOKENGINE", (address, _, function) =>
                    Register("HookEngine", address, function));
            if (hasParameters("HOOKENGINES", 3))
                _vm.OverrideFunction<int, int, string>("HOOKENGINES", (address, _, function) =>
                    Register("HookEngineS", address, function));
            if (hasParameters("REPLACEENGINEFUNC", 3))
                _vm.OverrideFunction<int, int, string>("REPLACEENGINEFUNC", (address, _, function) =>
                    Register("ReplaceEngineFunc", address, function));
            if (hasParameters("REPLACEENGINEFUNCF", 3))
                _vm.OverrideFunction<int, int, int>("REPLACEENGINEFUNCF", (address, _, function) =>
                    Register("ReplaceEngineFuncF", address, getFunctionName(function)));
            if (hasParameters("REPLACEENGINEFUNCI", 3))
                _vm.OverrideFunction<int, int, int>("REPLACEENGINEFUNCI", (address, _, function) =>
                    Register("ReplaceEngineFuncI", address, getFunctionName(function)));
            if (hasParameters("DISABLEENGINEFUNC", 2))
                _vm.OverrideFunction<int, int>("DISABLEENGINEFUNC", (address, _) =>
                    Register("DisableEngineFunc", address, string.Empty));

            if (hasParameters("ISHOOKED", 1))
                _vm.OverrideFunction<int, int>("ISHOOKED", address => _hooks.ContainsKey(address) ? 1 : 0);
            if (hasParameters("ISHOOK", 2))
                _vm.OverrideFunction<int, int, string>("ISHOOK", (address, function) => IsHooked(address, function));
            if (hasParameters("ISHOOKF", 2))
                _vm.OverrideFunction<int, int, int>("ISHOOKF", (address, function) =>
                    IsHooked(address, getFunctionName(function)));
            if (hasParameters("ISHOOKI", 2))
                _vm.OverrideFunction<int, int, int>("ISHOOKI", (address, function) =>
                    IsHooked(address, getFunctionName(function)));

            if (hasParameters("REMOVEHOOK", 3))
                _vm.OverrideFunction<int, int, string>("REMOVEHOOK", (address, _, function) =>
                    Remove(address, function));
            if (hasParameters("REMOVEHOOKF", 3))
                _vm.OverrideFunction<int, int, int>("REMOVEHOOKF", (address, _, function) =>
                    Remove(address, getFunctionName(function)));
            if (hasParameters("REMOVEHOOKI", 3))
                _vm.OverrideFunction<int, int, int>("REMOVEHOOKI", (address, _, function) =>
                    Remove(address, getFunctionName(function)));
        }

        /// <summary>
        /// The scripts hooked this function at this engine address (IsHook* answer the same).
        /// </summary>
        public bool IsRegistered(int address, string function)
        {
            return IsHooked(address, function) != 0;
        }

        private int IsHooked(int address, string function)
        {
            return _hooks.TryGetValue(address, out var functions) &&
                   functions.Contains(function, StringComparer.OrdinalIgnoreCase) ? 1 : 0;
        }

        private void Remove(int address, string function)
        {
            if (_hooks.TryGetValue(address, out var functions))
                functions.RemoveAll(f => f.EqualsIgnoreCase(function));
        }
    }
}

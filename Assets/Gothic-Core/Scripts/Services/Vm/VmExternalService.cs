using System;
using System.Collections.Generic;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Extensions;
using ZenKit.Daedalus;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;

namespace Gothic.Core.Services.Vm
{
    public class VmExternalService
    {
        private VmExternalDomain _domain = new();

        // One per Gothic VM, null while its scripts have no Ikarus (KmLib's mod has it).
        private VmIkarusLeGoDomain _ikarusLeGoDomain;
        private KmLibEmulationDomain _kmLibDomain;
        private KmCraftingViewDomain _kmCraftingViewDomain;

        public void RegisterExternals()
        {
            _domain.RegisterExternals();
        }

        public void RegisterIkarusLeGo()
        {
            _kmLibDomain = new KmLibEmulationDomain().Inject();
            _kmLibDomain.Init();
            _ikarusLeGoDomain = new VmIkarusLeGoDomain();
            _ikarusLeGoDomain.Init(_kmLibDomain);
            // The Chronicles Of Myrtana 2.0's crafting panel, drawn with LeGo's screen functions.
            _kmCraftingViewDomain = new KmCraftingViewDomain().Inject();
            _kmCraftingViewDomain.Init();
        }

        /// <summary>
        /// The menu of the running game KmLib.dll names (The Chronicles Of Myrtana), null for every other game.
        /// </summary>
        public string KmLibInGameMenuName => _kmLibDomain?.InGameMenuName;

        /// <summary>
        /// After STARTUP_GLOBAL and before INIT_GLOBAL: our options a mod's scripts read from their variables (The
        /// Chronicles Of Myrtana's advanced enemy behaviour). Nothing for other games.
        /// </summary>
        public void ApplyModGameOptions()
        {
            _kmLibDomain?.ApplyGameOptions();
        }

        /// <summary>
        /// Before an item's description is shown: a mod's description function updates it (The Chronicles Of Myrtana:
        /// untasted dishes, known recipes). Nothing for other games.
        /// </summary>
        public void RefreshItemDescription(ItemInstance item)
        {
            _kmLibDomain?.RefreshItemDescription(item);
        }

        /// <summary>
        /// The telekinesis cast on a hovered item, before it's pulled: a mod's script may take it as a puzzle switch
        /// (The Chronicles Of Myrtana's TELEKINESIS_ISTRIGGERITEM). False for other games.
        /// </summary>
        /// <returns>True if the script did the trick: the item doesn't fly, the cast is used up.</returns>
        public bool TryTelekinesisScriptTrigger(VobContainer item)
        {
            return _kmLibDomain?.TryTelekinesisScriptTrigger(item) ?? false;
        }

        /// <summary>
        /// A hit, before its damage is taken: a mod's oCNpc::OnDamage hooks (LeGo) may change its damage and whether
        /// it kills. Nothing without Ikarus.
        /// </summary>
        /// <returns>The stats of the NPCs before the hooks: what the hooks wrote into the NPCs' instances is the
        /// caller's to take over (NpcService.TakeOverScriptWrites). Empty if no hook ran.</returns>
        public IReadOnlyList<NpcStatsSnapshot> RunDamageHooks(DamageDescriptor descriptor)
        {
            return _ikarusLeGoDomain?.RunDamageHooks(descriptor) ?? Array.Empty<NpcStatsSnapshot>();
        }

        /// <summary>
        /// The hit's damage is taken: the mod's hooks behind it run (life steal, ...). Ends the hit.
        /// </summary>
        /// <returns>Like <see cref="RunDamageHooks"/>.</returns>
        public IReadOnlyList<NpcStatsSnapshot> RunDamageAppliedHooks(DamageDescriptor descriptor)
        {
            return _ikarusLeGoDomain?.RunDamageAppliedHooks(descriptor) ?? Array.Empty<NpcStatsSnapshot>();
        }

        /// <summary>
        /// Before another Gothic VM replaces the running one.
        /// </summary>
        public void StopIkarusLeGo()
        {
            _kmCraftingViewDomain?.Stop();
            _kmCraftingViewDomain = null;
            _ikarusLeGoDomain?.Stop();
            _ikarusLeGoDomain = null;
            _kmLibDomain?.Stop();
            _kmLibDomain = null;
        }

        /// <summary>
        /// Gothic2 isn't calling this external function in NotR within Daedalus. Therefore, we set it here.
        /// </summary>
        public void ExchangeGuildAttitudes(string name)
        {
            _domain.Wld_ExchangeGuildAttitudes(name);
        }
    }
}

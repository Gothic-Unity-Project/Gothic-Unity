using Gothic.Core.Domain.Vm;
using Gothic.Core.Extensions;
using ZenKit.Daedalus;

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
        /// Before an item's description is shown: a mod's description function updates it (The Chronicles Of Myrtana:
        /// untasted dishes, known recipes). Nothing for other games.
        /// </summary>
        public void RefreshItemDescription(ItemInstance item)
        {
            _kmLibDomain?.RefreshItemDescription(item);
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

using Gothic.Core.Services;
using Gothic.Core.Const;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Vobs;

namespace Gothic.Core.Adapters.Properties.Vobs
{
    public class MovableProperties : VobProperties2
    {
        [Inject] private readonly GameStateService _gameStateService;
        
        public MovableProperties(IVirtualObject vob) : base(vob)
        { }
        
        public override string GetFocusName()
        {
            // The world file stores the symbol itself (MOBNAME_CHEST), like the engine looks it up.
            var focusName = VobAs<IMovableObject>()?.FocusName;
            if (string.IsNullOrEmpty(focusName))
                return string.Empty;

            var vm = _gameStateService.GothicVm;
            var nameSymbol = vm.GetSymbolByName(focusName) ?? vm.GetSymbolByName($"MOBNAME_{focusName}");
            return nameSymbol is { Type: DaedalusDataType.String } ? nameSymbol.GetString(0) : string.Empty;
        }
    }
}

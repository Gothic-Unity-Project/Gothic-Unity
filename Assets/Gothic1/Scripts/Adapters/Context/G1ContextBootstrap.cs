using Gothic.Core.Adapters.Context;
using Gothic.Core.Models.Context;
using Gothic.Core.Services.Context;
using Gothic.Core.Extensions;
using Gothic.G1.Services.Context;
using Gothic.G1.Services.Fight;
using Reflex.Attributes;
using ZenKit;

namespace Gothic.G1.Adapters.Context
{
    /// <summary>
    /// Bootstrap class which will register listener to set this module as Active if GameSettings.Controls match.
    /// </summary>
    public class G1ContextBootstrap : AbstractContextBootstrap
    {
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly ContextSaveLayoutService _contextSaveLayoutService;
        [Inject] private readonly ContextMeleeDamageRuleService _contextMeleeDamageRuleService;
        [Inject] private readonly ContextRangedCombatService _contextRangedCombatService;


        protected override void RegisterControlModule(Controls controls)
        {
            // NOP
        }

        protected override void RegisterGameVersionModule(GameVersion version)
        {
            if (version != GameVersion.Gothic1)
                return;

            _contextGameVersionService.SetImpl(new G1ContextService().Inject());
            _contextSaveLayoutService.SetImpl(new G1SaveLayoutService());
            _contextMeleeDamageRuleService.SetImpl(new G1MeleeDamageRule().Inject());
            _contextRangedCombatService.SetImpl(new G1RangedCombatService().Inject());
        }
    }
}

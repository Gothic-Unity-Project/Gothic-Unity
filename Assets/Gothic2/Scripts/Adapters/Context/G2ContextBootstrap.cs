using Gothic.Core.Adapters.Context;
using Gothic.Core.Models.Context;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.G2.Services.Audio;
using Gothic.G2.Services.Context;
using Gothic.G2.Services.Fight;
using Gothic.Core;
using Gothic.Core.Extensions;
using Reflex.Attributes;
using ZenKit;

namespace Gothic.G2.Adapters.Context
{
    /// <summary>
    /// Bootstrap class which will register listener to set this module as Active if GameSettings.Controls match.
    /// </summary>
    public class G2ContextBootstrap : AbstractContextBootstrap
    {
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly ContextSaveLayoutService _contextSaveLayoutService;
        [Inject] private readonly ContextMeleeDamageRuleService _contextMeleeDamageRuleService;
        [Inject] private readonly ContextRangedCombatService _contextRangedCombatService;
        [Inject] private readonly ContextSoundRangeService _contextSoundRangeService;
        [Inject] private readonly ConfigService _configService;


        protected override void RegisterControlModule(Controls controls)
        {
            // NOP
        }

        protected override void RegisterGameVersionModule(GameVersion version)
        {
            if (version != GameVersion.Gothic2)
                return;

            _contextGameVersionService.SetImpl(new G2ContextService().Inject());
            _contextSaveLayoutService.SetImpl(new G2SaveLayoutService());
            _contextMeleeDamageRuleService.SetImpl(new G2MeleeDamageRule().Inject());
            _contextRangedCombatService.SetImpl(new G2RangedCombatService().Inject());

            // Improvements beyond the original game: vanilla G2 only, a mod keeps its own world.
            if (_configService.Dev.EnableImprovements && !_configService.IsModActive)
                _contextSoundRangeService.SetImpl(new G2SoundRangeService().Inject());
        }
    }
}

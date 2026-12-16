using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core;
using Reflex.Attributes;
using ZenKit;

namespace Gothic.G2.Services.Context
{
    public class G2ContextService : IContextGameVersionService
    {
        [Inject] private readonly ConfigService _configService;


        public GameVersion Version => GameVersion.Gothic2;
        string IContextGameVersionService.RootPath =>
            _configService.EffectiveModPath ?? _configService.Root.Gothic2Path;
        public string CutsceneFileSuffix => "LSC";

        // FIXME - Load from GothicGame.ini
        public string InitialWorld => "newworld.zen";

        public bool PrefersCompiledModelScript => true;

        public float ItemFarClipScale => 1f;

        public int SaveVersionMajor => 2;
        public int SaveVersionMinor => 6;

        public bool WritesSaveLog => false;
        public bool SavesTalentOverlays => false;
    }
}

using ZenKit;

namespace Gothic.Core.Services.Context
{
    public class ContextGameVersionService : IContextGameVersionService
    {
        private IContextGameVersionService _impl;

        public void SetImpl(IContextGameVersionService proxy)
        {
            _impl = proxy;
        }

        public GameVersion Version => _impl.Version;
        public bool IsGothic1() => Version == GameVersion.Gothic1;
        public bool IsGothic2() => Version == GameVersion.Gothic2;
        
        public string RootPath => _impl.RootPath;
        public string CutsceneFileSuffix => _impl.CutsceneFileSuffix;
        public string InitialWorld => _impl.InitialWorld;
        public bool PrefersCompiledModelScript => _impl.PrefersCompiledModelScript;
        public float ItemFarClipScale => _impl.ItemFarClipScale;
        public int SaveVersionMajor => _impl.SaveVersionMajor;
        public int SaveVersionMinor => _impl.SaveVersionMinor;
        public bool WritesSaveLog => _impl.WritesSaveLog;
        public bool SavesTalentOverlays => _impl.SavesTalentOverlays;
    }
}

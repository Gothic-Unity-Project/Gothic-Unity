using Gothic.Core.Models.Vm;

namespace Gothic.Core.Services.Context
{
    /// <summary>
    /// The save layout the game version module registered (G1ContextBootstrap / G2ContextBootstrap).
    /// </summary>
    public class ContextSaveLayoutService : IContextSaveLayoutService
    {
        private IContextSaveLayoutService _impl;

        public void SetImpl(IContextSaveLayoutService impl)
        {
            _impl = impl;
        }

        public int SaveVersionMajor => _impl.SaveVersionMajor;
        public int SaveVersionMinor => _impl.SaveVersionMinor;
        public bool WritesSaveLog => _impl.WritesSaveLog;
        public bool SavesWholeScriptArrays => _impl.SavesWholeScriptArrays;
        public int AiVarCount => _impl.AiVarCount;
        public bool SavesTalentOverlays => _impl.SavesTalentOverlays;
        public bool PacksInventoryIntoOneString => _impl.PacksInventoryIntoOneString;
        public bool SavesHeldWeaponAsItemObject => _impl.SavesHeldWeaponAsItemObject;
        public VmGothicEnums.ItemFlags HeldWeaponFlag => _impl.HeldWeaponFlag;
        public float ItemFarClipScale => _impl.ItemFarClipScale;
    }
}

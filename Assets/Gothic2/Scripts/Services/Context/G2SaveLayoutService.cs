using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Context;

namespace Gothic.G2.Services.Context
{
    public class G2SaveLayoutService : IContextSaveLayoutService
    {
        public int SaveVersionMajor => 2;
        public int SaveVersionMinor => 6;
        public bool WritesSaveLog => false;
        public bool SavesWholeScriptArrays => true;
        public int AiVarCount => 100;
        public bool SavesTalentOverlays => false;
        public bool PacksInventoryIntoOneString => true;
        public bool SavesHeldWeaponAsItemObject => false;
        public VmGothicEnums.ItemFlags HeldWeaponFlag => VmGothicEnums.ItemFlags.ItemNFocus;
        public float ItemFarClipScale => 1f;
    }
}

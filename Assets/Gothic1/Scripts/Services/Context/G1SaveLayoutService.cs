using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Context;

namespace Gothic.G1.Services.Context
{
    public class G1SaveLayoutService : IContextSaveLayoutService
    {
        public int SaveVersionMajor => 1;
        public int SaveVersionMinor => 87;
        public bool WritesSaveLog => true;
        public bool SavesWholeScriptArrays => false;
        public int AiVarCount => 50;
        public bool SavesTalentOverlays => true;
        public bool PacksInventoryIntoOneString => false;
        public bool SavesHeldWeaponAsItemObject => true;
        public VmGothicEnums.ItemFlags HeldWeaponFlag => VmGothicEnums.ItemFlags.ItemActive;
        public float ItemFarClipScale => 2f;
    }
}

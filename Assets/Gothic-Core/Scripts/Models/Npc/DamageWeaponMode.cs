namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// What a hit was made with - Gothic's oETypeWeapon (oSDamageDescriptor.enuModeWeapon, the scripts'
    /// OETYPEWEAPON_* of Ikarus).
    /// </summary>
    public enum DamageWeaponMode
    {
        Unknown = 0,
        Fist = 1,
        Melee = 2,
        Range = 4,
        Magic = 8
    }
}

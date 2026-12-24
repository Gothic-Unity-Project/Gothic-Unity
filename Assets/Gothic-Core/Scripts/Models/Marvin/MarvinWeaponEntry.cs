using static Gothic.Core.Models.Vm.VmGothicEnums;

namespace Gothic.Core.Models.Marvin
{
    /// <summary>
    /// A weapon of the running game's scripts in the Marvin dev panel's list.
    /// </summary>
    public class MarvinWeaponEntry
    {
        public readonly string Instance;
        public readonly string Name;
        public readonly int Damage;
        public readonly WeaponState Group;

        public MarvinWeaponEntry(string instance, string name, int damage, WeaponState group)
        {
            Instance = instance;
            Name = name;
            Damage = damage;
            Group = group;
        }
    }
}

namespace Gothic.Core.Const
{
    /// <summary>
    /// Where Gothic's executable keeps engine functions and objects, for Ikarus/LeGo scripts: they hook a function by
    /// its address (LeGo's HookEngineF) or read an object at a fixed address. We have no executable - these are the
    /// places we stand in for. The addresses are Gothic 2 Addon's (GOTHIC2.EXE 2.6) unless the name says Gothic 1:
    /// every Ikarus mod we run is a Gothic 2 one. A Gothic 1 LeGo mod hooking OnDamage at its own address only gets
    /// "registered, doesn't run" (VmLeGoHookEngineDomain.Register) - then the addresses go behind an interface of the
    /// G1/G2 modules (G1/G2ContextBootstrap).
    /// </summary>
    public static class ZenGineAddresses
    {
        // oCNpc::OnDamage(oSDamageDescriptor&), and the place behind the change of the victim's hit points.
        public const int OnDamage = 6709472;
        public const int OnDamageApplied = 6742560;

        // oCNpcInventory::Insert, where the item goes into the list.
        public const int InventoryInsert = 0x70C8A8;

        // CGameManager::ApplySomeSettings and its end: the engine runs it when the options menu closes.
        public static readonly int[] ApplySomeSettings = { 0x4276B0, 0x42926A };

        // Inside oCZoneMusic's zone processing, where the new theme's name (EDX) is known: The Chronicles Of Myrtana
        // hook it (ONZONEMUSICCHANGEDHOOK).
        public const int ZoneMusicChanged = 0x6407C2;

        // oCNpc::player (Ikarus' oCNpc__player): the pointer to the player's oCNpc.
        public const int PlayerPointer = 11216516;

        // Gothic 1's oCZoneMusic::s_herostatus and the zone playing.
        public const int Gothic1HeroMusicStatus = 9299208;
        public const int Gothic1MusicZone = 9299212;

        /// <summary>
        /// oSDamageDescriptor, the hit oCNpc::OnDamage gets (Ikarus' class has the same offsets).
        /// </summary>
        public static class DamageDescriptorOffsets
        {
            public const int Size = 256;
            public const int VobAttacker = 4;
            public const int NpcAttacker = 8;
            public const int VobHit = 12;
            public const int ItemWeapon = 20;
            public const int SpellId = 24;
            public const int SpellCategory = 28;
            public const int SpellLevel = 32;
            public const int DamageTypes = 36;
            public const int WeaponMode = 40;
            // aryDamage: one int per damage type (FightConst.DamageTypeCount).
            public const int Damage = 44;
            public const int DamageTotal = 76;
            public const int DamageMultiplier = 80;
            public const int DamageDontKill = 140;
        }

        /// <summary>
        /// zCArray&lt;T&gt; of the engine and Ikarus: the elements' pointer, the allocated and the used count.
        /// </summary>
        public static class ZCArrayOffsets
        {
            public const int Array = 0;
            public const int NumAlloc = 4;
            public const int NumInArray = 8;
        }
    }
}

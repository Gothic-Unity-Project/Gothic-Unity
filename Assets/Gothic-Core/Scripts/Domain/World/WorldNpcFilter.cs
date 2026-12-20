using System.Text;

namespace Gothic.Core.Domain.World
{
    /// <summary>
    /// NPCs stored inside a world file (.zen) in a layout ZenKit can't read: the whole world failed to load. Found with
    /// Dolina Zombie (Gothic 1 mod): 22 of them among 24000 objects. The original games' worlds have none, their NPCs
    /// come from the scripts (Wld_InsertNpc).
    /// </summary>
    public static class WorldNpcFilter
    {
        private static readonly byte[] _npcClass = Encoding.ASCII.GetBytes(" oCNpc:zCVob ");

        /// <summary>
        /// Gives the NPCs in this copy of a world file a class name nobody knows - ZenKit skips such objects.
        /// </summary>
        /// <returns>How many NPCs are hidden now.</returns>
        public static int HideNpcs(byte[] world)
        {
            var count = 0;
            for (var i = 0; i <= world.Length - _npcClass.Length; i++)
            {
                if (world[i] != _npcClass[0] || !IsNpcClassAt(world, i))
                    continue;

                world[i + 1] = (byte)'X';
                i += _npcClass.Length - 1;
                count++;
            }

            return count;
        }

        private static bool IsNpcClassAt(byte[] world, int position)
        {
            for (var i = 1; i < _npcClass.Length; i++)
            {
                if (world[position + i] != _npcClass[i])
                    return false;
            }

            return true;
        }
    }
}

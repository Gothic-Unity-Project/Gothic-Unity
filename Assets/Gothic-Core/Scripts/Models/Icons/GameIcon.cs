using System.Collections.Generic;

namespace Gothic.Core.Models.Icons
{
    /// <summary>
    /// A picture from the player's installation: the first item of Items that exists in the running game's scripts
    /// (G1 and G2 name items differently, ZenKitVmExtension.FirstExistingInstance), else Texture, else none or a
    /// placeholder. Used by the Chronicle categories and the achievement definitions; drawn by GameIconView.
    /// </summary>
    public class GameIcon
    {
        public readonly List<string> Items = new();
        public string Texture;
    }
}

using System.Collections.Generic;

namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// A category's picture from the player's installation: the first item of Items that exists in the running
    /// game's scripts (G1 and G2 name items differently), else Texture, else none.
    /// </summary>
    public class ChronicleIcon
    {
        public readonly List<string> Items = new();
        public string Texture;
    }
}

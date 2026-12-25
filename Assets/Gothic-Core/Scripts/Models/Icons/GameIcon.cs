using System.Collections.Generic;

namespace Gothic.Core.Models.Icons
{
    /// <summary>
    /// A picture from the player's installation: the first item of Items that exists in the running game's scripts
    /// (G1 and G2 name items differently, ZenKitVmExtension.FirstExistingInstance), else Texture, else none or a
    /// placeholder. Image (a picture file next to a definition file) wins over both. Used by the Changelog
    /// categories and the achievement definitions; drawn by GameIconView.
    /// </summary>
    public class GameIcon
    {
        public readonly List<string> Items = new();
        public string Texture;

        /// <summary>
        /// A PNG/JPG file, relative to its data file until the loader makes it a full path (e.g. a mod team's own
        /// achievement icons, shipped with their permission). Null: none.
        /// </summary>
        public string Image;

        /// <summary>
        /// Image for the locked state (e.g. the grey Steam icon). Null: Image is shown for both.
        /// </summary>
        public string LockedImage;
    }
}

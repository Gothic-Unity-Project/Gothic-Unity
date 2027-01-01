using Gothic.Core.Extensions;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.SaveGames
{
    /// <summary>
    /// Worlds inside a save are named upper case without extension, ZenKit's lookup is case-sensitive. SAVEHDR.SAV
    /// names the current world by its path.
    /// </summary>
    public class GothicWorldNameTest
    {
        [TestCase("World.zen", "WORLD")]
        [TestCase("WORLD", "WORLD")]
        [TestCase("newworld.ZEN", "NEWWORLD")]
        [TestCase(@"AddonWorld\NewWorld.zen", "NEWWORLD")]
        [TestCase("AddonWorld/AddonWorld.zen", "ADDONWORLD")]
        public void ToGothicWorldName(string worldFileName, string expected)
        {
            Assert.AreEqual(expected, worldFileName.ToGothicWorldName());
        }

        // SAVEHDR.SAV: G2 names the world with its folder below _work/data/worlds, G1's worlds have none.
        [TestCase("NewWorld/NewWorld.zen", @"NEWWORLD\NEWWORLD.ZEN")]
        [TestCase(@"OLDWORLD\OLDWORLD.ZEN", @"OLDWORLD\OLDWORLD.ZEN")]
        [TestCase("/AddonWorld/AddonWorld", @"ADDONWORLD\ADDONWORLD.ZEN")]
        [TestCase("World.zen", "WORLD.ZEN")]
        public void ToGothicWorldPath(string relativeWorldPath, string expected)
        {
            Assert.AreEqual(expected, relativeWorldPath.ToGothicWorldPath());
        }
    }
}

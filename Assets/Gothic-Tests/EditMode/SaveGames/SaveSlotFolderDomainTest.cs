using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Gothic.Core.Domain.SaveGames;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Gothic.Tests.EditMode.SaveGames
{
    /// <summary>
    /// We share the saves folder with the original game: only slots and our own working folders may be touched.
    /// </summary>
    public class SaveSlotFolderDomainTest
    {
        private string _folder;


        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), $"GothicUnity-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        [TestCase("GothicGame.ini", "Saves")]
        [TestCase("GOTHICGAME.INI", "Saves")]
        [TestCase("g2_classic.ini", "saves_g2_classic")]
        public void SavesFolderFollowsTheGameIni(string ini, string expected)
        {
            Assert.AreEqual(expected, SaveSlotFolderDomain.GetSavesFolderName(ini));
        }

        [Test]
        public void OnlySlotFoldersAreSlots()
        {
            foreach (var name in new[]
                     {
                         "savegame2", "SaveGame20", "savegame0", "savegame01", "savegame1.bak", "current", "quicksave",
                         "savegame3.gothic-unity-tmp"
                     })
                Directory.CreateDirectory(Path.Combine(_folder, name));

            CollectionAssert.AreEqual(new[] { 2, 20 }, SaveSlotFolderDomain.GetExistingSlots(_folder).ToArray());
        }

        [Test]
        public void RecoveringOnlyTouchesOurWorkingFolders()
        {
            CreateFolder("savegame1.gothic-unity-bak", "old 1");
            CreateFolder("savegame2.gothic-unity-bak", "old 2");
            CreateFolder("savegame2", "new 2");
            CreateFolder("savegame3.gothic-unity-tmp", "half");
            CreateFolder("savegame4.bak", "player's copy");
            CreateFolder("savegame5.tmp", "player's copy");
            CreateFolder("current", "Gothic's");

            LogAssert.Expect(LogType.Warning, new Regex("Restored .*savegame1 from an interrupted save"));
            SaveSlotFolderDomain.RecoverInterruptedSaves(_folder);

            CollectionAssert.AreEquivalent(
                new[] { "savegame1", "savegame2", "savegame4.bak", "savegame5.tmp", "current" },
                Directory.GetDirectories(_folder).Select(Path.GetFileName));
            Assert.AreEqual("old 1", ReadFolder("savegame1"));
            Assert.AreEqual("new 2", ReadFolder("savegame2"));
        }

        [Test]
        public void ReplacingASlotLeavesNothingOfTheOldOne()
        {
            CreateFolder("savegame1", "old");
            File.WriteAllText(Path.Combine(_folder, "savegame1", "tool.txt"), "belongs to the old game");
            CreateFolder("savegame1.gothic-unity-tmp", "new");

            SaveSlotFolderDomain.ReplaceSlotFolder(Path.Combine(_folder, "savegame1.gothic-unity-tmp"),
                Path.Combine(_folder, "savegame1"));

            CollectionAssert.AreEqual(new[] { "savegame1" },
                Directory.GetDirectories(_folder).Select(Path.GetFileName));
            Assert.AreEqual("new", ReadFolder("savegame1"));
            Assert.IsFalse(File.Exists(Path.Combine(_folder, "savegame1", "tool.txt")));
        }

        private void CreateFolder(string name, string content)
        {
            Directory.CreateDirectory(Path.Combine(_folder, name));
            File.WriteAllText(Path.Combine(_folder, name, "SAVEINFO.SAV"), content);
        }

        private string ReadFolder(string name)
        {
            return File.ReadAllText(Path.Combine(_folder, name, "SAVEINFO.SAV"));
        }
    }
}

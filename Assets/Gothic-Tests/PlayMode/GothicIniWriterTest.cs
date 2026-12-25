using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gothic.Core.Domain.Config;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// Guards saving menu settings into Gothic.ini. On case-sensitive file systems (Linux, Android) the file may be
    /// named GOTHIC.INI (Wine/Proton); the writer must update that file instead of failing on "Gothic.ini".
    /// Runs without a Gothic installation: each test writes into its own temp folder.
    /// </summary>
    public class GothicIniWriterTest
    {
        private string _systemDir;

        [SetUp]
        public void SetUp()
        {
            _systemDir = Path.Combine(Path.GetTempPath(), "GothicIniWriterTest_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_systemDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_systemDir))
                Directory.Delete(_systemDir, true);
        }

        [Test]
        public void WritesIntoFileWithOtherCasing()
        {
            var realIniPath = Path.Combine(_systemDir, "GOTHIC.INI");
            File.WriteAllLines(realIniPath, new[] { "[GAME]", "subTitles=1", "[SOUND]", "musicVolume=1" });

            new GothicIniWriter(Path.Combine(_systemDir, "Gothic.ini")).WriteSetting("GAME", "subTitles", "0");

            var lines = File.ReadAllLines(realIniPath);
            CollectionAssert.Contains(lines, "subTitles=0");
            CollectionAssert.Contains(lines, "musicVolume=1");
            CollectionAssert.DoesNotContain(lines, "subTitles=1");

            var fileNames = Directory.GetFiles(_systemDir).Select(Path.GetFileName).ToArray();
            CollectionAssert.AreEquivalent(new[] { "GOTHIC.INI", "GOTHIC.INI.Gothic.Unity.bak" }, fileNames,
                "Only the existing ini and its backup may exist - no second Gothic.ini.");
        }

        [Test]
        public void KeepsExistingBackupOfOtherCasing()
        {
            var realIniPath = Path.Combine(_systemDir, "GOTHIC.INI");
            var originalBackupPath = Path.Combine(_systemDir, "Gothic.ini.Gothic.Unity.bak");
            File.WriteAllLines(realIniPath, new[] { "[GAME]", "subTitles=1" });
            File.WriteAllLines(originalBackupPath, new[] { "[GAME]", "subTitles=original" });

            new GothicIniWriter(Path.Combine(_systemDir, "Gothic.ini")).WriteSetting("GAME", "subTitles", "0");

            CollectionAssert.Contains(File.ReadAllLines(originalBackupPath), "subTitles=original");
            Assert.AreEqual(2, Directory.GetFiles(_systemDir).Length, "The original backup must not get a twin.");
        }

        [Test]
        public void MissingIniDoesNotThrow()
        {
            // The writer logs an error instead - expected here.
            LogAssert.ignoreFailingMessages = true;

            Assert.DoesNotThrow(() =>
                new GothicIniWriter(Path.Combine(_systemDir, "Gothic.ini")).WriteSetting("GAME", "subTitles", "0"));
            Assert.IsEmpty(Directory.GetFiles(_systemDir));
        }

        [Test]
        public void CreatesMissingModKeyAtEndOfItsSection()
        {
            // New Balance (Gothic 2 mod) writes [AST] options the vanilla Gothic.ini doesn't have.
            var iniPath = Path.Combine(_systemDir, "Gothic.ini");
            File.WriteAllText(iniPath, "[GAME]\r\nsubTitles=1\r\n\r\n[AST]\r\nbOther=1\r\n\r\n[SOUND]\r\nmusicVolume=1\r\n");

            var writer = new GothicIniWriter(iniPath);
            writer.WriteSetting("AST", "bMainDiff", "1");
            writer.WriteSetting("AST", "bMainDiff", "0");

            Assert.AreEqual(
                "[GAME]\r\nsubTitles=1\r\n\r\n[AST]\r\nbOther=1\r\nbMainDiff=0\r\n\r\n[SOUND]\r\nmusicVolume=1\r\n",
                File.ReadAllText(iniPath));
        }

        [Test]
        public void CreatesMissingSectionAtEndOfFile()
        {
            var iniPath = Path.Combine(_systemDir, "Gothic.ini");
            File.WriteAllText(iniPath, "[GAME]\nsubTitles=1");

            new GothicIniWriter(iniPath).WriteSetting("KM", "difficulty", "hard");

            Assert.AreEqual("[GAME]\nsubTitles=1\n[KM]\ndifficulty=hard", File.ReadAllText(iniPath));
        }

        [Test]
        public void KeepsCommentsKeySpellingAndOtherBytes()
        {
            var iniPath = Path.Combine(_systemDir, "Gothic.ini");
            // 0xFC = an ANSI umlaut, no valid UTF-8 - it has to survive the write unchanged.
            var bytes = new List<byte>();
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes("[GAME]\r\n;subTitles=1\r\n; F"));
            bytes.Add(0xFC);
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes("r\r\n  SubTitles=1\r\n"));
            File.WriteAllBytes(iniPath, bytes.ToArray());

            new GothicIniWriter(iniPath).WriteSetting("GAME", "subTitles", "0");

            var expected = new List<byte>();
            expected.AddRange(System.Text.Encoding.ASCII.GetBytes("[GAME]\r\n;subTitles=1\r\n; F"));
            expected.Add(0xFC);
            expected.AddRange(System.Text.Encoding.ASCII.GetBytes("r\r\n  SubTitles=0\r\n"));
            CollectionAssert.AreEqual(expected, File.ReadAllBytes(iniPath));
        }

        [Test]
        public void FindsFirstSectionAfterUtf8Bom()
        {
            var iniPath = Path.Combine(_systemDir, "Gothic.ini");
            File.WriteAllText(iniPath, "[GAME]\nsubTitles=1\n", new System.Text.UTF8Encoding(true));

            new GothicIniWriter(iniPath).WriteSetting("GAME", "playLogoVideos", "0");

            Assert.AreEqual("[GAME]\nsubTitles=1\nplayLogoVideos=0\n", File.ReadAllText(iniPath));
        }

        [Test]
        public void RefusesKeysAndValuesThatBreakTheFile()
        {
            LogAssert.ignoreFailingMessages = true;
            var iniPath = Path.Combine(_systemDir, "Gothic.ini");
            File.WriteAllText(iniPath, "[GAME]\nsubTitles=1\n");
            var writer = new GothicIniWriter(iniPath);

            writer.WriteSetting("", "a", "1");
            writer.WriteSetting("GAME", "a=b", "1");
            writer.WriteSetting("GAME", "name", "x\n[EVIL]");

            Assert.AreEqual("[GAME]\nsubTitles=1\nname=x [EVIL]\n", File.ReadAllText(iniPath));
        }
    }
}

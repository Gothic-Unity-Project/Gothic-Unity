using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Architecture
{
    /// <summary>
    /// The quality level each build starts with (ProjectSettings/QualitySettings.asset, m_PerPlatformDefaultQuality):
    /// PCVR (Standalone) High, Quest/Pico (Android) Low. The Editor once wiped the list in a working copy, the PCVR
    /// build started at Low and lost its shadows (2026-12-22). Read as text: Unity has no API for the per-platform
    /// defaults.
    /// </summary>
    public class QualitySettingsGuardTest
    {
        private static readonly string _qualitySettingsPath = Path.Combine(
            Directory.GetParent(Application.dataPath)!.FullName, "ProjectSettings", "QualitySettings.asset");

        private List<string> _levelNames;
        private Dictionary<string, int> _platformDefaults;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            var yaml = File.ReadAllText(_qualitySettingsPath).Replace("\r\n", "\n");
            _levelNames = ReadLevelNames(yaml);
            _platformDefaults = ReadPlatformDefaults(yaml);
        }

        [Test]
        public void QualityLevels_AreLowMediumHigh()
        {
            Assert.That(_levelNames, Is.EqualTo(new[] { "Low", "Medium", "High" }));
        }

        [Test]
        public void Standalone_StartsAtHigh()
        {
            AssertDefault("Standalone", 2, "High");
        }

        [Test]
        public void Android_StartsAtLow()
        {
            AssertDefault("Android", 0, "Low");
        }

        private void AssertDefault(string platform, int level, string levelName)
        {
            Assert.That(_platformDefaults.ContainsKey(platform), Is.True,
                $"m_PerPlatformDefaultQuality has no {platform} - was it wiped? Found: " +
                string.Join(", ", _platformDefaults.Keys));
            Assert.That(_platformDefaults[platform], Is.EqualTo(level), platform);
            Assert.That(_levelNames[_platformDefaults[platform]], Is.EqualTo(levelName), platform);
        }

        /// <summary>
        /// m_QualitySettings: "  - serializedVersion: n" then "    name: X" per level, in index order.
        /// </summary>
        private static List<string> ReadLevelNames(string yaml)
        {
            var names = new List<string>();
            foreach (Match match in Regex.Matches(yaml, @"^  - serializedVersion: \d+\n    name: (.+)$",
                         RegexOptions.Multiline))
                names.Add(match.Groups[1].Value.Trim());
            return names;
        }

        /// <summary>
        /// "  m_PerPlatformDefaultQuality:" followed by "    Platform: level" lines.
        /// </summary>
        private static Dictionary<string, int> ReadPlatformDefaults(string yaml)
        {
            var defaults = new Dictionary<string, int>();
            var block = Regex.Match(yaml, @"^  m_PerPlatformDefaultQuality:[ ]*\n((?:    .+\n?)*)",
                RegexOptions.Multiline);
            if (!block.Success)
                return defaults;

            foreach (Match match in Regex.Matches(block.Groups[1].Value, @"^    (.+): (\d+)$", RegexOptions.Multiline))
                defaults[match.Groups[1].Value.Trim()] = int.Parse(match.Groups[2].Value);
            return defaults;
        }
    }
}

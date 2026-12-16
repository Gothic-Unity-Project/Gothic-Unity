using System.Collections.Generic;
using System.IO;
using Gothic.Core.Const;
using Gothic.Core.Domain.Chronicle;
using Gothic.Core.Domain.Localization;
using Gothic.Core.Models.Chronicle;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.Chronicle
{
    /// <summary>
    /// The Chronicle file format, the language fallback and the seen rule - without files of the player.
    /// </summary>
    public class ChronicleTest
    {
        private const string _sample = @"{
  ""version"": 1,
  ""categories"": [
    { ""id"": ""new"", ""title"": { ""en"": ""Newly forged"", ""DE"": ""Frisch geschmiedet"" },
      ""subtitle"": { ""en"": ""New in the game"" },
      ""icon"": { ""items"": [ ""ItMiHammer"", ""ItMi_Hammer"" ], ""texture"": ""ICON.TGA"" } },
    { ""id"": ""fixed"", ""title"": { ""en"": ""Meatbugs squashed"" } }
  ],
  ""releases"": [
    { ""id"": ""0.5.0"", ""date"": ""2027-03"", ""title"": { ""en"": ""Newer"" },
      ""sections"": [ { ""category"": ""fixed"", ""entries"": [ { ""en"": ""One"" } ] } ] },
    { ""id"": ""0.4.0"", ""date"": ""2026-12"", ""title"": { ""en"": ""Older"" },
      ""sections"": [
        { ""category"": ""new"", ""entries"": [ { ""en"": ""A"", ""de"": ""B"" }, { ""en"": ""C"" } ] },
        { ""category"": ""unknown"", ""entries"": [ { ""en"": ""dropped"" } ] }
      ] }
  ]
}";

        [Test]
        public void SampleParses()
        {
            var errors = new List<string>();

            var data = ChronicleParser.Parse(_sample, errors);

            Assert.AreEqual(1, data.Version);
            Assert.AreEqual(2, data.Categories.Count);
            Assert.AreEqual(2, data.Releases.Count);
            Assert.AreEqual("0.5.0", data.NewestReleaseId);

            var older = data.Releases[1];
            Assert.AreEqual("2026-12", older.Date);
            Assert.AreEqual(1, older.Sections.Count, "The section of an unknown category is skipped.");
            Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
            StringAssert.Contains("unknown", errors[0]);

            var section = older.Sections[0];
            Assert.AreEqual("new", section.Category.Id);
            Assert.AreEqual(2, section.Entries.Count);
            CollectionAssert.AreEqual(new[] { "ItMiHammer", "ItMi_Hammer" }, section.Category.Icon.Items);
            Assert.AreEqual("ICON.TGA", section.Category.Icon.Texture);
        }

        [Test]
        public void InvalidJsonIsAnError()
        {
            var errors = new List<string>();

            var data = ChronicleParser.Parse("{ not json", errors);

            Assert.AreEqual(1, errors.Count);
            Assert.IsNull(data.NewestReleaseId);
        }

        [Test]
        public void MissingLanguageFallsBackToEnglish()
        {
            var data = ChronicleParser.Parse(_sample, new List<string>());
            var category = data.Categories[0];
            var entries = data.Releases[1].Sections[0].Entries;

            Assert.AreEqual("Frisch geschmiedet", category.Title.Get("de"), "Language codes are case-insensitive.");
            Assert.AreEqual("Frisch geschmiedet", category.Title.Get("DE"));
            Assert.AreEqual("Newly forged", category.Title.Get("pl"));
            Assert.AreEqual("Newly forged", category.Title.Get(null));
            Assert.AreEqual("B", entries[0].Get("de"));
            Assert.AreEqual("C", entries[1].Get("de"));
            Assert.AreEqual(string.Empty, data.Categories[1].Subtitle.Get("en"), "No subtitle: empty.");
        }

        [Test]
        public void LocalizedTextParserRejectsNonObjects()
        {
            Assert.Throws<System.FormatException>(() => LocalizedTextParser.Parse(JToken.Parse("\"text\""), "entry"));
            Assert.AreEqual("x", LocalizedTextParser.Parse(JToken.Parse("{ \"EN\": \"x\" }")).Get("en"));
        }

        [Test]
        public void SeenRuleMarksOnlyTheNewest()
        {
            var domain = new ChronicleSeenDomain();
            var seen = new ChronicleSeenData();

            Assert.IsTrue(domain.IsUnseen(seen, "0.4.0"), "Nothing opened yet.");
            Assert.IsFalse(domain.IsUnseen(seen, null), "An empty Chronicle has nothing unseen.");

            Assert.IsTrue(domain.MarkSeen(seen, "0.4.0"));
            Assert.IsFalse(domain.IsUnseen(seen, "0.4.0"));
            Assert.IsFalse(domain.MarkSeen(seen, "0.4.0"), "Opening it again changes nothing (no write).");

            Assert.IsTrue(domain.IsUnseen(seen, "0.5.0"), "A newer release in the file is unseen again.");
            Assert.IsTrue(domain.MarkSeen(seen, "0.5.0"));
            Assert.AreEqual("0.5.0", seen.LastSeenReleaseId);
        }

        [Test]
        public void ShippedFileParsesCompletelyWithEnglishAndGerman()
        {
            var json = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, Constants.Chronicle.FolderName,
                Constants.Chronicle.FileName));
            var errors = new List<string>();

            var data = ChronicleParser.Parse(json, errors);

            Assert.IsEmpty(errors, string.Join("\n", errors));
            Assert.Greater(data.Releases.Count, 0);
            foreach (var category in data.Categories)
            {
                Assert.IsTrue(category.Title.Translations.ContainsKey("en"), category.Id);
                Assert.IsTrue(category.Title.Translations.ContainsKey("de"), category.Id);
            }

            foreach (var release in data.Releases)
            {
                Assert.IsTrue(release.Title.Translations.ContainsKey("de"), release.Id);
                foreach (var section in release.Sections)
                {
                    foreach (var entry in section.Entries)
                    {
                        Assert.IsTrue(entry.Translations.ContainsKey("en"), release.Id);
                        Assert.IsTrue(entry.Translations.ContainsKey("de"), entry.Get("en"));
                    }
                }
            }
        }
    }
}

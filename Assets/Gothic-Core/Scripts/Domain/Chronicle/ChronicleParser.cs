using System;
using System.Collections.Generic;
using Gothic.Core.Domain.Localization;
using Gothic.Core.Models.Chronicle;
using Newtonsoft.Json.Linq;

namespace Gothic.Core.Domain.Chronicle
{
    /// <summary>
    /// The Chronicle file format (Docs/chronicle.md) to ChronicleData, JSON only: no files, no scripts. What doesn't
    /// parse (a category, a release, a section) is skipped and named in errors; the rest is kept.
    /// </summary>
    public static class ChronicleParser
    {
        /// <summary>
        /// Format: { "version": 1, "categories": [ { "id", "title", "subtitle", "icon" } ],
        /// "releases": [ { "id", "date", "title", "sections": [ { "category", "entries": [ text ] } ] } ] }.
        /// Releases newest first. Ids must be unique.
        /// </summary>
        public static ChronicleData Parse(string json, List<string> errors)
        {
            var data = new ChronicleData();

            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (Exception e)
            {
                errors.Add($"The file isn't valid JSON: {e.Message}");
                return data;
            }

            data.Version = root.Value<int?>("version") ?? 0;

            if (root["categories"] is JArray categories)
                ParseCategories(categories, data, errors);
            else
                errors.Add("The file has no \"categories\" list.");

            if (root["releases"] is JArray releases)
                ParseReleases(releases, data, errors);
            else
                errors.Add("The file has no \"releases\" list.");

            return data;
        }

        private static void ParseCategories(JArray categories, ChronicleData data, List<string> errors)
        {
            var ids = new HashSet<string>();
            foreach (var token in categories)
            {
                var id = (token as JObject)?.Value<string>("id");
                try
                {
                    var category = ParseCategory(token as JObject);
                    if (!ids.Add(category.Id))
                        throw new FormatException("the id is used twice");

                    data.Categories.Add(category);
                }
                catch (Exception e)
                {
                    errors.Add($"Category {id ?? "(no id)"}: {e.Message}");
                }
            }
        }

        private static ChronicleCategory ParseCategory(JObject json)
        {
            if (json == null)
                throw new FormatException("an entry isn't an object");

            var category = new ChronicleCategory { Id = json.Value<string>("id") };
            if (string.IsNullOrEmpty(category.Id))
                throw new FormatException("the id is missing");

            LocalizedTextParser.Parse(json["title"], category.Title, "title");
            if (json["subtitle"] != null)
                LocalizedTextParser.Parse(json["subtitle"], category.Subtitle, "subtitle");

            if (json["icon"] is JObject icon)
            {
                category.Icon.Texture = icon.Value<string>("texture");
                if (icon["items"] is JArray items)
                {
                    foreach (var item in items)
                    {
                        var name = item.Value<string>();
                        if (!string.IsNullOrEmpty(name))
                            category.Icon.Items.Add(name);
                    }
                }
            }

            return category;
        }

        private static void ParseReleases(JArray releases, ChronicleData data, List<string> errors)
        {
            var ids = new HashSet<string>();
            foreach (var token in releases)
            {
                var id = (token as JObject)?.Value<string>("id");
                try
                {
                    var release = ParseRelease(token as JObject, data, errors);
                    if (!ids.Add(release.Id))
                        throw new FormatException("the id is used twice");

                    data.Releases.Add(release);
                }
                catch (Exception e)
                {
                    errors.Add($"Release {id ?? "(no id)"}: {e.Message}");
                }
            }
        }

        private static ChronicleRelease ParseRelease(JObject json, ChronicleData data, List<string> errors)
        {
            if (json == null)
                throw new FormatException("an entry isn't an object");

            var release = new ChronicleRelease
            {
                Id = json.Value<string>("id"),
                Date = json.Value<string>("date") ?? string.Empty
            };
            if (string.IsNullOrEmpty(release.Id))
                throw new FormatException("the id is missing");

            LocalizedTextParser.Parse(json["title"], release.Title, "title");

            if (json["sections"] is not JArray sections)
                throw new FormatException("the \"sections\" list is missing");

            foreach (var token in sections)
            {
                try
                {
                    release.Sections.Add(ParseSection(token as JObject, data));
                }
                catch (Exception e)
                {
                    errors.Add($"Release {release.Id}, a section: {e.Message}");
                }
            }

            return release;
        }

        private static ChronicleSection ParseSection(JObject json, ChronicleData data)
        {
            if (json == null)
                throw new FormatException("it isn't an object");

            var categoryId = json.Value<string>("category");
            var category = data.Categories.Find(i => i.Id == categoryId);
            if (category == null)
                throw new FormatException($"category {categoryId ?? "(none)"} isn't in \"categories\"");

            if (json["entries"] is not JArray entries)
                throw new FormatException("the \"entries\" list is missing");

            var section = new ChronicleSection { Category = category };
            foreach (var entry in entries)
                section.Entries.Add(LocalizedTextParser.Parse(entry, "entry"));

            return section;
        }
    }
}

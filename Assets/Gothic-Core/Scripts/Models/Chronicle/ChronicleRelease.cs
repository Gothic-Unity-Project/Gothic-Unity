using System.Collections.Generic;
using Gothic.Core.Models.Localization;

namespace Gothic.Core.Models.Chronicle
{
    /// <summary>
    /// One release of the Chronicle. Id is its version ("0.4.0"), Date as written in the file ("2026-12").
    /// </summary>
    public class ChronicleRelease
    {
        public string Id;
        public string Date;
        public readonly LocalizedText Title = new();
        public readonly List<ChronicleSection> Sections = new();
    }
}

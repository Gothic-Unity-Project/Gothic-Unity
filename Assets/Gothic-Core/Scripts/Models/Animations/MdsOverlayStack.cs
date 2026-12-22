using System;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Vm;

namespace Gothic.Core.Models.Animations
{
    /// <summary>
    /// The overlay model scripts of one NPC, oldest first like the engine's list: the scripts' (Mdl_ApplyOverlayMds,
    /// e.g. HUMANS_RELAXED.MDS) and the fight talents' (HUMANS_1HST1.MDS, set with Npc_SetTalentSkill). An animation
    /// comes from the newest overlay that has it, an overlay's aniDisable hides it from the older ones and the base
    /// MDS (AnimationService.ResolveMds). Which MDS plays an animation is remembered here, per NPC, until the list
    /// changes.
    /// </summary>
    public class MdsOverlayStack
    {
        // The fight talents' overlays: "{scheme}{suffix}{level}.MDS" (OpenGothic Npc::invalidateTalentOverlays).
        private static readonly (VmGothicEnums.Talent Talent, string Suffix)[] _talentOverlays =
        {
            (VmGothicEnums.Talent._1H, "_1HST"),
            (VmGothicEnums.Talent._2H, "_2HST"),
            (VmGothicEnums.Talent.Bow, "_BOWT"),
            (VmGothicEnums.Talent.Crossbow, "_CBOWT")
        };
        private const int _maxTalentLevel = 2;
        private const string _mdsExtension = ".MDS";

        // Every change gets a number never used before (all NPCs): equal numbers mean the same overlays.
        private static int _lastVersion;

        private readonly List<string> _overlays = new();
        // Animation name -> the MDS it's played from (null: no MDS has it), for the base MDS _sourcesBase.
        private readonly Dictionary<string, string> _sources = new(StringComparer.OrdinalIgnoreCase);
        private string _sourcesBase;

        public int Count => _overlays.Count;

        /// <summary>
        /// 0 is the oldest.
        /// </summary>
        public string this[int index] => _overlays[index];

        /// <summary>
        /// Changes with every change of the list, unique over all NPCs (0: never changed, no overlay).
        /// </summary>
        public int Version { get; private set; }

        /// <summary>
        /// The newest overlay the scripts applied (not a fight talent's), null without one - its MDH builds the body
        /// (e.g. a skeleton's HUMANS_SKELETON.MDS).
        /// </summary>
        public string NewestScriptOverlay { get; private set; }

        public bool Contains(string overlay)
        {
            return IndexOf(overlay) >= 0;
        }

        /// <summary>
        /// Mdl_ApplyOverlayMds: applied again, it's the newest one - not there twice, one removal ends it.
        /// </summary>
        public void Apply(string overlay)
        {
            if (string.IsNullOrEmpty(overlay))
                return;

            var index = IndexOf(overlay);
            if (index >= 0)
                _overlays.RemoveAt(index);
            _overlays.Add(overlay);
            Changed();
        }

        /// <summary>
        /// Below all others - an overlay older than everything applied so far (a fight talent missing in an older save).
        /// </summary>
        public void InsertOldest(string overlay)
        {
            if (string.IsNullOrEmpty(overlay) || Contains(overlay))
                return;

            _overlays.Insert(0, overlay);
            Changed();
        }

        /// <summary>
        /// Mdl_RemoveOverlayMds. false if it wasn't applied.
        /// </summary>
        public bool Remove(string overlay)
        {
            var index = IndexOf(overlay);
            if (index < 0)
                return false;

            _overlays.RemoveAt(index);
            Changed();
            return true;
        }

        public void Clear()
        {
            if (_overlays.Count == 0)
                return;

            _overlays.Clear();
            Changed();
        }

        /// <summary>
        /// The MDS remembered for the animation (null: none has it). false if not asked yet for this base MDS.
        /// </summary>
        public bool TryGetSource(string animName, string mdsBase, out string mds)
        {
            if (!ReferenceEquals(mdsBase, _sourcesBase) && !string.Equals(mdsBase, _sourcesBase,
                    StringComparison.OrdinalIgnoreCase))
            {
                _sources.Clear();
                _sourcesBase = mdsBase;
            }
            return _sources.TryGetValue(animName, out mds);
        }

        /// <summary>
        /// Remembers the MDS of the animation - after TryGetSource for the same base MDS.
        /// </summary>
        public void SetSource(string animName, string mds)
        {
            _sources[animName] = mds;
        }

        /// <summary>
        /// The fight talent's overlay of a model, e.g. HUMANS_1HST2.MDS for HUMANS.MDS with 1H on level 2. Null for
        /// level 0, talents without one and models without a name.
        /// </summary>
        public static string GetTalentOverlayName(string mdsBase, VmGothicEnums.Talent talent, int level)
        {
            if (level <= 0 || string.IsNullOrEmpty(mdsBase))
                return null;

            foreach (var (overlayTalent, suffix) in _talentOverlays)
            {
                if (overlayTalent == talent)
                    return $"{GetScheme(mdsBase)}{suffix}{Math.Min(level, _maxTalentLevel)}{_mdsExtension}";
            }
            return null;
        }

        /// <summary>
        /// All overlay names a talent can have on this model (each level), to remove the old level's.
        /// </summary>
        public static IEnumerable<string> GetTalentOverlayNames(string mdsBase, VmGothicEnums.Talent talent)
        {
            for (var level = 1; level <= _maxTalentLevel; level++)
            {
                var name = GetTalentOverlayName(mdsBase, talent, level);
                if (name != null)
                    yield return name;
            }
        }

        /// <summary>
        /// The talents that have an overlay (1H, 2H, bow, crossbow).
        /// </summary>
        public static IEnumerable<VmGothicEnums.Talent> TalentsWithOverlay
        {
            get
            {
                foreach (var (talent, _) in _talentOverlays)
                    yield return talent;
            }
        }

        /// <summary>
        /// A fight talent's overlay of any model (HUMANS_1HST1.MDS, ORC_2HST2.MDS, ...).
        /// </summary>
        public static bool IsTalentOverlay(string overlay)
        {
            if (overlay == null || !overlay.EndsWith(_mdsExtension, StringComparison.OrdinalIgnoreCase))
                return false;

            var levelIndex = overlay.Length - _mdsExtension.Length - 1;
            if (levelIndex < 0 || overlay[levelIndex] < '1' || overlay[levelIndex] > '0' + _maxTalentLevel)
                return false;

            foreach (var (_, suffix) in _talentOverlays)
            {
                var suffixIndex = levelIndex - suffix.Length;
                if (suffixIndex > 0 &&
                    string.Compare(overlay, suffixIndex, suffix, 0, suffix.Length, StringComparison.OrdinalIgnoreCase) == 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The model's name without its file extension: HUMANS.MDS -> HUMANS (OpenGothic visualSkeletonScheme).
        /// </summary>
        private static string GetScheme(string mdsBase)
        {
            var dot = mdsBase.LastIndexOf('.');
            return dot > 0 ? mdsBase.Substring(0, dot) : mdsBase;
        }

        /// <summary>
        /// "A, B" oldest first, "none" without any - for logs.
        /// </summary>
        public override string ToString()
        {
            return _overlays.Count == 0 ? "none" : string.Join(", ", _overlays);
        }

        private int IndexOf(string overlay)
        {
            if (overlay == null)
                return -1;

            for (var i = 0; i < _overlays.Count; i++)
            {
                if (_overlays[i].EqualsIgnoreCase(overlay))
                    return i;
            }
            return -1;
        }

        private void Changed()
        {
            Version = ++_lastVersion;
            _sources.Clear();

            NewestScriptOverlay = null;
            for (var i = _overlays.Count - 1; i >= 0; i--)
            {
                if (IsTalentOverlay(_overlays[i]))
                    continue;
                NewestScriptOverlay = _overlays[i];
                break;
            }
        }
    }
}

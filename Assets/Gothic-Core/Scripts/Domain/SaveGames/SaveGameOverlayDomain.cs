using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using JetBrains.Annotations;
using Reflex.Attributes;
using ZenKit.Vobs;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// The overlay list of an NPC in a save game: Gothic 1 also stores the overlays of the talent skills, we derive
    /// them from the talents (added for the save, dropped when loading).
    /// </summary>
    public class SaveGameOverlayDomain
    {
        // Overlays Gothic applies itself for a talent skill (OpenGothic: Npc::invalidateTalentOverlays). The talent is
        // the state, we derive the combat overlay from it when a weapon is drawn: they're written into saves only.
        private static readonly Regex _talentOverlayPattern =
            new("_(1HST[12]|2HST[12]|BOWT[12]|CBOWT[12]|ACROBATIC)\\.MDS$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Talent skill -> overlay suffix of the scheme (HUMANS_1HST1.MDS). Skill 1 and 2, acrobatics only 1.
        private static readonly (VmGothicEnums.Talent Talent, string Suffix, int MaxSkill)[] _talentOverlays =
        {
            (VmGothicEnums.Talent._1H, "_1HST", 2),
            (VmGothicEnums.Talent._2H, "_2HST", 2),
            (VmGothicEnums.Talent.Bow, "_BOWT", 2),
            (VmGothicEnums.Talent.Crossbow, "_CBOWT", 2),
            (VmGothicEnums.Talent.Acrobat, "_ACROBATIC", 1)
        };

        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        // Whether an overlay exists in the installation (e.g. no ORC_1HST1.MDS): Gothic only writes existing ones.
        private readonly Dictionary<string, bool> _isOverlayExisting = new(StringComparer.OrdinalIgnoreCase);


        /// <summary>
        /// G1's overlay list holds the overlays of the talent skills too (HUMANS_1HST1.MDS), before the script ones
        /// (SaveCompare dumps; their order among each other follows the scripts' Npc_SetTalentSkill calls, we write
        /// them by talent). G2 writes none (its skeletons apply them by script). We add them for the save. Returns the
        /// undo step.
        /// </summary>
        public Action AddTalentOverlays(NpcContainer npc)
        {
            var vob = npc.Vob;
            var scheme = GetSkeletonScheme(npc.Props?.MdsNameBase);
            if (vob == null || scheme == null || !_contextGameVersionService.SavesTalentOverlays)
                return () => { };

            var before = vob.Overlays;
            var scriptOverlays = before.Where(i => !_talentOverlayPattern.IsMatch(i)).ToList();
            var overlays = new List<string>();
            foreach (var (talent, suffix, maxSkill) in _talentOverlays)
            {
                if ((int)talent >= vob.TalentCount)
                    continue;

                var skill = Math.Min(vob.GetTalent((int)talent)?.Skill ?? 0, maxSkill);
                if (skill <= 0)
                    continue;

                var overlay = maxSkill == 1 ? $"{scheme}{suffix}.MDS" : $"{scheme}{suffix}{skill}.MDS";
                if (IsOverlayExisting(overlay))
                    overlays.Add(overlay);
            }

            overlays.AddRange(scriptOverlays);
            vob.Overlays = overlays;
            return () => vob.Overlays = before;
        }

        /// <summary>
        /// HUMANS.MDS -> HUMANS (OpenGothic: visualSkeletonScheme).
        /// </summary>
        [CanBeNull]
        private static string GetSkeletonScheme([CanBeNull] string mdsName)
        {
            if (string.IsNullOrEmpty(mdsName))
                return null;

            var dot = mdsName.LastIndexOf('.');
            return (dot < 0 ? mdsName : mdsName[..dot]).ToUpperInvariant();
        }

        private bool IsOverlayExisting(string overlay)
        {
            if (_isOverlayExisting.TryGetValue(overlay, out var isExisting))
                return isExisting;

            isExisting = _resourceCacheService.TryGetModelScript(overlay, false) != null;
            _isOverlayExisting[overlay] = isExisting;
            return isExisting;
        }

        /// <summary>
        /// The saved overlays an NPC gets back when loading (RestoreOverlays()).
        /// </summary>
        public List<string> GetOverlaysToRestore(INpc vob)
        {
            // G1: the talent overlays in the list are derived from the talents again. G2's list has script ones only.
            return vob.Overlays
                .Where(i => !_contextGameVersionService.SavesTalentOverlays || !_talentOverlayPattern.IsMatch(i))
                .ToList();
        }

        /// <summary>
        /// The constructor applied its overlays again (Mdl_ApplyOverlayMds). The saved list wins, without the talent
        /// overlays (derived from the talents). The animation system plays the last one.
        /// </summary>
        public static void RestoreOverlays(NpcContainer npc, List<string> overlays)
        {
            npc.Vob.Overlays = overlays;
            if (npc.Props == null)
                return;

            // We play one overlay: a script's talent overlay (G2 skeletons: HUMANS_SKELETON.MDS, HUMANS_1HST1.MDS, ...)
            // isn't the NPC's look.
            npc.Props.MdsNameOverlay = overlays.LastOrDefault(i => !_talentOverlayPattern.IsMatch(i)) ??
                                       overlays.LastOrDefault();
            npc.Props.MdsNameRoutineOverlay = npc.Props.MdsNameOverlay;
        }
    }
}

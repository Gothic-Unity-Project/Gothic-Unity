using System.Collections.Generic;
using Gothic.Core.Domain.SaveGames;
using Gothic.Core.Models.SaveGames;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.SaveGames
{
    /// <summary>
    /// A loaded NPC is found again by its instance and the position it was saved at (section core.npcPoses).
    /// </summary>
    public class NpcPosesSaveSectionTest
    {
        private static readonly List<NpcPoseSaveEntry> _entries = new()
        {
            new NpcPoseSaveEntry { Instance = "BAU_731_MAIK", Position = new Vector3(-564.9f, 3.7f, -1066.4f) },
            new NpcPoseSaveEntry { Instance = "SHEEP", Position = new Vector3(10f, 0f, 10f) },
            new NpcPoseSaveEntry { Instance = "SHEEP", Position = new Vector3(12f, 0f, 10f) }
        };

        [Test]
        public void FindsTheNpcAtItsSavedPosition()
        {
            var index = NpcPosesSaveSection.FindNearest(_entries, "bau_731_maik", new Vector3(-564.9f, 3.7f, -1066.4f),
                NpcPosesSaveSection.MatchDistance);

            Assert.AreEqual(0, index);
        }

        [Test]
        public void TheNearestOfTheSameInstanceWins()
        {
            var index = NpcPosesSaveSection.FindNearest(_entries, "SHEEP", new Vector3(11.9f, 0f, 10f),
                NpcPosesSaveSection.MatchDistance);

            Assert.AreEqual(2, index);
        }

        [Test]
        public void ANpcElsewhereIsNoMatch()
        {
            var index = NpcPosesSaveSection.FindNearest(_entries, "BAU_731_MAIK", new Vector3(-560f, 3.7f, -1066.4f),
                NpcPosesSaveSection.MatchDistance);

            Assert.AreEqual(-1, index);
        }

        [Test]
        public void AnotherInstanceIsNoMatch()
        {
            var index = NpcPosesSaveSection.FindNearest(_entries, "BAU_732_OTHER", new Vector3(-564.9f, 3.7f, -1066.4f),
                NpcPosesSaveSection.MatchDistance);

            Assert.AreEqual(-1, index);
        }
    }
}

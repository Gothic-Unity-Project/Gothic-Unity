using System.Collections.Generic;
using Gothic.Core.Domain.Video;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Video
{
    /// <summary>
    /// Videos come from the disk folder first, then from the mounted archives (The Chronicles of Myrtana 2.0, a Gothic 2
    /// mod, ships INTROKM.BIK only in KM_Videos.mod). An extracted copy is reused while its marker matches.
    /// </summary>
    public class VideoSourceRuleTest
    {
        private static readonly List<string> DiskPaths = new()
        {
            "C:/Gothic II/_work/Data/Video/Intro.bik",
            "C:/Gothic II/_work/Data/Video/Logo1.BIK"
        };

        [TestCase("INTRO.BIK", "C:/Gothic II/_work/Data/Video/Intro.bik")]
        [TestCase("intro", "C:/Gothic II/_work/Data/Video/Intro.bik")]
        [TestCase("IntroKm.bik", null)]
        public void FindDiskPath(string fileName, string expected)
        {
            Assert.AreEqual(expected, VideoSourceRule.FindDiskPath(fileName, DiskPaths));
        }

        [Test]
        public void ArchiveOnlyVideos_DiskWinsAndOnlyBink()
        {
            var archive = new[] { "INTRO.BIK", "INTROKM.BIK", "INTROKM.SRT", "OUTROKM.BIK", "outrokm.bik" };

            var result = VideoSourceRule.ArchiveOnlyVideos(archive, DiskPaths);

            CollectionAssert.AreEqual(new[] { "INTROKM.BIK", "OUTROKM.BIK" }, result);
        }

        [Test]
        public void ArchiveOnlyVideos_NoDiskFolder()
        {
            var result = VideoSourceRule.ArchiveOnlyVideos(new[] { "INTROKM.BIK" }, new List<string>());

            CollectionAssert.AreEqual(new[] { "INTROKM.BIK" }, result);
        }

        [TestCase("IntroKm.bik", "INTROKM.BIK")]
        [TestCase("INTROKM", "INTROKM.BIK")]
        [TestCase("Extro.bik", null)]
        public void FindArchiveEntry(string fileName, string expected)
        {
            Assert.AreEqual(expected, VideoSourceRule.FindArchiveEntry(fileName, new[] { "INTROKM.BIK" }));
        }

        [Test]
        public void IsCachedCopyCurrent()
        {
            var marker = VideoSourceRule.CreateMarker(202_000_000, 1_700_000_000);

            Assert.IsTrue(VideoSourceRule.IsCachedCopyCurrent(202_000_000, marker, 1_700_000_000));
            // A broken copy (shorter), a rebuilt archive (other timestamp), no copy, no or a broken marker.
            Assert.IsFalse(VideoSourceRule.IsCachedCopyCurrent(100_000_000, marker, 1_700_000_000));
            Assert.IsFalse(VideoSourceRule.IsCachedCopyCurrent(202_000_000, marker, 1_800_000_000));
            Assert.IsFalse(VideoSourceRule.IsCachedCopyCurrent(null, marker, 1_700_000_000));
            Assert.IsFalse(VideoSourceRule.IsCachedCopyCurrent(202_000_000, null, 1_700_000_000));
            Assert.IsFalse(VideoSourceRule.IsCachedCopyCurrent(202_000_000, "garbage", 1_700_000_000));
        }
    }
}

using Gothic.Core.Models.Animations;
using Gothic.Core.Models.Vm;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Animations
{
    /// <summary>
    /// An NPC's overlays (MdsOverlayStack): oldest first, applied again = the newest, the fight talents' names per
    /// model, the newest overlay of the scripts for the body, the per-NPC lookup cache cleared on every change.
    /// </summary>
    public class MdsOverlayStackTest
    {
        [Test]
        public void ApplyAgainMovesToNewest()
        {
            var stack = new MdsOverlayStack();
            stack.Apply("HUMANS_RELAXED.MDS");
            stack.Apply("HUMANS_1HST1.MDS");
            stack.Apply("humans_relaxed.mds");

            Assert.AreEqual(2, stack.Count);
            Assert.AreEqual("HUMANS_1HST1.MDS", stack[0]);
            Assert.AreEqual("humans_relaxed.mds", stack[1]);
        }

        [Test]
        public void RemoveEndsIt()
        {
            var stack = new MdsOverlayStack();
            stack.Apply("HUMANS_RELAXED.MDS");

            Assert.IsTrue(stack.Remove("Humans_Relaxed.mds"));
            Assert.IsFalse(stack.Remove("Humans_Relaxed.mds"));
            Assert.AreEqual(0, stack.Count);
        }

        [Test]
        public void InsertOldestGoesBelowAll()
        {
            var stack = new MdsOverlayStack();
            stack.Apply("HUMANS_CORTEZ.MDS");
            stack.InsertOldest("HUMANS_1HST2.MDS");

            Assert.AreEqual("HUMANS_1HST2.MDS", stack[0]);
            Assert.AreEqual("HUMANS_CORTEZ.MDS", stack[1]);
        }

        [Test]
        public void TalentOverlayNames()
        {
            Assert.AreEqual("HUMANS_1HST1.MDS",
                MdsOverlayStack.GetTalentOverlayName("HUMANS.MDS", VmGothicEnums.Talent._1H, 1));
            Assert.AreEqual("Humans_2HST2.MDS",
                MdsOverlayStack.GetTalentOverlayName("Humans.mds", VmGothicEnums.Talent._2H, 2));
            Assert.AreEqual("HUMANS_CBOWT2.MDS",
                MdsOverlayStack.GetTalentOverlayName("HUMANS", VmGothicEnums.Talent.Crossbow, 5));
            Assert.IsNull(MdsOverlayStack.GetTalentOverlayName("HUMANS.MDS", VmGothicEnums.Talent._1H, 0));
            Assert.IsNull(MdsOverlayStack.GetTalentOverlayName("HUMANS.MDS", VmGothicEnums.Talent.Acrobat, 1));
        }

        [Test]
        public void TalentOverlaysAreRecognized()
        {
            Assert.IsTrue(MdsOverlayStack.IsTalentOverlay("HUMANS_1HST1.MDS"));
            Assert.IsTrue(MdsOverlayStack.IsTalentOverlay("humans_cbowt2.mds"));
            Assert.IsTrue(MdsOverlayStack.IsTalentOverlay("HUMANS_BOWT1.MDS"));
            Assert.IsFalse(MdsOverlayStack.IsTalentOverlay("HUMANS_RELAXED.MDS"));
            Assert.IsFalse(MdsOverlayStack.IsTalentOverlay("HUMANS_1HST3.MDS"));
            Assert.IsFalse(MdsOverlayStack.IsTalentOverlay("_1HST1.MDS"));
        }

        [Test]
        public void NewestScriptOverlaySkipsTalents()
        {
            var stack = new MdsOverlayStack();
            stack.Apply("HUMANS_SKELETON.MDS");
            stack.Apply("HUMANS_1HST1.MDS");

            Assert.AreEqual("HUMANS_SKELETON.MDS", stack.NewestScriptOverlay);
            stack.Remove("HUMANS_SKELETON.MDS");
            Assert.IsNull(stack.NewestScriptOverlay);
        }

        [Test]
        public void ChangeClearsLookupCacheAndVersion()
        {
            var stack = new MdsOverlayStack();
            stack.Apply("HUMANS_RELAXED.MDS");
            var version = stack.Version;
            stack.TryGetSource("S_WALKL", "HUMANS.MDS", out _);
            stack.SetSource("S_WALKL", "HUMANS_RELAXED.MDS");

            Assert.IsTrue(stack.TryGetSource("s_WalkL", "HUMANS.MDS", out var source));
            Assert.AreEqual("HUMANS_RELAXED.MDS", source);
            Assert.IsFalse(stack.TryGetSource("S_WALKL", "ORC.MDS", out _), "another base MDS asks again");

            stack.TryGetSource("S_WALKL", "HUMANS.MDS", out _);
            stack.SetSource("S_WALKL", "HUMANS_RELAXED.MDS");
            stack.Apply("HUMANS_TIRED.MDS");
            Assert.AreNotEqual(version, stack.Version);
            Assert.IsFalse(stack.TryGetSource("S_WALKL", "HUMANS.MDS", out _));
        }
    }
}

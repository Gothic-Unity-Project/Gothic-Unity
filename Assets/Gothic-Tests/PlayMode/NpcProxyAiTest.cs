using Gothic.Core.Models.Proxy;
using Gothic.Core.Models.Vm;
using NUnit.Framework;
using ZenKit;
using ZenKit.Vobs;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// An NPC which was never inserted has no AI object once we leave its world. Coming back in the same session has
    /// to create it again: without it, walking and drawing or sheathing a weapon fail.
    /// </summary>
    public class NpcProxyAiTest
    {
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // See SaveGameZenKitTest: the game's ZenKit log callback is dangling after a domain reload.
            ZenKit.Logger.SetDefault(LogLevel.Error);
        }

        [Test]
        public void MissingAiIsCreatedLikeAfterLoading()
        {
            var npc = new NpcProxy(new Npc());
            var walkModeAfterLoading = npc.AiHuman.WalkMode;
            npc.Ai = null;
            Assert.IsNull(npc.Ai);

            npc.EnsureAi();

            Assert.NotNull(npc.AiHuman);
            Assert.AreEqual(walkModeAfterLoading, npc.AiHuman.WalkMode);
            Assert.NotNull(npc.GetVob().Ai, "The saved VOB has to have it, not only its wrapper.");
        }

        [Test]
        public void ExistingAiIsKept()
        {
            var npc = new NpcProxy(new Npc());
            npc.AiHuman.WalkMode = (int)VmGothicEnums.WalkMode.Sneak;
            npc.AiHuman.WaterLevel = 1;

            npc.EnsureAi();

            Assert.AreEqual((int)VmGothicEnums.WalkMode.Sneak, npc.AiHuman.WalkMode);
            Assert.AreEqual(1, npc.AiHuman.WaterLevel);
        }
    }
}

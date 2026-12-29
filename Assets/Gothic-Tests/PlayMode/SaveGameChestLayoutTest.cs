using System.Linq;
using Gothic.Core.Domain.SaveGames;
using Gothic.Core.Extensions;
using NUnit.Framework;
using ZenKit;
using ZenKit.Vobs;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// In a world read from a save, a chest's item objects are its content, not its `contains` text.
    /// </summary>
    public class SaveGameChestLayoutTest
    {
        private const string _initialContents = "ITMI_GOLD:50,ITFO_APPLE:2";


        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // See SaveGameZenKitTest: the game's ZenKit log callback is dangling after a domain reload.
            ZenKit.Logger.SetDefault(LogLevel.Error);
        }

        [Test]
        public void ChestsWithoutItemObjectsAreEmpty()
        {
            var chests = new[]
            {
                new Container { Contents = _initialContents },
                new Container { Contents = _initialContents }
            };

            new SaveGameVobDomain().ToRuntimeLayout(chests);

            foreach (var chest in chests)
                Assert.IsEmpty(chest.UnpackContainerContents());
        }

        [Test]
        public void ItemObjectsAreTheContentOfEachChest()
        {
            var filled = new Container { Contents = _initialContents };
            filled.AddItem(new Item { Instance = "ITMW_1H_SWORD_01", Amount = 1 });
            filled.AddItem(new Item { Instance = "ITPO_HEALTH_01", Amount = 3 });
            var looted = new Container { Contents = _initialContents };

            new SaveGameVobDomain().ToRuntimeLayout(new[] { filled, looted });

            CollectionAssert.AreEqual(new[] { "ITMW_1H_SWORD_01:1", "ITPO_HEALTH_01:3" },
                filled.UnpackContainerContents().Select(i => $"{i.Name}:{i.Amount}"));
            Assert.AreEqual(0, filled.ItemCount, "The item objects moved into the contents.");
            Assert.IsEmpty(looted.UnpackContainerContents());
        }
    }
}

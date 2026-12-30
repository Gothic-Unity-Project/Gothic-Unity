using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gothic.Core.Domain.Config;
using Gothic.Core.Domain.SaveGames;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Vob;
using NUnit.Framework;
using ZenKit;
using ZenKit.Vobs;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// Regression tests for the ZenKit behaviour our save games rely on (see Docs/save-game.md).
    /// Tests which need world files are ignored without a configured Gothic installation (GameSettings.json).
    /// </summary>
    public class SaveGameZenKitTest
    {
        // Mounting all VDFs takes a while. Like ResourceCacheService, we mount them once per game version.
        private static readonly Dictionary<GameVersion, Vfs> _vfsCache = new();

        private readonly List<string> _tempFolders = new();

        /// <summary>
        /// ZenKit keeps the log callback of the last game start (BootstrapService.AwakeUnity). After the domain reload
        /// of a test run, it points to freed memory and the first ZenKit log message crashes Unity. Tests don't start
        /// the game, we therefore use ZenKit's own logger.
        /// </summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            ZenKit.Logger.SetDefault(LogLevel.Error);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var folder in _tempFolders.Where(Directory.Exists))
                Directory.Delete(folder, true);

            _tempFolders.Clear();
        }

        [Test]
        public void ConfigItemsAreRead()
        {
            var items = "ITFO_APPLE:5;ITMW_1H_SWORD_01,ITPO_HEALTH_01:2".UnpackItems();

            Assert.AreEqual(3, items.Count);
            Assert.AreEqual("ITMW_1H_SWORD_01", items[1].Name);
            Assert.AreEqual(1, items[1].Amount, "An item without amount counts once.");
            Assert.AreEqual(0, ((string)null).UnpackItems().Count);
        }

        /// <summary>
        /// Broken entries of Gothic's own chests (G1 WORLD.ZEN, G2 NEWWORLD.ZEN) are dropped like in Gothic.
        /// </summary>
        [TestCase("ITMINUGGET:521,,ITFO_POTION_MANA_03", "ITMINUGGET:521")]
        [TestCase("ItMi_Gold:55;ItFoMutton:5;ItPo_Health_02:3", "ItMi_Gold:55")]
        [TestCase("ItMw_1H_VLK_Dagger,ItMi_Gold:25;ItFo_Bread:2", "ItMw_1H_VLK_Dagger:1,ItMi_Gold:25")]
        [TestCase("ITFO_X:abc", "ITFO_X:1")]
        [TestCase("", "")]
        public void ChestContentsAreReadLikeGothic(string contents, string expected)
        {
            var chest = new Container { Contents = contents };
            Assert.AreEqual(expected, ToText(chest.GetContentItems()));

            chest.SetContentItems(chest.GetContentItems());
            Assert.AreEqual(expected, ToText(chest.GetContentItems()), "Writing the items back changes nothing.");
        }

        [Test]
        public void InventoryItemsAreWrittenPerCategory()
        {
            var npc = new Npc();
            // Gothic ends a category with ',' when an equipped item left it (G1 saves, e.g. SFB_1000_SENYAN).
            npc.SetPacked((int)VmGothicEnums.InvCats.InvWeapon, "ITMW_1H_NAILMACE_01:1,");

            var categories = npc.GetAllContentItems();
            Assert.AreEqual(Npc.PackedCount, categories.Count);
            Assert.AreEqual("ITMW_1H_NAILMACE_01:1", ToText(categories[(int)VmGothicEnums.InvCats.InvWeapon]));

            categories[(int)VmGothicEnums.InvCats.InvWeapon].Clear();
            categories[(int)VmGothicEnums.InvCats.InvFood].Add(new ContentItem("ITFO_APPLE", 5));
            npc.SetAllContentItems(categories);

            Assert.AreEqual(0, npc.GetPackedItemCount((int)VmGothicEnums.InvCats.InvWeapon));
            Assert.AreEqual("ITFO_APPLE:5", ToText(npc.GetContentItems((int)VmGothicEnums.InvCats.InvFood)));
        }

        /// <summary>
        /// ZenKitCAPI's AiVars setter copied bytes instead of ints (fixed in binaries 1.8.2).
        /// </summary>
        [Test]
        public void AiVarsAreWrittenCompletely()
        {
            var values = Enumerable.Range(1, 50).ToArray();

            var npc = new Npc { AiVars = values };
            CollectionAssert.AreEqual(values, npc.AiVars.Take(50));
        }

        /// <summary>
        /// A new Npc has PhysicsEnabled=true. G1 save games become unreadable then (ZenKit reads a rigid body which
        /// wasn't written). SaveGameNpcDomain.ClearPhysicsFlag() needs to be called before saving.
        /// </summary>
        [Test]
        public void G1WorldSaveRoundTrip()
        {
            var world = LoadWorld(GameVersion.Gothic1, "WORLD.ZEN");
            var item = (Item)Walk(world.RootObjects).First(i => i.Type == VirtualObjectType.oCItem);
            item.Amount = 7;

            var npc = new Npc { Name = "PC_HERO", NpcInstance = "PC_HERO", Level = 5, Xp = 1234, Player = true };
            npc.SetPacked((int)VmGothicEnums.InvCats.InvFood, "ITFOAPPLE:5,ITFOBEER:2");
            npc.AddItem(new Item
            {
                Name = "ITMW_1H_SWORD_01",
                Instance = "ITMW_1H_SWORD_01",
                Amount = 1,
                Flags = (int)VmGothicEnums.ItemFlags.ItemActive,
                PhysicsEnabled = false
            });
            npc.AiVars = Enumerable.Range(1, 50).ToArray();

            world.RootObjects = new List<IVirtualObject> { npc, item };
            world.Npcs = new List<Npc>();
            new SaveGameNpcDomain().ClearPhysicsFlag(world.RootObjects);

            // Loading a broken G1 save allocates memory endlessly. Fail before.
            Assert.IsFalse(Walk(world.RootObjects).Any(i => i.PhysicsEnabled), "PhysicsEnabled needs to be cleared.");

            var loadedWorld = SaveAndLoad(GameVersion.Gothic1, world, "WORLD");

            var loadedItem = loadedWorld.RootObjects.OfType<IItem>().Single();
            var loadedNpc = loadedWorld.RootObjects.OfType<INpc>().Single();
            Assert.AreEqual(7, loadedItem.Amount);
            Assert.IsTrue(loadedNpc.Player);
            Assert.AreEqual(5, loadedNpc.Level);
            Assert.AreEqual(1234, loadedNpc.Xp);
            Assert.AreEqual(50, loadedNpc.AiVars[49]);
            Assert.AreEqual("ITFOAPPLE:5,ITFOBEER:2", loadedNpc.GetPacked((int)VmGothicEnums.InvCats.InvFood));
            Assert.AreEqual("ITMW_1H_SWORD_01", loadedNpc.Items.Single().Instance, "Equipment is stored as items.");
        }

        /// <summary>
        /// G2 has one packed string: ZenKit joins our categories with ',' like Gothic and loads them into category 0.
        /// </summary>
        [Test]
        public void G2PackedInventoryRoundTrip()
        {
            var world = LoadWorld(GameVersion.Gothic2, "NEWWORLD.ZEN");
            var npc = new Npc { Name = "PC_HERO", NpcInstance = "PC_HERO", PhysicsEnabled = false };
            npc.SetPacked(1, "ITMW_1H_BAU_MACE:1");
            npc.SetPacked(5, "ITFO_APPLE:3,ITPO_HEALTH_01:2");
            world.RootObjects = new List<IVirtualObject> { npc };
            world.Npcs = new List<Npc>();

            var loadedWorld = SaveAndLoad(GameVersion.Gothic2, world, "NEWWORLD");

            var loadedNpc = loadedWorld.RootObjects.OfType<INpc>().Single();
            Assert.AreEqual("ITMW_1H_BAU_MACE:1,ITFO_APPLE:3,ITPO_HEALTH_01:2", loadedNpc.GetPacked(0));
            Assert.AreEqual(ZenKitExtension.NoTimer, loadedNpc.NextOnTimer, "Gothic's value for no timer.");
        }

        /// <summary>
        /// Rain is saved in the sky controller, which worlds from a .zen don't have (needs binaries 1.8.5).
        /// </summary>
        [TestCase(GameVersion.Gothic1, "WORLD")]
        [TestCase(GameVersion.Gothic2, "NEWWORLD")]
        public void SkyControllerRoundTrip(GameVersion version, string worldName)
        {
            var world = LoadWorld(version, $"{worldName}.ZEN");
            Assert.IsNull(world.SkyController, "A .zen has no sky controller.");
            world.RootObjects = new List<IVirtualObject>();
            world.Npcs = new List<Npc>();
            world.SkyController = new SkyController { MasterTime = 0.5f, RainStart = 0.3f, RainStop = 0.4f };

            var skyController = SaveAndLoad(version, world, worldName).SkyController;

            Assert.AreEqual(0.5f, skyController.MasterTime);
            Assert.AreEqual(0.3f, skyController.RainStart);
            Assert.AreEqual(0.4f, skyController.RainStop);
            Assert.AreEqual(0f, skyController.RainWeight, "Unset values are 0, like in Gothic's saves.");
        }

        private static string ToText(IEnumerable<ContentItem> items)
        {
            return string.Join(",", items.Select(i => $"{i.Name}:{i.Amount}"));
        }

        private World SaveAndLoad(GameVersion version, World world, string worldName)
        {
            var folder = Path.Combine(Path.GetTempPath(), $"GothicUnity-SaveGameTest-{Guid.NewGuid():N}");
            _tempFolders.Add(folder);

            var save = new SaveGame(version);
            save.Metadata.Title = "SaveGameZenKitTest";
            save.Metadata.World = worldName;
            save.Thumbnail = CreateThumbnail();
            Assert.IsTrue(save.Save(folder, world, worldName));

            var loaded = new SaveGame(version);
            Assert.IsTrue(loaded.Load(folder), "An empty THUMB.SAV would make Load() fail.");
            return loaded.LoadWorld(worldName);
        }

        private static Texture CreateThumbnail()
        {
            var builder = new TextureBuilder(4, 4);
            builder.AddMipmap(new byte[4 * 4 * 2], TextureFormat.R5G6B5);
            return builder.Build(TextureFormat.R5G6B5);
        }

        private static World LoadWorld(GameVersion version, string worldName)
        {
            string root;
            try
            {
                var config = JsonRootLoader.Load();
                root = version == GameVersion.Gothic1 ? config.Gothic1Path : config.Gothic2Path;
            }
            catch (Exception e)
            {
                Assert.Ignore($"No Gothic installation configured: {e.Message}");
                return null;
            }

            var dataFolder = Directory.Exists(root)
                ? Directory.GetDirectories(root).FirstOrDefault(i => Path.GetFileName(i).EqualsIgnoreCase("Data"))
                : null;
            if (dataFolder == null)
                Assert.Ignore($"No Gothic installation at >{root}<.");

            if (!_vfsCache.TryGetValue(version, out var vfs))
            {
                vfs = new Vfs();
                foreach (var vdf in Directory.GetFiles(dataFolder!).Where(i => i.EndsWithIgnoreCase(".vdf")))
                    vfs.MountDisk(vdf, VfsOverwriteBehavior.Older);
                _vfsCache[version] = vfs;
            }

            return new World(vfs, worldName, version);
        }

        private static IEnumerable<IVirtualObject> Walk(IEnumerable<IVirtualObject> vobs)
        {
            foreach (var vob in vobs)
            {
                yield return vob;
                foreach (var child in Walk(vob.Children))
                    yield return child;
            }
        }
    }
}

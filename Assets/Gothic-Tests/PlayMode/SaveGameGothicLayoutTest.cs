using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Gothic.Core.Domain.Config;
using Gothic.Core.Domain.SaveGames;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Vm;
using NUnit.Framework;
using ZenKit;
using ZenKit.Vobs;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// Checks every Gothic-Unity save of the local installations (Saves/ and the mods' saves_*/, slots whose
    /// UNITYSAVE.json belongs to them; not those Gothic.exe saved again)
    /// against Gothic's own save layout (Docs/save-game.md). Write a save in the game first (e.g. load an original
    /// slot and save it again). Without an installation or such a save the tests are ignored: test saves stay local.
    /// </summary>
    public class SaveGameGothicLayoutTest
    {
        // Gothic's spawn manager removes NPCs beyond 50 m (SaveGameWorldDomain), measured from the model centre.
        private const float NearDistance = 5000f;
        private const float DistanceTolerance = 100f;

        private const string UnitySaveFile = "UNITYSAVE.json";


        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // See SaveGameZenKitTest: the game's ZenKit log callback is dangling after a domain reload.
            ZenKit.Logger.SetDefault(LogLevel.Error);
        }

        [Test]
        public void G1SavesHaveGothicLayout() => CheckSaves(GameVersion.Gothic1);

        [Test]
        public void G2SavesHaveGothicLayout() => CheckSaves(GameVersion.Gothic2);

        private static void CheckSaves(GameVersion version)
        {
            var slots = FindUnitySaves(version);
            if (slots.Count == 0)
                Assert.Ignore($"No Gothic-Unity save of {version} found.");

            var reference = FindGothicSave(version);
            foreach (var slot in slots)
            {
                var save = new SaveGame(version);
                Assert.IsTrue(save.Load(slot), $"{slot}: can't be loaded.");

                CheckMetadata(version, slot, save);
                CheckLog(version, slot);
                if (reference != null)
                    Assert.AreEqual(reference.State.InfoStateCount, save.State.InfoStateCount,
                        $"{slot}: info list isn't complete like Gothic's.");

                foreach (var worldFile in Directory.GetFiles(slot, "*.SAV")
                             .Where(i => !IsMetaFile(Path.GetFileName(i))))
                {
                    var worldName = Path.GetFileNameWithoutExtension(worldFile);
                    var world = save.LoadWorld(worldName);
                    Assert.NotNull(world, $"{slot}/{worldName}: world can't be loaded.");
                    CheckWorld($"{Path.GetFileName(slot)}/{worldName}", world);
                }
            }
        }

        private static void CheckMetadata(GameVersion version, string slot, SaveGame save)
        {
            var isG1 = version == GameVersion.Gothic1;
            Assert.AreEqual(isG1 ? 1 : 2, save.Metadata.VersionMajor, $"{slot}: SAVEINFO VersionMajor");
            Assert.AreEqual(isG1 ? 87 : 6, save.Metadata.VersionMinor, $"{slot}: SAVEINFO VersionMinor");
            if (!isG1)
                StringAssert.StartsWith("Gothic-Unity", save.Metadata.VersionAppName, $"{slot}: SAVEINFO AppName");
        }

        /// <summary>
        /// G1 keeps its stats log (header, start line, one line per in-game hour), G2 writes none.
        /// </summary>
        private static void CheckLog(GameVersion version, string slot)
        {
            var logPath = Directory.GetFiles(slot).FirstOrDefault(i => Path.GetFileName(i).EqualsIgnoreCase("LOG.SAV"));
            if (version == GameVersion.Gothic2)
            {
                Assert.IsNull(logPath, $"{slot}: G2 writes no LOG.SAV.");
                return;
            }

            Assert.NotNull(logPath, $"{slot}: G1 writes LOG.SAV.");
            var lines = File.ReadAllLines(logPath).Where(i => i.Length > 0).ToList();
            StringAssert.StartsWith("minutes\tday\thour", lines[0], $"{slot}: LOG.SAV header");
            Assert.GreaterOrEqual(lines.Count, 2, $"{slot}: LOG.SAV has a start line.");
            StringAssert.StartsWith("0\t0\t8\t0\t", lines[1], $"{slot}: LOG.SAV start line");
        }

        private static void CheckWorld(string name, World world)
        {
            var vobs = Walk(world.RootObjects).ToList();
            var hero = vobs.OfType<INpc>().FirstOrDefault(i => i.Player);

            foreach (var vob in vobs.Concat(world.Npcs))
            {
                Assert.IsFalse(vob.NextOnTimer == 0f,
                    $"{name}: {vob.Type} >{vob.Name}< has timer 0 (Gothic: {ZenKitExtension.NoTimer} = no timer).");
            }

            foreach (var item in vobs.OfType<IItem>())
                Assert.GreaterOrEqual(item.Amount, 1, $"{name}: world item >{item.Instance}< amount");

            foreach (var container in vobs.OfType<IContainer>())
            {
                // Gothic keeps the .zen's `contains` next to the items (worlds we didn't visit are Gothic's own files).
                Assert.IsTrue(string.IsNullOrEmpty(container.Contents) || container.ItemCount > 0,
                    $"{name}: chest >{container.Name}< keeps its content in >contains< instead of item objects.");
                foreach (var item in container.Items)
                    Assert.GreaterOrEqual(item.Amount, 1, $"{name}: chest item >{item.Instance}< amount");
            }

            foreach (var npc in vobs.OfType<INpc>().Concat(world.Npcs))
            {
                CheckNpcInventory(name, npc);
                Assert.That(npc.Attitude, Is.InRange(0, 3), $"{name}: attitude of >{npc.Name}<");
                Assert.That(npc.AttitudeTemp, Is.InRange(0, 3), $"{name}: temporary attitude of >{npc.Name}<");
            }

            // Gothic.exe would show an NPC which was never placed at the world's origin.
            foreach (var npc in vobs.OfType<INpc>().Where(i => !i.Player))
                Assert.AreNotEqual(Vector3.Zero, npc.Position, $"{name}: near NPC >{npc.Name}< has no position.");

            if (hero == null)
                return;

            // Near (VOB tree) and far (NPC list) like Gothic's spawn manager.
            foreach (var npc in vobs.OfType<INpc>().Where(i => !i.Player))
            {
                var distance = Vector3.Distance(npc.Position, hero.Position);
                Assert.Less(distance, NearDistance + DistanceTolerance,
                    $"{name}: near NPC >{npc.Name}< is {distance / 100f:0.0} m away.");
            }

            foreach (var npc in world.Npcs)
            {
                if (npc.Position == Vector3.Zero)
                    continue;

                var distance = Vector3.Distance(npc.Position, hero.Position);
                Assert.Greater(distance, NearDistance - DistanceTolerance,
                    $"{name}: far NPC >{npc.Name}< is only {distance / 100f:0.0} m away.");
            }

            Assert.IsTrue(world.Npcs.Count == 0 || world.Npcs.Any(i => i.Position == Vector3.Zero),
                $"{name}: no far NPC is written at position 0 (never spawned NPCs like Gothic).");
        }

        /// <summary>
        /// Packed inventory with ',' like Gothic; equipped items are item objects (ITEM_ACTIVE) and not in packed.
        /// </summary>
        private static void CheckNpcInventory(string name, INpc npc)
        {
            var packedNames = new List<string>();
            for (var i = 0; i < Npc.PackedCount; i++)
            {
                var packed = npc.GetPacked(i);
                if (string.IsNullOrEmpty(packed))
                    continue;

                Assert.IsFalse(packed.Contains(';'), $"{name}: NPC >{npc.Name}< packed >{packed}< uses ';'.");
                packedNames.AddRange(packed.UnpackItems().Select(item => item.Name));
            }

            foreach (var item in npc.Items)
            {
                Assert.GreaterOrEqual(item.Amount, 1, $"{name}: NPC >{npc.Name}< item >{item.Instance}< amount");
                if ((item.Flags & (int)VmGothicEnums.ItemFlags.ItemActive) == 0)
                    continue;

                Assert.AreEqual(1, item.Amount, $"{name}: NPC >{npc.Name}< equipped >{item.Instance}< amount");

                // Gothic.exe dresses an NPC from its ZS_TORSO / ZS_HELMET slot, not from the item flags.
                if ((item.Flags & (int)VmGothicEnums.ItemFlags.ItemKatArmor) != 0)
                    Assert.IsTrue(IsInArmorSlot(npc, item.Instance),
                        $"{name}: NPC >{npc.Name}< equipped armor >{item.Instance}< isn't in ZS_TORSO/ZS_HELMET.");
            }

            // The hero in fight mode with the weapon at the belt stands there with empty hands in Gothic.exe.
            var handSlot = SaveGameInventoryDomain.GetHandSlotName((VmGothicEnums.WeaponState)npc.FightMode);
            if (npc.Player && handSlot != null)
                Assert.IsTrue(npc.FindSlot(handSlot) is { Used: true, Item: not null },
                    $"{name}: fight mode {npc.FightMode} of the hero, but no weapon in {handSlot}.");
        }

        private static bool IsInArmorSlot(INpc npc, string itemInstance)
        {
            // Not INpc.Slots: its getter loops to ItemCount (ZenKitCS, gap A9).
            for (var i = 0; i < npc.SlotCount; i++)
            {
                var slot = npc.GetSlot(i);
                var isArmorSlot = slot.Name.EqualsIgnoreCase("ZS_TORSO") || slot.Name.EqualsIgnoreCase("ZS_HELMET");
                if (isArmorSlot && slot.Used && slot.Item != null && slot.Item.Instance.EqualsIgnoreCase(itemInstance))
                    return true;
            }

            return false;
        }

        private static bool IsMetaFile(string fileName)
        {
            return new[] { "SAVEDAT.SAV", "SAVEHDR.SAV", "SAVEINFO.SAV", "THUMB.SAV", "LOG.SAV" }
                .Any(fileName.EqualsIgnoreCase);
        }

        private static List<string> FindUnitySaves(GameVersion version)
        {
            var root = GetRoot(version);
            if (root == null)
                return new List<string>();

            return Directory.GetDirectories(root)
                .Where(i => Path.GetFileName(i).EqualsIgnoreCase("Saves") ||
                            Path.GetFileName(i).StartsWith("saves_", StringComparison.OrdinalIgnoreCase))
                // Folders of earlier builds.
                .Where(i => !Path.GetFileName(i).StartsWith("Saves_GothicUnity", StringComparison.OrdinalIgnoreCase))
                .SelectMany(i => SaveSlotFolderDomain.GetExistingSlots(i).Select(j => Path.Combine(i, $"savegame{j}")))
                .Where(i => File.Exists(Path.Combine(i, UnitySaveFile)) && new UnitySaveDomain().Read(i) != null)
                .ToList();
        }

        /// <summary>
        /// Any original save of the installation (no UNITYSAVE.json): its info list is the complete one.
        /// </summary>
        private static SaveGame FindGothicSave(GameVersion version)
        {
            var root = GetRoot(version);
            var saves = root == null ? null : Path.Combine(root, "Saves");
            if (saves == null || !Directory.Exists(saves))
                return null;

            foreach (var slot in Directory.GetDirectories(saves, "savegame*"))
            {
                if (File.Exists(Path.Combine(slot, UnitySaveFile)))
                    continue;

                var save = new SaveGame(version);
                if (save.Load(slot))
                    return save;
            }

            return null;
        }

        private static string GetRoot(GameVersion version)
        {
            try
            {
                var config = JsonRootLoader.Load();
                var root = version == GameVersion.Gothic1 ? config.Gothic1Path : config.Gothic2Path;
                return Directory.Exists(root) ? root : null;
            }
            catch (Exception)
            {
                return null;
            }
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

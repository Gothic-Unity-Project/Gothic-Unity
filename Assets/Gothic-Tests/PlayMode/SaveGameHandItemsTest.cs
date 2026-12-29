using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Gothic.Core.Adapters.Properties;
using Gothic.Core.Domain.Config;
using Gothic.Core.Domain.SaveGames;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Proxy;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Context;
using NUnit.Framework;
using ZenKit;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// An item a model script added for the hand isn't saved: the animation adds it again after loading. The items'
    /// names come from the scripts of a Gothic installation, ignored without one.
    /// </summary>
    [TestFixture(GameVersion.Gothic1)]
    [TestFixture(GameVersion.Gothic2)]
    public class SaveGameHandItemsTest
    {
        private const string _hotBlade = "ITMISWORDRAWHOT";
        private const string _rawBlade = "ITMISWORDRAW";
        private const int _category = 8;

        private readonly GameVersion _version;
        private DaedalusVm _vm;
        private SaveGameInventoryDomain _domain;


        public SaveGameHandItemsTest(GameVersion version)
        {
            _version = version;
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // See SaveGameZenKitTest: the game's ZenKit log callback is dangling after a domain reload.
            ZenKit.Logger.SetDefault(LogLevel.Error);

            var scripts = FindScripts(_version);
            if (scripts == null)
                Assert.Ignore($"No scripts of {_version} found.");

            _vm = new DaedalusVm(scripts);
            var saveLayoutService = new ContextSaveLayoutService();
            saveLayoutService.SetImpl(new SaveLayoutStub(_version));

            // No game is running, so there is no DI container.
            _domain = new SaveGameInventoryDomain();
            SetField("_gameStateService", new GameStateService { GothicVm = _vm });
            SetField("_saveLayoutService", saveLayoutService);
        }

        [Test]
        public void AddedItemIsLeftOut()
        {
            var npc = CreateNpc($"{_hotBlade}:3,{_rawBlade}:2", (_hotBlade, false));
            AssertSavedAndRestored(npc, $"{_hotBlade}:2,{_rawBlade}:2");
        }

        [Test]
        public void LastAddedItemDisappears()
        {
            var npc = CreateNpc($"{_hotBlade}:1,{_rawBlade}:2", (_hotBlade, false));
            AssertSavedAndRestored(npc, $"{_rawBlade}:2");
        }

        [Test]
        public void TwoAddedItemsAreBothLeftOut()
        {
            var npc = CreateNpc($"{_hotBlade}:3", (_hotBlade, false), (_hotBlade, false));
            AssertSavedAndRestored(npc, $"{_hotBlade}:1");
        }

        [Test]
        public void OwnItemIsSaved()
        {
            var npc = CreateNpc($"{_hotBlade}:1", (_hotBlade, true));
            AssertSavedAndRestored(npc, $"{_hotBlade}:1");
        }

        [Test]
        public void SoldItemTakesNothingElse()
        {
            var npc = CreateNpc($"{_rawBlade}:2", (_hotBlade, false));
            AssertSavedAndRestored(npc, $"{_rawBlade}:2");
        }

        [Test]
        public void MeshWithoutInventoryItemChangesNothing()
        {
            var npc = CreateNpc($"{_hotBlade}:1", (null, false));
            AssertSavedAndRestored(npc, $"{_hotBlade}:1");
        }

        private void AssertSavedAndRestored(NpcContainer npc, string expectedSaved)
        {
            var packedBefore = npc.Vob.Packed.ToArray();
            var slotItemsBefore = npc.Props.SlotItems.ToArray();

            var undo = _domain.ToGothicLayout(npc);
            Assert.AreEqual(expectedSaved, npc.Vob.GetPacked(_category));

            undo();
            CollectionAssert.AreEqual(packedBefore, npc.Vob.Packed);
            CollectionAssert.AreEqual(slotItemsBefore, npc.Props.SlotItems);
        }

        private NpcContainer CreateNpc(string packed, params (string Name, bool IsOwn)[] handItems)
        {
            var npc = new NpcContainer
            {
                Vob = new NpcProxy(new ZenKit.Vobs.Npc()),
                Props = new NpcProperties()
            };
            npc.Vob.SetPacked(_category, packed);
            foreach (var (name, isOwn) in handItems)
                npc.Props.SlotItems.Add((null, name == null ? -1 : _vm.GetSymbolByName(name)!.Index, isOwn));

            return npc;
        }

        private void SetField(string name, object value)
        {
            typeof(SaveGameInventoryDomain).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_domain, value);
        }

        internal static string FindScripts(GameVersion version)
        {
            try
            {
                var config = JsonRootLoader.Load();
                var root = version == GameVersion.Gothic1 ? config.Gothic1Path : config.Gothic2Path;
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MatchCasing = MatchCasing.CaseInsensitive
                };
                return Directory.GetDirectories(root, "_work", new EnumerationOptions
                        { MatchCasing = MatchCasing.CaseInsensitive })
                    .SelectMany(i => Directory.GetFiles(i, "GOTHIC.DAT", options))
                    .FirstOrDefault();
            }
            catch (Exception)
            {
                return null;
            }
        }


        private class SaveLayoutStub : IContextSaveLayoutService
        {
            private readonly bool _isGothic2;

            public SaveLayoutStub(GameVersion version)
            {
                _isGothic2 = version == GameVersion.Gothic2;
            }

            public int SaveVersionMajor => 0;
            public int SaveVersionMinor => 0;
            public bool WritesSaveLog => false;
            public bool SavesWholeScriptArrays => _isGothic2;
            public int AiVarCount => 0;
            public bool SavesTalentOverlays => false;
            public bool PacksInventoryIntoOneString => _isGothic2;
            public bool SavesHeldWeaponAsItemObject => !_isGothic2;
            public VmGothicEnums.ItemFlags HeldWeaponFlag => 0;
            public float ItemFarClipScale => 1f;
        }
    }
}

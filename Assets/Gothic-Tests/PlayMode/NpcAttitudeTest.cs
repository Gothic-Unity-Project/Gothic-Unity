using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Adapters.Properties;
using Gothic.Core.Const;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Domain.SaveGames;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Proxy;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using NUnit.Framework;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Attitude = Gothic.Core.Models.Vm.VmGothicEnums.Attitude;
using Object = UnityEngine.Object;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// NPCs keep a number towards the hero, which follows the guild table only when Gothic refreshes it. Hero and NPCs
    /// come from the scripts of a Gothic installation, ignored without one.
    /// </summary>
    [TestFixture(GameVersion.Gothic1)]
    [TestFixture(GameVersion.Gothic2)]
    public class NpcAttitudeTest
    {
        // Human guilds which exist in both games. The table's values between them are set by the tests.
        private const int _oldGuild = 0;
        private const int _newGuild = 2;
        private const int _npcGuild = 1;
        private const int _otherNpcGuild = 3;

        private readonly GameVersion _version;
        private readonly List<string> _tempFolders = new();
        private DaedalusVm _vm;
        private GameStateService _gameState;
        private MultiTypeCacheService _cache;
        private NpcAttitudeDomain _domain;
        private GameObject _heroGo;
        private NpcContainer _hero;
        private NpcContainer _npc;
        private NpcContainer _otherNpc;


        public NpcAttitudeTest(GameVersion version)
        {
            _version = version;
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // See SaveGameZenKitTest: the game's ZenKit log callback is dangling after a domain reload.
            ZenKit.Logger.SetDefault(LogLevel.Error);

            var scripts = SaveGameHandItemsTest.FindScripts(_version);
            if (scripts == null)
                Assert.Ignore($"No scripts of {_version} found.");

            _vm = new DaedalusVm(scripts);
        }

        [SetUp]
        public void SetUp()
        {
            _gameState = new GameStateService { GothicVm = _vm };
            _gameState.InitGuildAttitudes(_vm.GetSymbolByName(DaedalusConst.GuildMaxValue)!.GetInt(0));
            _gameState.GuildHumanCount =
                (int)Math.Sqrt(_vm.GetSymbolByName(DaedalusConst.GuildHumanAttitudesSize)!.GetInt(0));
            SetTable(_npcGuild, _oldGuild, Attitude.Neutral);
            SetTable(_npcGuild, _newGuild, Attitude.Friendly);
            SetTable(_otherNpcGuild, _oldGuild, Attitude.Angry);
            SetTable(_otherNpcGuild, _newGuild, Attitude.Hostile);

            _cache = new MultiTypeCacheService();
            // No game is running, so there is no DI container.
            _domain = new NpcAttitudeDomain();
            SetField(_domain, "_gameStateService", _gameState);
            SetField(_domain, "_multiTypeCacheService", _cache);

            _vm.GlobalHero = null;
            _heroGo = new GameObject("Hero");
            // No Awake(): it needs _isHero, which the prefab sets.
            _heroGo.SetActive(false);
            _hero = CreateNpc("PC_HERO", _oldGuild);
            _hero.Vob.Player = true;
            _hero.PrefabProps = _heroGo.AddComponent<NpcPrefabProperties>();
            SetField(_hero.PrefabProps, "_isHero", true);
            _domain.InitAttitude(_hero);
            _vm.GlobalHero = _hero.Instance;

            var isG1 = _version == GameVersion.Gothic1;
            _npc = CreateNpc(isG1 ? "GRD_200_THORUS" : "PAL_200_HAGEN", _npcGuild);
            _otherNpc = CreateNpc(isG1 ? "SLD_700_LEE" : "SLD_800_LEE", _otherNpcGuild);
            _domain.InitAttitude(_npc);
            _domain.InitAttitude(_otherNpc);
        }

        [TearDown]
        public void TearDown()
        {
            if (_vm != null)
                _vm.GlobalHero = null;
            if (_heroGo != null)
                Object.DestroyImmediate(_heroGo);

            foreach (var folder in _tempFolders.Where(Directory.Exists))
                Directory.Delete(folder, true);
            _tempFolders.Clear();
        }

        [Test]
        public void NewNpcGetsNumberOfGuildTable()
        {
            AssertAttitude(_npc, Attitude.Neutral, Attitude.Neutral);
            AssertAttitude(_otherNpc, Attitude.Angry, Attitude.Angry);
            AssertAttitude(_hero, Attitude.Neutral, Attitude.Neutral);
        }

        [Test]
        public void AttitudeSetByConstructorStays()
        {
            var summon = CreateNpc("PC_HERO", _otherNpcGuild);
            summon.Vob.Attitude = (int)Attitude.Friendly;
            summon.Vob.AttitudeTemp = (int)Attitude.Friendly;

            _domain.InitAttitude(summon);

            AssertAttitude(summon, Attitude.Friendly, Attitude.Friendly);
        }

        [Test]
        public void NewNpcWithoutHeroIsNeutral()
        {
            _vm.GlobalHero = null;
            var npc = CreateNpc("PC_HERO", _otherNpcGuild);

            _domain.InitAttitude(npc);

            AssertAttitude(npc, Attitude.Neutral, Attitude.Neutral);
        }

        [Test]
        public void HeroJoiningGuildRefreshesAndClearsAnger()
        {
            MakeAngry(_npc);

            // Some scripts set hero.guild later: it must not matter.
            _domain.SetTrueGuild(_hero, _newGuild);

            Assert.AreEqual(_oldGuild, _hero.Instance.Guild);
            Assert.AreEqual(_newGuild, _hero.GetTrueGuild());
            AssertAttitude(_npc, Attitude.Friendly, Attitude.Friendly);
            AssertAttitude(_otherNpc, Attitude.Hostile, Attitude.Hostile);
            AssertAttitude(_hero, Attitude.Neutral, Attitude.Neutral);
            Assert.AreEqual(Attitude.Friendly, _domain.GetPersonAttitude(_npc, _hero));
            Assert.AreEqual(Attitude.Friendly, _domain.GetPersonAttitude(_hero, _npc));
        }

        [Test]
        public void ExchangedTableRefreshesAndClearsAnger()
        {
            MakeAngry(_npc);
            var table = _vm.GetSymbolByName(DaedalusConst.GuildHumanAttitudesArray)!;
            var expected = (Attitude)table.GetInt((ushort)(_npcGuild * _gameState.GuildHumanCount + _oldGuild));
            var expectedOther =
                (Attitude)table.GetInt((ushort)(_otherNpcGuild * _gameState.GuildHumanCount + _oldGuild));
            _npc.Vob.Attitude = ((int)expected + 1) % 4;
            _npc.Vob.AttitudeTemp = ((int)expected + 2) % 4;

            _domain.ExchangeGuildAttitudes(DaedalusConst.GuildHumanAttitudesArray);

            AssertAttitude(_npc, expected, expected);
            AssertAttitude(_otherNpc, expectedOther, expectedOther);
        }

        [Test]
        public void TableChangeAloneChangesNoNpc()
        {
            SetTable(_npcGuild, _oldGuild, Attitude.Hostile);

            AssertAttitude(_npc, Attitude.Neutral, Attitude.Neutral);
            Assert.AreEqual(Attitude.Neutral, _domain.GetPersonAttitude(_npc, _hero));
        }

        [Test]
        public void TrueGuildOfAnotherNpcChangesNoAttitude()
        {
            MakeAngry(_npc);

            _domain.SetTrueGuild(_otherNpc, _npcGuild);

            Assert.AreEqual(_npcGuild, _otherNpc.GetTrueGuild());
            AssertAttitude(_npc, Attitude.Angry, Attitude.Hostile);
            AssertAttitude(_otherNpc, Attitude.Angry, Attitude.Angry);
        }

        [Test]
        public void ExchangeWithoutHeroChangesNoNpc()
        {
            MakeAngry(_npc);
            _vm.GlobalHero = null;

            _domain.ExchangeGuildAttitudes(DaedalusConst.GuildHumanAttitudesArray);

            AssertAttitude(_npc, Attitude.Angry, Attitude.Hostile);
        }

        [Test]
        public void TrueGuildNoneIsTheCurrentGuild()
        {
            _domain.SetTrueGuild(_npc, 0);

            Assert.AreEqual(_npcGuild, _npc.GetTrueGuild());
        }

        [Test]
        public void TransformedHeroIsJudgedByGuildTable()
        {
            var transformDomain = new HeroTransformDomain();
            MakeAngry(_npc);
            var monster = CreateNpc("PC_HERO", _newGuild);

            transformDomain.Transform(_hero, monster);

            Assert.AreEqual(Attitude.Friendly, _domain.GetPersonAttitude(_npc, _hero));
            Assert.AreEqual(Attitude.Friendly, _domain.GetPermanentAttitude(_npc, _hero));
            Assert.AreEqual(Attitude.Hostile, _domain.GetPersonAttitude(_otherNpc, _hero));
            Assert.AreEqual(_oldGuild, _hero.Vob.GuildTrue, "The true guild stays the hero's own.");
            AssertAttitude(_npc, Attitude.Angry, Attitude.Hostile);

            transformDomain.TransformBack(_hero);

            Assert.AreEqual(Attitude.Hostile, _domain.GetPersonAttitude(_npc, _hero));
            Assert.AreEqual(Attitude.Angry, _domain.GetPermanentAttitude(_npc, _hero));
            Assert.AreEqual(Attitude.Angry, _domain.GetPersonAttitude(_otherNpc, _hero));
        }

        /// <summary>
        /// Written by our save layout, read by ZenKit: anger and true guild are kept without a refresh, no attitude is
        /// Null. After loading, the hero joins a guild and the NPCs follow.
        /// </summary>
        [Test]
        public void SaveKeepsAngerAndTrueGuildUntilRefresh()
        {
            _domain.SetTrueGuild(_hero, _newGuild);
            _domain.SetTrueGuild(_hero, _oldGuild);
            _domain.SetTrueGuild(_hero, _newGuild);
            MakeAngry(_npc);

            var world = SaveAndLoad();
            var savedNpcs = world.RootObjects.OfType<INpc>().Concat(world.Npcs).ToList();
            Assert.AreEqual(3, savedNpcs.Count);
            foreach (var npc in savedNpcs)
            {
                Assert.That(npc.Attitude, Is.InRange(0, 3), npc.Name);
                Assert.That(npc.AttitudeTemp, Is.InRange(0, 3), npc.Name);
            }

            _hero.Vob = new NpcProxy(savedNpcs.Single(i => i.Player));
            _npc.Vob = new NpcProxy(savedNpcs.Single(i => i.Name == "npc"));
            _otherNpc.Vob = new NpcProxy(savedNpcs.Single(i => i.Name == "other"));

            Assert.AreEqual(_newGuild, _hero.GetTrueGuild());
            AssertAttitude(_npc, Attitude.Angry, Attitude.Hostile);
            AssertAttitude(_otherNpc, Attitude.Hostile, Attitude.Hostile);

            _domain.SetTrueGuild(_hero, _oldGuild);

            AssertAttitude(_npc, Attitude.Neutral, Attitude.Neutral);
            AssertAttitude(_otherNpc, Attitude.Angry, Attitude.Angry);
        }

        private World SaveAndLoad()
        {
            var worldName = _version == GameVersion.Gothic1 ? "WORLD" : "NEWWORLD";
            var world = SaveGameZenKitTest.LoadWorld(_version, $"{worldName}.ZEN");
            _hero.Vob.Name = "hero";
            _npc.Vob.Name = "npc";
            _otherNpc.Vob.Name = "other";
            var near = new List<IVirtualObject> { _hero.Vob.GetVob(), _npc.Vob.GetVob() };
            var far = new List<ZenKit.Vobs.Npc> { (ZenKit.Vobs.Npc)_otherNpc.Vob.GetVob() };
            var npcDomain = new SaveGameNpcDomain();
            npcDomain.ClearPhysicsFlag(near);
            npcDomain.ClearPhysicsFlag(far);

            var layoutDomain = new SaveGameNpcLayoutDomain();
            foreach (var npc in near.OfType<INpc>())
                layoutDomain.ToGothicLayout(npc, true);
            foreach (var npc in far)
                layoutDomain.ToGothicLayout(npc, false);

            world.RootObjects = near;
            world.Npcs = far;

            var folder = Path.Combine(Path.GetTempPath(), $"GothicUnity-SaveGameTest-{Guid.NewGuid():N}");
            _tempFolders.Add(folder);
            var save = new SaveGame(_version);
            save.Metadata.Title = nameof(NpcAttitudeTest);
            save.Metadata.World = worldName;
            save.Thumbnail = SaveGameZenKitTest.CreateThumbnail();
            Assert.IsTrue(save.Save(folder, world, worldName));

            var loaded = new SaveGame(_version);
            Assert.IsTrue(loaded.Load(folder));
            return loaded.LoadWorld(worldName);
        }

        /// <summary>
        /// Like NpcProxy(index) and NpcInitializerDomain: attitudes aren't decided until InitAttitude().
        /// </summary>
        private NpcContainer CreateNpc(string instanceName, int guild)
        {
            var instance = _vm.AllocInstance<NpcInstance>(instanceName);
            instance.Guild = guild;
            var npc = new NpcContainer
            {
                Instance = instance,
                Vob = new NpcProxy(new ZenKit.Vobs.Npc())
                {
                    GuildTrue = guild,
                    Attitude = (int)Attitude.Null,
                    AttitudeTemp = (int)Attitude.Null
                },
                Props = new NpcProperties()
            };
            instance.UserData = npc;
            _cache.NpcCache.Add(npc);
            return npc;
        }

        private static void MakeAngry(NpcContainer npc)
        {
            npc.Vob.Attitude = (int)Attitude.Angry;
            npc.Vob.AttitudeTemp = (int)Attitude.Hostile;
        }

        private void SetTable(int self, int other, Attitude attitude)
        {
            _gameState.SetGuildAttitude(self, other, (int)attitude);
        }

        private static void AssertAttitude(NpcContainer npc, Attitude permanent, Attitude temporary)
        {
            Assert.AreEqual(permanent, (Attitude)npc.Vob.Attitude);
            Assert.AreEqual(temporary, (Attitude)npc.Vob.AttitudeTemp);
        }

        private static void SetField(object target, string name, object value)
        {
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
        }
    }
}

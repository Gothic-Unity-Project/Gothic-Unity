using System.Reflection;
using System.Runtime.Serialization;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Proxy;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Npc;
using NUnit.Framework;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using Attitude = Gothic.Core.Models.Vm.VmGothicEnums.Attitude;

namespace Gothic.Tests.PlayMode
{
    /// <summary>
    /// An angry NPC of a loaded save and the hero. Needs a Gothic installation's scripts, ignored without one.
    /// </summary>
    [TestFixture(GameVersion.Gothic1)]
    [TestFixture(GameVersion.Gothic2)]
    public class NpcAttitudeTest
    {
        private const int _heroGuild = 0;
        private const int _npcGuild = 1;
        private const int _newGuild = 2;

        private readonly GameVersion _version;
        private readonly GameStateService _gameState = new();
        private readonly MultiTypeCacheService _cache = new();
        // Without their constructors: no game is running, so there is no DI container.
        private readonly NpcHelperService _helper = Create<NpcHelperService>();
        private readonly NpcAiService _ai = Create<NpcAiService>();
        private readonly VmWorldExternalDomain _world = Create<VmWorldExternalDomain>();
        private NpcContainer _hero;
        private NpcContainer _npc;

        public NpcAttitudeTest(GameVersion version) => _version = version;

        [SetUp]
        public void SetUp()
        {
            // See SaveGameZenKitTest: the game's ZenKit log callback is dangling after a domain reload.
            ZenKit.Logger.SetDefault(LogLevel.Error);
            var scripts = SaveGameHandItemsTest.FindScripts(_version);
            if (scripts == null)
                Assert.Ignore($"No scripts of {_version} found.");

            _gameState.GothicVm = new DaedalusVm(scripts);
            _gameState.InitGuildAttitudes(16);
            _gameState.GuildHumanCount = 16;
            _gameState.SetGuildAttitude(_npcGuild, _newGuild, (int)Attitude.Friendly);
            foreach (var target in new object[] { _helper, _ai, _world })
                SetField(target, "_gameStateService", _gameState);
            SetField(_helper, "_multiTypeCacheService", _cache);
            SetField(_ai, "_npcHelperService", _helper);
            SetField(_world, "_npcHelperService", _helper);

            _cache.NpcCache.Clear();
            _hero = CreateNpc("PC_HERO", _heroGuild);
            var heroGo = new GameObject("Hero");
            heroGo.SetActive(false); // No Awake(): it needs _isHero, which the prefab sets.
            _hero.PrefabProps = heroGo.AddComponent<NpcPrefabProperties>();
            SetField(_hero.PrefabProps, "_isHero", true);
            _gameState.GothicVm.GlobalHero = _hero.Instance;
            _npc = CreateNpc(_version == GameVersion.Gothic1 ? "GRD_200_THORUS" : "PAL_200_HAGEN", _npcGuild);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_hero?.PrefabProps?.gameObject);

        [Test]
        public void HeroJoinsGuild()
        {
            _ai.ExtSetTrueGuild(_hero.Instance, _newGuild);
            Assert.AreEqual(_newGuild, _hero.Vob.GuildTrue, "Saved with the hero.");
            AssertAttitude(Attitude.Friendly, Attitude.Friendly);
        }

        [Test]
        public void AnotherNpcJoinsGuild()
        {
            _ai.ExtSetTrueGuild(_npc.Instance, _newGuild);
            AssertAttitude(Attitude.Angry, Attitude.Hostile);
        }

        [Test]
        public void TableIsExchanged()
        {
            _world.Wld_ExchangeGuildAttitudes("GIL_ATTITUDES");
            var expected = (Attitude)_gameState.GetGuildAttitude(_npcGuild, _heroGuild);
            AssertAttitude(expected, expected);
        }

        [Test]
        public void TransformedHeroIsJudgedByTable()
        {
            var transform = new HeroTransformDomain();
            transform.Transform(_hero, CreateNpc("PC_HERO", _newGuild));
            AssertAttitude(Attitude.Friendly, Attitude.Friendly);
            transform.TransformBack(_hero);
            AssertAttitude(Attitude.Angry, Attitude.Hostile);
        }

        private void AssertAttitude(Attitude permanent, Attitude temporary)
        {
            Assert.AreEqual(permanent, _helper.GetPermanentAttitude(_npc, _hero));
            Assert.AreEqual(temporary, _helper.GetPersonAttitude(_npc, _hero));
        }

        private NpcContainer CreateNpc(string name, int guild)
        {
            var npc = new NpcContainer
            {
                Instance = _gameState.GothicVm.AllocInstance<NpcInstance>(name),
                Vob = new NpcProxy(new ZenKit.Vobs.Npc())
                    { GuildTrue = guild, Attitude = (int)Attitude.Angry, AttitudeTemp = (int)Attitude.Hostile },
                Props = new()
            };
            npc.Instance.Guild = guild;
            npc.Instance.UserData = npc;
            _cache.NpcCache.Add(npc);
            return npc;
        }

        private static T Create<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        private static void SetField(object target, string name, object value) => target.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}

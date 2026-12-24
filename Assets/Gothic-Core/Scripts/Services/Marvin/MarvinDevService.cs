using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gothic.Core.Domain.Marvin;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;
using static Gothic.Core.Models.Vm.VmGothicEnums;

namespace Gothic.Core.Services.Marvin
{
    /// <summary>
    /// What the Marvin dev panel does, to test fights fast: spawn NPCs and clear them again, freeze them, list the
    /// game's weapons, the hero's and a chosen NPC's stats as Marvin properties, teleport to a quiet spot. The actions
    /// it shares with the console are MarvinCheatDomain's. Spawned NPCs are ordinary ones (saved with the game); the
    /// list of them and the freeze are runtime only and start empty in a new world.
    /// </summary>
    public class MarvinDevService
    {
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly FrameSkipperService _frameSkipperService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcAiService _npcAiService;
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly PlayerService _playerService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly VmCacheService _vmCacheService;

        private const int _maxAttribute = 1000;
        private const int _maxHitPoints = 5000;
        private const int _maxLevel = 100;
        private const int _maxTalentPercent = 100;
        // Weapon skill tiers: untrained, fighter, master.
        private const int _maxTalentSkill = 2;
        private const int _ammoForRangedWeapon = 50;

        private static readonly Talent[] _weaponTalents = { Talent._1H, Talent._2H, Talent.Bow, Talent.Crossbow };

        private readonly MarvinCheatDomain _cheatDomain = new MarvinCheatDomain().Inject();
        private readonly List<NpcContainer> _spawned = new();

        private List<string> _npcInstances;
        private Task<List<MarvinWeaponEntry>> _weaponCatalog;

        /// <summary>
        /// NPCs spawned by the panel in this world since it was loaded.
        /// </summary>
        public IReadOnlyList<NpcContainer> Spawned => _spawned;

        /// <summary>
        /// Spawned NPCs are frozen (NpcProperties.IsDevFrozen), also the ones spawned later.
        /// </summary>
        public bool IsFreezeOn { get; private set; }

        public MarvinDevService()
        {
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(() => _spawned.Clear());
            // New VM (load game): other symbols.
            GlobalEventDispatcher.LoadGameStart.AddListener(() =>
            {
                _npcInstances = null;
                _weaponCatalog = null;
            });
        }

        /// <summary>
        /// Every C_NPC instance of the scripts, like Gothic's insert - story characters too.
        /// </summary>
        public IReadOnlyList<string> GetNpcInstances()
        {
            return _npcInstances ??= _gameStateService.GothicVm.GetInstanceSymbols("C_NPC")
                .Select(symbol => symbol.Name)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Up to 10 NPCs in front of the hero. Returns how many were spawned.
        /// </summary>
        public int Spawn(string instanceName, int count)
        {
            var spawned = _cheatDomain.InsertNpcs(instanceName, count);
            _spawned.RemoveAll(npc => npc?.Instance == null);
            _spawned.AddRange(spawned);
            if (IsFreezeOn)
                spawned.ForEach(npc => SetFrozen(npc, true));
            return spawned.Count;
        }

        /// <summary>
        /// The NPCs spawned in this world leave it (not the ones of a loaded save game: they aren't known any more).
        /// </summary>
        public void ClearSpawned()
        {
            var count = _spawned.Count;
            foreach (var npc in _spawned)
                _npcService.DespawnRuntimeNpc(npc);
            _spawned.Clear();
            Logger.Log($"[MarvinDevService] Cleared {count} spawned NPC(s)", LogCat.Ui);
        }

        /// <summary>
        /// Freezes or wakes all spawned NPCs, and the ones spawned from now on.
        /// </summary>
        public void SetFreeze(bool isOn)
        {
            IsFreezeOn = isOn;
            foreach (var npc in _spawned)
                SetFrozen(npc, isOn);
        }

        /// <summary>
        /// A frozen NPC stops what it does and stands without thinking: no perceptions, no states, no reactions to
        /// hits (it still takes the damage). Unfrozen, it goes on from its current state.
        /// </summary>
        public void SetFrozen(NpcContainer npc, bool isFrozen)
        {
            if (npc?.Instance == null || npc.Props == null || npc.Props.IsDevFrozen == isFrozen)
                return;

            npc.Props.IsDevFrozen = isFrozen;
            // A downed NPC stays down - standing it up would wake it.
            if (isFrozen && !npc.IsDown())
            {
                _npcAiService.ExtNpcClearAiQueue(npc.Instance);
                _npcAiService.ExtAiStandUpQuick(npc.Instance);
            }
            Logger.Log($"[MarvinDevService] {npc.Instance.GetName(NpcNameSlot.Slot0)} " +
                       $"{(isFrozen ? "frozen" : "unfrozen")}", LogCat.Ui);
        }

        /// <summary>
        /// The game's melee and ranged weapons, sorted by name. Built once per VM, spread over frames (every item
        /// instance is initialized to read its flags).
        /// </summary>
        public Task<List<MarvinWeaponEntry>> GetWeapons()
        {
            // A failed build must not stay cached, so reopening the tab retries.
            if (_weaponCatalog is { IsFaulted: true })
                _weaponCatalog = null;
            return _weaponCatalog ??= BuildWeaponCatalog();
        }

        private async Task<List<MarvinWeaponEntry>> BuildWeaponCatalog()
        {
            try
            {
                var weapons = new List<MarvinWeaponEntry>();
                var symbols = _gameStateService.GothicVm.GetInstanceSymbols("C_Item").ToList();
                var skipped = 0;
                foreach (var symbol in symbols)
                {
                    await _frameSkipperService.TrySkipToNextFrame();
                    try
                    {
                        var item = _vmCacheService.TryGetItemData(symbol.Name);
                        if (item == null)
                        {
                            skipped++;
                            continue;
                        }

                        var group = item.GetWeaponState();
                        if (group == WeaponState.NoWeapon)
                            continue;
                        var name = string.IsNullOrWhiteSpace(item.Name) ? symbol.Name : item.Name;
                        weapons.Add(new MarvinWeaponEntry(symbol.Name, name, item.DamageTotal, group));
                    }
                    catch (Exception)
                    {
                        skipped++;
                    }
                }

                if (skipped > 0)
                    Logger.LogWarning($"[MarvinDevService] Weapon list: skipped {skipped} item instances that " +
                                      "couldn't be read.", LogCat.Ui);

                weapons.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                Logger.Log($"[MarvinDevService] Weapon list: {weapons.Count} of {symbols.Count} items", LogCat.Ui);
                return weapons;
            }
            catch (Exception e)
            {
                Logger.LogError($"[MarvinDevService] Weapon list couldn't be built: {e}", LogCat.Ui);
                throw;
            }
        }

        /// <summary>
        /// A bow or crossbow comes with ammunition (C_ITEM.munition) into the hero's inventory.
        /// </summary>
        public void AddAmmoFor(string weaponInstance)
        {
            var item = _vmCacheService.TryGetItemData(weaponInstance);
            if (item == null || !item.IsRangedWeapon() || item.Munition <= 0)
                return;

            var ammo = _gameStateService.GothicVm.GetSymbolByIndex(item.Munition);
            if (ammo == null)
                return;
            _playerService.AddItem(ammo.Name, _ammoForRangedWeapon);
            Logger.Log($"[MarvinDevService] {_ammoForRangedWeapon} x {ammo.Name} for {weaponInstance}", LogCat.Ui);
        }

        /// <summary>
        /// The NPC a hand pointed at last (PlayerService.FocusNpc), null without one.
        /// </summary>
        public NpcContainer GetFocusNpc()
        {
            var focus = _playerService.FocusNpc;
            return IsAlive(focus) && focus != _npcService.GetHeroContainer() ? focus : null;
        }

        /// <summary>
        /// The NPC spawned last that's still alive, null without one.
        /// </summary>
        public NpcContainer GetLastSpawned()
        {
            for (var i = _spawned.Count - 1; i >= 0; i--)
            {
                if (IsAlive(_spawned[i]))
                    return _spawned[i];
            }
            return null;
        }

        private static bool IsAlive(NpcContainer npc)
        {
            return npc?.Instance != null && npc.Go != null && npc.Props != null && !npc.Props.IsDead;
        }

        /// <summary>
        /// The hero's attributes, level and weapon skills as Marvin properties (sliders). Raising the level gives
        /// real level-ups (MarvinCheatDomain.AddLevels), lowering it only changes the number.
        /// </summary>
        public List<object> CollectHeroStats()
        {
            var hero = _npcService.GetHeroContainer();
            var properties = new List<object> { new MarvinPropertyHeader("Hero") };
            properties.AddRange(CollectAttributes(hero));
            properties.Add(new MarvinProperty<int>("Level", () => hero.Vob.Level, level =>
            {
                var levels = level - hero.Vob.Level;
                if (levels > 0)
                    _cheatDomain.AddLevels(levels);
                else if (levels < 0)
                    _npcService.SetLevel(hero, level);
            }, 0, _maxLevel));
            var hasFightSkillHelper = _npcHelperService.HasFightSkillHelper();
            foreach (var talent in _weaponTalents)
                properties.AddRange(CollectWeaponTalent(hero, talent, hasFightSkillHelper));
            return properties;
        }

        /// <summary>
        /// With a fight skill helper in the scripts (G2's B_AddFightSkill) one percent slider, the helper sets hit
        /// chance and skill tier. Without one (G1) the skill tier (0-2, it picks the fight animations) and the talent
        /// value apart, the two numbers G1's B_GiveSkill writes - without its learning point cost and one-step rule.
        /// </summary>
        private IEnumerable<object> CollectWeaponTalent(NpcContainer hero, Talent talent, bool hasFightSkillHelper)
        {
            var name = talent.ToString().TrimStart('_');
            if (hasFightSkillHelper)
            {
                yield return new MarvinProperty<int>($"{name} %",
                    () => _npcHelperService.GetTalentPercent(hero, (int)talent),
                    percent => _npcHelperService.SetTalentPercent(hero, talent, percent), 0, _maxTalentPercent);
                yield break;
            }

            yield return new MarvinProperty<int>($"{name} skill",
                () => _npcHelperService.ExtNpcGetTalentSkill(hero.Instance, (int)talent),
                skill => _npcHelperService.ExtNpcSetTalentSkill(hero.Instance, talent, skill), 0, _maxTalentSkill);
            yield return new MarvinProperty<int>($"{name} value",
                () => _npcHelperService.ExtNpcGetTalentValue(hero.Instance, (int)talent),
                value => _npcHelperService.ExtNpcSetTalentValue(hero.Instance, talent, value), 0, _maxTalentPercent);
        }

        /// <summary>
        /// A chosen NPC's hit points, strength and dexterity, and whether it's frozen.
        /// </summary>
        public List<object> CollectNpcStats(NpcContainer npc)
        {
            var properties = new List<object> { new MarvinPropertyHeader(npc.Instance.GetName(NpcNameSlot.Slot0)) };
            properties.AddRange(CollectAttributes(npc));
            properties.Add(new MarvinProperty<bool>("Frozen", () => npc.Props.IsDevFrozen,
                isFrozen => SetFrozen(npc, isFrozen)));
            return properties;
        }

        private IEnumerable<object> CollectAttributes(NpcContainer npc)
        {
            yield return Attribute(npc, "Hit points", NpcAttribute.HitPoints, _maxHitPoints);
            yield return Attribute(npc, "Max hit points", NpcAttribute.HitPointsMax, _maxHitPoints);
            yield return Attribute(npc, "Mana", NpcAttribute.Mana, _maxAttribute);
            yield return Attribute(npc, "Max mana", NpcAttribute.ManaMax, _maxAttribute);
            yield return Attribute(npc, "Strength", NpcAttribute.Strength, _maxAttribute);
            yield return Attribute(npc, "Dexterity", NpcAttribute.Dexterity, _maxAttribute);
        }

        /// <summary>
        /// Written through NpcService.SetAttribute (vob and instance stay equal, the health bar follows).
        /// </summary>
        private MarvinProperty<int> Attribute(NpcContainer npc, string name, NpcAttribute attribute, int max)
        {
            return new MarvinProperty<int>(name, () => npc.Vob.GetAttribute((int)attribute),
                value => _npcService.SetAttribute(npc, attribute, value), 0, max);
        }

        /// <summary>
        /// The current world's quiet spot (IContextGameVersionService.TryGetDevSpot), if it has one.
        /// </summary>
        public bool TryGetDevSpot(out string waypoint)
        {
            var world = _saveGameService.CurrentWorldName?.ToGothicWorldName();
            return _contextGameVersionService.TryGetDevSpot(world, out waypoint) &&
                   _gameStateService.WayPoints.ContainsKey(waypoint);
        }

        public bool TeleportToDevSpot()
        {
            return TryGetDevSpot(out var waypoint) && _cheatDomain.TeleportToWaypoint(waypoint);
        }

        public bool ToggleGodMode()
        {
            return _cheatDomain.ToggleGodMode();
        }

        public bool IsGodMode => _playerService.IsGodMode;
    }
}

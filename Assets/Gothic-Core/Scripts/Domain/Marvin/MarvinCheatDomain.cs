using System.Collections.Generic;
using Gothic.Core.Creator;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Models.UI;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Marvin
{
    /// <summary>
    /// The actions behind the Marvin commands. Every action returns whether it did something.
    /// </summary>
    public class MarvinCheatDomain
    {
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly ContextInteractionService _contextInteractionService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly GameTimeService _gameTimeService;
        [Inject] private readonly MarvinService _marvinService;
        [Inject] private readonly MultiTypeCacheService _multiTypeCacheService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly NpcAiService _npcAiService;
        [Inject] private readonly PlayerService _playerService;
        [Inject] private readonly WayNetService _wayNetService;

        private const int _levelsPerLevelCheat = 5;
        private const int _learnPointsPerLevel = 10;
        private const int _hitPointsMaxPerLevel = 12;
        private const int _manaMaxPerLevelCheat = 100;
        private const int _maxSpawnedNpcs = 10;
        private const float _spawnDistance = 2f;
        private const float _blinkDistance = 4f;
        private const float _blinkFloorSearchHeight = 3f;
        // Vanilla Marvin K lifts the hero a bit too: he lands instead of ending up in a slope or step.
        private const float _blinkUp = 1f;
        private const float _killMaxAngle = 15f;
        private const float _killMaxDistance = 30f;
        private const string _messageFont = "FONT_OLD_20_WHITE.TGA";
        private const int _messagePos = 2;
        private const float _messageSeconds = 2f;

        // New Balance's intro (Xardas' magic lifts him, he falls, lies and gets up), else Gothic's own fall.
        private static readonly string[] _wakeUpAnimations = { "T_STAND_2_HEROSUMMON", "T_HEROSUMMON_2_STAND" };
        private static readonly string[] _fallAnimations = { "T_STAND_2_WOUNDEDB", "T_WOUNDEDB_2_STAND" };

        /// <summary>
        /// Asks for the animations like a script's AI_PlayAni on the hero (to test EnableCutsceneCameras).
        /// </summary>
        public bool PlayHeroWakeUp()
        {
            var mds = _npcService.GetHeroContainer()?.Props?.MdsNameBase;
            var animations = mds != null && _animationService.GetTrack(_wakeUpAnimations[0], mds, null) != null
                ? _wakeUpAnimations
                : _fallAnimations;
            foreach (var animation in animations)
                GlobalEventDispatcher.HeroAnimationRequested.Invoke(animation);
            return true;
        }

        /// <summary>
        /// Hit points and mana to the maximum.
        /// </summary>
        public bool Full()
        {
            var hero = _npcService.GetHeroContainer();
            _npcService.SetAttribute(hero, NpcAttribute.HitPoints, GetHeroAttribute(hero, NpcAttribute.HitPointsMax));
            _npcService.SetAttribute(hero, NpcAttribute.Mana, GetHeroAttribute(hero, NpcAttribute.ManaMax));

            Logger.Log("[MarvinCheatDomain] Full: hero healed", LogCat.Ui);
            return true;
        }

        public bool AddLevels()
        {
            return AddLevels(_levelsPerLevelCheat, _manaMaxPerLevelCheat);
        }

        /// <summary>
        /// Level-ups as if earned: learning points and maximum hit points per level, hit points and mana full.
        /// manaMaxBonus: extra maximum mana (the level cheat gives some).
        /// </summary>
        public bool AddLevels(int levels, int manaMaxBonus = 0)
        {
            var hero = _npcService.GetHeroContainer();
            var oldLevel = hero.Vob.Level;

            _npcService.SetLevel(hero, oldLevel + levels);
            _npcService.SetLp(hero, hero.Vob.Lp + levels * _learnPointsPerLevel);

            var hpMax = GetHeroAttribute(hero, NpcAttribute.HitPointsMax) + levels * _hitPointsMaxPerLevel;
            var manaMax = GetHeroAttribute(hero, NpcAttribute.ManaMax) + manaMaxBonus;
            _npcService.SetAttribute(hero, NpcAttribute.HitPointsMax, hpMax);
            _npcService.SetAttribute(hero, NpcAttribute.HitPoints, hpMax);
            _npcService.SetAttribute(hero, NpcAttribute.ManaMax, manaMax);
            _npcService.SetAttribute(hero, NpcAttribute.Mana, manaMax);

            Logger.Log($"[MarvinCheatDomain] Level: {oldLevel}->{hero.Vob.Level} (LP {hero.Vob.Lp}, " +
                       $"HP {hpMax}/{hpMax}, mana {manaMax}/{manaMax})", LogCat.Ui);
            return true;
        }

        /// <summary>
        /// Guild ids differ between G1 and G2 (e.g. GIL_NOV), so the value is read from the scripts' constant.
        /// Sets guild and true guild like the scripts do when the hero joins (Npc_SetTrueGuild + hero.guild).
        /// </summary>
        public bool SetGuild(string guildSymbolName)
        {
            var guildSymbol = _gameStateService.GothicVm?.GetSymbolByName(guildSymbolName);
            if (guildSymbol == null)
            {
                Logger.LogWarning($"[MarvinCheatDomain] Guild: {guildSymbolName} isn't defined by the scripts.",
                    LogCat.Ui);
                return false;
            }

            var guild = guildSymbol.GetInt(0);
            var hero = _npcService.GetHeroContainer();
            hero.Instance.Guild = guild;
            hero.Vob.Guild = guild;
            hero.Vob.GuildTrue = guild;
            // Like the scripts' Npc_SetTrueGuild (also announces the guild change, e.g. for achievements).
            _npcAiService.ExtSetTrueGuild(hero.Instance, guild);

            Logger.Log($"[MarvinCheatDomain] Guild: hero guild set to {guildSymbolName} ({guild})", LogCat.Ui);
            return true;
        }

        public bool TeleportToWaypoint(string wpName)
        {
            var wp = _wayNetService.GetWayNetPoint(wpName);
            if (wp == null)
            {
                Logger.LogWarning($"[MarvinCheatDomain] Teleport: WP '{wpName}' not found", LogCat.Ui);
                return false;
            }

            _contextInteractionService.TeleportPlayerTo(wp.Position, wp.Rotation);
            Logger.Log($"[MarvinCheatDomain] Teleported to '{wpName}'", LogCat.Ui);
            return true;
        }

        /// <summary>
        /// Items go into the hero's inventory. NPCs are spawned in front of the hero.
        /// </summary>
        public bool Insert(string instanceName, int amount, bool isItem)
        {
            if (!isItem)
                return InsertNpcs(instanceName, amount).Count > 0;

            _playerService.AddItem(instanceName, amount);
            Logger.Log($"[MarvinCheatDomain] Inserted item {instanceName} x{amount}", LogCat.Ui);
            return true;
        }

        /// <summary>
        /// Spawns up to _maxSpawnedNpcs NPCs side by side in front of the hero, facing like him. Returns them.
        /// </summary>
        public List<NpcContainer> InsertNpcs(string instanceName, int amount)
        {
            var spawned = new List<NpcContainer>();
            var heroGo = _npcService.GetHeroContainer()?.Go;
            if (heroGo == null)
            {
                Logger.LogWarning("[MarvinCheatDomain] Insert: hero GameObject not found", LogCat.Ui);
                return spawned;
            }

            var count = Mathf.Clamp(amount, 1, _maxSpawnedNpcs);
            for (var i = 0; i < count; i++)
            {
                // Side by side, so they don't spawn into each other.
                var sideOffset = heroGo.transform.right * (i - (count - 1) / 2f);
                var position = heroGo.transform.position + heroGo.transform.forward * _spawnDistance + sideOffset;
                var npc = _npcService.SpawnNpcByName(instanceName, position, heroGo.transform.rotation);
                if (npc != null)
                    spawned.Add(npc);
            }

            Logger.Log($"[MarvinCheatDomain] Inserted NPC {instanceName} x{spawned.Count}", LogCat.Ui);
            return spawned;
        }

        /// <summary>
        /// NPCs start over at their routine for the new time (GameTimeSkipped, NpcService.ResetNpcsAfterTimeSkip).
        /// </summary>
        public bool SetTime(int hour, int minute)
        {
            _gameTimeService.SetTime(hour, minute);
            Logger.Log($"[MarvinCheatDomain] Time set to {hour:D2}:{minute:D2}", LogCat.Ui);
            return true;
        }

        /// <summary>
        /// Hits (melee, arrows, spells) and falls don't hurt the hero. Toggles; the state shows as a screen message.
        /// </summary>
        public bool ToggleGodMode()
        {
            _playerService.IsGodMode = !_playerService.IsGodMode;
            var state = _playerService.IsGodMode ? "ON" : "OFF";
            GlobalEventDispatcher.PrintScreen.Invoke(
                new PrintScreenMessage($"God mode {state}", _messagePos, _messagePos, _messageFont, _messageSeconds));
            Logger.Log($"[MarvinCheatDomain] God mode {state}", LogCat.Ui);
            return true;
        }

        /// <summary>
        /// Switches a debug view (e.g. the hitboxes) on or off; the state shows as a screen message.
        /// </summary>
        public bool ToggleView(MarvinView view)
        {
            var isOn = !_marvinService.IsViewOn(view);
            _marvinService.SetView(view, isOn);
            GlobalEventDispatcher.PrintScreen.Invoke(new PrintScreenMessage($"{view} {(isOn ? "ON" : "OFF")}",
                _messagePos, _messagePos, _messageFont, _messageSeconds));
            return true;
        }

        /// <summary>
        /// Like Gothic's Marvin key K: 4 m forward where the hero looks and a bit up, through doors and walls. The
        /// floor below the target is searched from a bit above, otherwise the height stays. Measured from the head,
        /// not the player's root: in VR the head is off the rig's origin (room scale, turning) and the rig is turned
        /// so the head - not the origin - faces the destination rotation (XRI TargetUpAndForward), so the view's own
        /// yaw is passed and the view doesn't turn.
        /// </summary>
        public bool BlinkForward()
        {
            var player = _contextInteractionService.GetCurrentPlayerController();
            var cam = Camera.main;
            if (player == null || cam == null)
            {
                Logger.LogWarning("[MarvinCheatDomain] Blink: no player or camera", LogCat.Ui);
                return false;
            }

            var forward = cam.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
                forward = player.transform.forward;
            forward.y = 0f;
            forward.Normalize();

            // The ground below the head (the spot a teleport puts there), at the feet's height.
            var start = cam.transform.position;
            start.y = player.transform.position.y;

            var target = start + forward * _blinkDistance;
            if (Physics.Raycast(target + Vector3.up * _blinkFloorSearchHeight, Vector3.down, out var hit,
                    _blinkFloorSearchHeight * 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                target.y = hit.point.y;
            target.y += _blinkUp;

            _contextInteractionService.TeleportPlayerTo(target, Quaternion.LookRotation(forward, Vector3.up));
            Logger.Log($"[MarvinCheatDomain] Blink {_blinkDistance:F0} m forward, {_blinkUp:F0} m up to {target}",
                LogCat.Ui);
            return true;
        }

        /// <summary>
        /// Like Gothic's Marvin "kill" (OpenGothic C_Kill): the focus NPC loses all
        /// its hit points and dies (never unconscious), unless it's immortal (NPC_FLAG_IMMORTAL, e.g. Diego). The focus
        /// is the NPC a hand pointed at last (PlayerService.FocusNpc), without one the NPC closest to the view's center
        /// within _killMaxAngle and _killMaxDistance.
        /// </summary>
        public bool KillFocusNpc()
        {
            var cam = Camera.main;
            var hero = _npcService.GetHeroContainer();
            if (cam == null)
                return false;

            // The focus first (the NPC a hand pointed at last - VRFocus), the view's center only without one: typing on
            // the Marvin panel, you look at the panel.
            var focus = _playerService.FocusNpc;
            var target = focus?.Go != null && focus != hero && focus.Instance != null && !focus.Props.IsDead
                ? focus
                : FindNpcInViewCenter(cam.transform, hero);

            if (target == null)
            {
                Logger.Log("[MarvinCheatDomain] Kill: no NPC in focus", LogCat.Ui);
                return false;
            }

            var name = target.Instance.GetName(NpcNameSlot.Slot0);
            // Like OpenGothic (Marvin C_Kill: changeAttribute(ATR_HITPOINTS, -max) on the focus NPC, which an immortal
            // one ignores) - nothing happens, no message.
            if (target.Instance.IsImmortal())
            {
                Logger.Log($"[MarvinCheatDomain] Kill: {name} is immortal", LogCat.Ui);
                return true;
            }

            GlobalEventDispatcher.CheatKill.Invoke(target);
            Logger.Log($"[MarvinCheatDomain] Kill: {name}", LogCat.Ui);
            return true;
        }

        /// <summary>
        /// The living NPC closest to the view's center, within _killMaxAngle and _killMaxDistance.
        /// </summary>
        private NpcContainer FindNpcInViewCenter(Transform cam, NpcContainer hero)
        {
            NpcContainer target = null;
            var bestAngle = _killMaxAngle;
            foreach (var npc in _multiTypeCacheService.NpcCache)
            {
                if (npc == hero || npc?.Go == null || !npc.Go.activeInHierarchy || npc.Instance == null ||
                    npc.Props.IsDead)
                    continue;
                var toNpc = npc.Go.transform.position + Vector3.up - cam.position;
                if (toNpc.magnitude > _killMaxDistance)
                    continue;
                var angle = Vector3.Angle(cam.forward, toNpc);
                if (angle >= bestAngle)
                    continue;
                bestAngle = angle;
                target = npc;
            }
            return target;
        }

        private static int GetHeroAttribute(NpcContainer hero, NpcAttribute attribute)
        {
            return hero.Vob.GetAttribute((int)attribute);
        }
    }
}

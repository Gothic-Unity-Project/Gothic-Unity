using System;
using System.Collections.Generic;
using System.Text;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Dialog;
using Gothic.Core.Models.Vob.WayNet;
using Gothic.Core.Models.WayNet;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;
using WayPoint = Gothic.Core.Models.Vob.WayNet.WayPoint;

namespace Gothic.Core.Services
{
    public class GameStateService
    {
        /// <summary>
        /// Represents the currently installed Gothic language (windows-1250,1251,1252)
        /// </summary>
        public Encoding Encoding;
        public string Language;
        public DaedalusVm GothicVm;
        public DaedalusVm FightVm;
        public DaedalusVm MenuVm;
        public DaedalusVm SfxVm; // Sound FX
        public DaedalusVm PfxVm; // Particle FX
        public DaedalusVm VfxVm; // Visual FX (spell effects)

        // Lookup optimized WayNet data
        public readonly Dictionary<string, WayPoint> WayPoints = new();
        public readonly Dictionary<string, FreePoint> FreePoints = new();

        // Reorganized waypoints from world data.
        public Dictionary<string, DijkstraWaypoint> DijkstraWaypoints = new();
        
        // [IInteractiveObject] => VisualScheme (aka vob.Visual.Name.SubString("_");
        public readonly Dictionary<string, List<VobContainer>> VobsInteractable = new();

        // [zCMover] keyed by VOB Name — multiple movers can share the same name (copy-pasted VOBs)
        public readonly Dictionary<string, List<VobContainer>> VobsMover = new();

        // [oCTriggerScript] keyed by VOB Name — for Wld_SendTrigger and mob-grab trigger chains
        public readonly Dictionary<string, VobContainer> VobsTriggerScript = new();

        // [zCTriggerList] keyed by VOB Name — fires multiple targets in sequence/all/random
        public readonly Dictionary<string, VobContainer> VobsTriggerList = new();

        // [zCCodeMaster] keyed by VOB Name — combination/sequence puzzle controller
        public readonly Dictionary<string, VobContainer> VobsCodeMaster = new();

        // [zCTrigger] keyed by VOB Name — proximity zone that can also receive programmatic OnTrigger
        public readonly Dictionary<string, VobContainer> VobsTrigger = new();

        // [zCMoverController] keyed by VOB Name — sends keyframe commands to a target mover
        public readonly Dictionary<string, VobContainer> VobsMoverController = new();

        // [zCMessageFilter] keyed by VOB Name — converts OnTrigger/OnUntrigger to another action on its Target
        public readonly Dictionary<string, VobContainer> VobsMessageFilter = new();

        // [oCMobContainer] keyed by VOB Name — chests asked by Mob_HasItems. Like the engine, the first one of a
        // name counts.
        public readonly Dictionary<string, VobContainer> VobsContainer = new();

        public int GuildHumanCount;
        public int GuildCount { get; private set; }

        /// <summary>
        /// The scripts' GIL_SEPERATOR_HUM / GIL_SEPERATOR_ORC (G1 and G2 number their guilds differently): humans are
        /// below the first, monsters between them, orcs above the second. Set in BootstrapDomain.LoadGuildData; until
        /// then (scripts not loaded) G1's values.
        /// </summary>
        public int GuildSeparatorHuman = (int)VmGothicEnums.Guild.GIL_SEPERATOR_HUM;
        public int GuildSeparatorOrc = (int)VmGothicEnums.Guild.GIL_SEPERATOR_ORC;

        public bool IsMonsterGuild(int guild) => guild > GuildSeparatorHuman && guild <= GuildSeparatorOrc;
        public bool IsOrcGuild(int guild) => guild > GuildSeparatorOrc;

        /// <summary>
        /// Gothic's layout, like in its saves: [other][self]. Its guildTable equals the scripts' GIL_ATTITUDES
        /// ([self][other]) transposed (G1 and G2, no difference). Only GetGuildAttitude() and SetGuildAttitude() know
        /// the order.
        /// </summary>
        private int[] _guildAttitudes = Array.Empty<int>();

        public readonly DialogModel Dialogs = new();

        public GuildValuesInstance GuildValues;

        // FIXME Find a better place for the NPC routines. E.g. on the NPCs itself? But we e.g. need to have a NPCObject List to do so.
        public Dictionary<int, List<RoutineData>> NpcRoutines = new();

        /// <summary>
        /// Single answer to "is the game still going": a game was started/loaded and the hero didn't die since.
        /// False in the main menu before any game. Written only by HeroEntersGame() and HeroDies().
        /// </summary>
        public bool IsHeroAlive { get; private set; }

        /// <summary>
        /// Creates an empty table (0 = hostile) for the scripts' guilds.
        /// </summary>
        public void InitGuildAttitudes(int guildCount)
        {
            GuildCount = guildCount;
            _guildAttitudes = new int[guildCount * guildCount];
        }

        public bool HasGuildAttitudes(int guild) => guild >= 0 && guild < GuildCount;

        /// <summary>
        /// Attitude of guild self towards guild other. 0 (hostile) for unknown guilds.
        /// </summary>
        public int GetGuildAttitude(int self, int other)
        {
            return HasGuildAttitudes(self) && HasGuildAttitudes(other)
                ? _guildAttitudes[other * GuildCount + self]
                : 0;
        }

        public void SetGuildAttitude(int self, int other, int attitude)
        {
            if (HasGuildAttitudes(self) && HasGuildAttitudes(other))
                _guildAttitudes[other * GuildCount + self] = attitude;
        }

        /// <summary>
        /// Copies into a save game's table, which has the same layout. Its cells outside our guilds stay as they are.
        /// </summary>
        public void CopyGuildAttitudesTo(byte[,] table)
        {
            var size = Math.Min(GuildCount, table.GetLength(0));
            for (var i = 0; i < size; i++)
            for (var j = 0; j < size; j++)
                table[i, j] = (byte)_guildAttitudes[i * GuildCount + j];
        }

        /// <summary>
        /// Counterpart of CopyGuildAttitudesTo(). Our guilds outside a smaller table keep their attitudes.
        /// </summary>
        public void CopyGuildAttitudesFrom(byte[,] table)
        {
            var size = Math.Min(GuildCount, table.GetLength(0));
            for (var i = 0; i < size; i++)
            for (var j = 0; j < size; j++)
                _guildAttitudes[i * GuildCount + j] = table[i, j];
        }

        /// <summary>
        /// New game or loaded game: the hero lives again.
        /// </summary>
        public void HeroEntersGame()
        {
            IsHeroAlive = true;
        }

        /// <summary>
        /// Called by FightService on the hero's death transition.
        /// </summary>
        public void HeroDies()
        {
            IsHeroAlive = false;
        }

        // FIXME - Need to be called when a new world is loaded!
        public void Reset()
        {
            WayPoints.Clear();
            FreePoints.Clear();
            VobsInteractable.Clear();
        }

        public void Dispose()
        {
            // Needs to be reset as Unity won't clear variables when closing game in EditorMode.
            GothicVm = null;
            SfxVm = null;
            WayPoints.Clear();
            FreePoints.Clear();
            VobsInteractable.Clear();
            ClearNamedVobs();

            Dialogs.Dispose();
        }

        /// <summary>
        /// Registers movers, trigger VOBs and chests (root and child VOBs alike) in their by-name lookups.
        /// Does nothing for other VOB types or empty names.
        /// </summary>
        public void RegisterNamedVob(VobContainer container)
        {
            var name = container.Vob.Name;
            if (string.IsNullOrEmpty(name) || !container.Vob.Type.IsLookedUpByName())
                return;

            switch (container.Vob.Type)
            {
                case VirtualObjectType.zCMover:
                    var moverKey = name.ToUpperInvariant();
                    if (!VobsMover.TryGetValue(moverKey, out var moverList))
                        VobsMover[moverKey] = moverList = new();
                    moverList.Add(container);
                    return;
                case VirtualObjectType.oCMobContainer:
                    // Hundreds per world - not logged.
                    VobsContainer.TryAdd(name.ToUpperInvariant(), container);
                    return;
                case VirtualObjectType.oCTriggerScript:
                    VobsTriggerScript[name.ToUpperInvariant()] = container;
                    break;
                case VirtualObjectType.zCTriggerList:
                    VobsTriggerList[name.ToUpperInvariant()] = container;
                    break;
                case VirtualObjectType.zCCodeMaster:
                    VobsCodeMaster[name.ToUpperInvariant()] = container;
                    break;
                case VirtualObjectType.zCTrigger:
                    VobsTrigger[name.ToUpperInvariant()] = container;
                    break;
                case VirtualObjectType.zCMoverController:
                    VobsMoverController[name.ToUpperInvariant()] = container;
                    break;
                case VirtualObjectType.zCMessageFilter:
                    VobsMessageFilter[name.ToUpperInvariant()] = container;
                    break;
                default:
                    return;
            }

            Logger.Log($"[GameStateService] Registered {container.Vob.Type}: '{name}'", LogCat.Vob);
        }

        /// <summary>
        /// Movers, trigger VOBs and chests are looked up by name - none of them may survive a world change.
        /// </summary>
        public void ClearNamedVobs()
        {
            VobsMover.Clear();
            VobsTriggerScript.Clear();
            VobsTriggerList.Clear();
            VobsCodeMaster.Clear();
            VobsTrigger.Clear();
            VobsMoverController.Clear();
            VobsMessageFilter.Clear();
            VobsContainer.Clear();
        }
    }
}

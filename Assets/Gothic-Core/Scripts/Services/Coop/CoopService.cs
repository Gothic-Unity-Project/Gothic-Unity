using System;
using System.Collections.Generic;
using Gothic.Core.Domain.Coop;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Config;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Coop
{
    /// <summary>
    /// The co-op session (Docs/coop.md): the role from GameSettings.json, the session's state and the domains doing
    /// the work. The host runs the story; a spectator runs no scripts and shows the host's world.
    /// </summary>
    public class CoopService
    {
        [Inject] private readonly ConfigService _configService;

        public CoopRole Role { get; private set; } = CoopRole.Off;
        public bool IsHost => Role == CoopRole.Host;
        public bool IsSpectator => Role == CoopRole.Spectator;

        /// <summary>
        /// False on a spectator: the story's entry points don't run there, the host runs them. The list of entry
        /// points is in Docs/coop.md > "IsScriptAuthority" - a new one goes there too.
        /// </summary>
        public bool IsScriptAuthority => Role != CoopRole.Spectator;

        // Session state. Read and changed by the domains below.
        public readonly CoopNetIds Ids = new();
        public readonly Dictionary<int, CoopPeer> Peers = new();
        public readonly Dictionary<int, CoopPuppetTarget> PuppetTargets = new();
        public readonly CoopLocalHands LocalHands = new();
        public CoopSaveReceive SaveReceive;
        public bool IsWorldRunning;
        // Spectator: the save is loading; Ready goes out once the world runs.
        public bool IsJoining;
        // Spectator: the host's table arrived, the world is the host's now.
        public bool IsLive;

        private CoopHostDomain _hostDomain;
        private CoopSpectatorDomain _spectatorDomain;

        /// <summary>
        /// First in BootstrapService.InitPhase1: decides the role, so the services initialised after it don't start
        /// what a spectator doesn't run (e.g. NpcRoutineService's minute tick).
        /// </summary>
        public void Init()
        {
            var config = _configService.Root?.Coop;
            if (config == null || !Enum.TryParse(config.Role, true, out CoopRole role) || role == CoopRole.Off)
                return;

            Role = role;
            Logger.Log($"[Coop] Role: {Role} (GameSettings.json Coop).", LogCat.Coop);
            if (!IsScriptAuthority)
                Logger.Log("[Coop] Spectator: AI, routines, perceptions, triggers, dialogs, hits, item use and " +
                           "saving are the host's - they don't run here (Docs/coop.md).", LogCat.Coop);

            GlobalEventDispatcher.WorldSceneLoaded.AddListener(() => IsWorldRunning = true);
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(() => IsWorldRunning = false);
            GlobalEventDispatcher.MainMenuSceneLoaded.AddListener(() => IsWorldRunning = false);
        }

        /// <summary>
        /// Last in BootstrapService.InitPhase1: the host listens, a spectator waits for the main menu to connect.
        /// </summary>
        public void StartSession()
        {
            if (Role == CoopRole.Off)
                return;

            var config = _configService.Root.Coop;
            if (IsHost)
            {
                _hostDomain = new CoopHostDomain().Inject();
                _hostDomain.Init(config.Port);
            }
            else
            {
                _spectatorDomain = new CoopSpectatorDomain().Inject();
                _spectatorDomain.Init(config.HostAddress, config.Port, config.Nickname);
            }
        }

        /// <summary>
        /// The live peers (host side).
        /// </summary>
        public bool HasLivePeers()
        {
            foreach (var peer in Peers.Values)
            {
                if (peer.IsLive)
                    return true;
            }
            return false;
        }
    }
}

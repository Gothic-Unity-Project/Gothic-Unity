using System;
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

        /// <summary>
        /// A world runs (no loading screen, no main menu). The rest of the session's state lives in the domain that
        /// changes it.
        /// </summary>
        public bool IsWorldRunning { get; private set; }

        private CoopHostJoinDomain _hostJoinDomain;
        private CoopHostBroadcastDomain _hostBroadcastDomain;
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
                _hostJoinDomain = new CoopHostJoinDomain().Inject();
                _hostBroadcastDomain = new CoopHostBroadcastDomain().Inject();
                _hostBroadcastDomain.Init(_hostJoinDomain);
                _hostJoinDomain.Init(config.Port, _hostBroadcastDomain.OnPeerLive);
            }
            else
            {
                _spectatorDomain = new CoopSpectatorDomain().Inject();
                _spectatorDomain.Init(config.HostAddress, config.Port, config.Nickname);
            }
        }

        /// <summary>
        /// Host: a spectator's world runs and gets what happens here.
        /// </summary>
        public bool HasLivePeers()
        {
            return _hostJoinDomain != null && _hostJoinDomain.HasLivePeers();
        }
    }
}

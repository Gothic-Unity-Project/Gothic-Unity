using System;
using Gothic.Core.Domain.Coop;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Config;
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
        /// At boot: co-op is off. The player picks the role in the game profile menu and confirms it there
        /// (ApplyRole) - GameSettings.json only holds the address, port and nickname, set once.
        /// </summary>
        public void Init()
        {
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(() => IsWorldRunning = true);
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(() => IsWorldRunning = false);
            GlobalEventDispatcher.MainMenuSceneLoaded.AddListener(() => IsWorldRunning = false);
        }

        /// <summary>
        /// The role confirmed in the game profile menu, before a game is chosen. Once a session runs, it stays (a
        /// restart of the game switches back to solo). Returns false if it can't start (full co-op isn't built yet).
        /// </summary>
        public bool ApplyRole(CoopRole role)
        {
            if (role == Role)
                return true;

            if (Role != CoopRole.Off)
            {
                Logger.LogWarning($"[Coop] The session runs as {Role} already - restart the game to change it.",
                    LogCat.Coop);
                return false;
            }

            if (role == CoopRole.Coop)
            {
                Logger.LogWarning("[Coop] Full co-op isn't built yet.", LogCat.Coop);
                return false;
            }

            Role = role;
            Logger.Log($"[Coop] Role: {Role} (game profile menu).", LogCat.Coop);
            if (!IsScriptAuthority)
                Logger.Log("[Coop] Spectator: AI, routines, perceptions, triggers, dialogs, hits, item use and " +
                           "saving are the host's - they don't run here (Docs/coop.md).", LogCat.Coop);
            StartSession();
            return true;
        }

        private void StartSession()
        {
            var config = _configService.Root.Coop ?? new JsonCoopConfig();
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

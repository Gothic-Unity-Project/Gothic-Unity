using System.Collections.Generic;
using System.Collections;
using System;
using Gothic.Core.Const;
using Gothic.Core.Domain.Dialog;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Coop;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Services.World;
using Gothic.Core.Services;
using LiteNetLib.Utils;
using LiteNetLib;
using Reflex.Attributes;
using UnityEngine.SceneManagement;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Coop
{
    /// <summary>
    /// Spectator side of co-op: connects from the main menu, loads the host's save and shows the host's world - NPC
    /// puppets, lines, the dialog box, time, the host's head and hands. Runs no scripts (CoopService.IsScriptAuthority).
    /// </summary>
    public class CoopSpectatorDomain
    {
        [Inject] private readonly CoopService _coopService;
        [Inject] private readonly CoopNetworkService _networkService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly ContextCoopService _contextCoopService;
        [Inject] private readonly GameTimeService _gameTimeService;
        [Inject] private readonly BootstrapService _bootstrapService;
        [Inject] private readonly ICoopNpcPresenter _npcPresenter;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        private readonly CoopNetIdDomain _netIdDomain = new CoopNetIdDomain().Inject();
        private readonly CoopSaveTransferDomain _transferDomain = new CoopSaveTransferDomain().Inject();
        private readonly CoopAvatarDomain _avatarDomain = new CoopAvatarDomain().Inject();
        private readonly CoopPuppetDomain _puppetDomain = new CoopPuppetDomain().Inject();
        private readonly DialogLineDomain _lineDomain = new DialogLineDomain().Inject();
        // Whose voice plays (a skip stops it).
        private NpcContainer _lastVoiceNpc;

        private readonly Action<NetDataWriter, bool> _sendToHost;
        private string _hostAddress;
        private int _port;
        private string _nickname;
        private NetPeer _host;
        private bool _isConnectStarted;
        // The save is loading; Ready goes out once the world runs.
        private bool _isJoining;
        // The host's table arrived, the world is the host's now.
        private bool _isLive;
        // An id the host sent that our id table doesn't know: logged once, not per frame.
        private bool _hasWarnedUnknownNpcId;

        public bool IsLive => _isLive;

        // Once every _statsInterval: what arrived, so a log shows whether the mirror works.
        private const float _statsInterval = 10f;
        private float _nextStatsTime;
        private int _posesReceived;
        private int _animationsReceived;
        private int _linesReceived;
        private int _puppetMoves;

        public CoopSpectatorDomain()
        {
            _sendToHost = SendToHost;
        }

        public void Init(string hostAddress, int port, string nickname)
        {
            _hostAddress = hostAddress;
            _port = port;
            _nickname = nickname;

            _networkService.Register(CoopMessageType.Welcome, OnWelcome);
            _networkService.Register(CoopMessageType.SaveBegin, (_, reader) => _transferDomain.OnSaveBegin(reader));
            _networkService.Register(CoopMessageType.SaveFile, (_, reader) => _transferDomain.OnSaveFile(reader));
            _networkService.Register(CoopMessageType.SaveChunk, (_, reader) => _transferDomain.OnSaveChunk(reader));
            _networkService.Register(CoopMessageType.SaveEnd, (_, _) => OnSaveEnd());
            _networkService.Register(CoopMessageType.IdTable, OnIdTable);
            _networkService.Register(CoopMessageType.NpcPoses, OnNpcPoses);
            _networkService.Register(CoopMessageType.NpcAnimationPlayed, OnNpcAnimationPlayed);
            _networkService.Register(CoopMessageType.NpcAnimationStopped, OnNpcAnimationStopped);
            _networkService.Register(CoopMessageType.Output, OnOutput);
            _networkService.Register(CoopMessageType.GameTime, OnGameTime);
            _networkService.Register(CoopMessageType.AvatarPose, _avatarDomain.OnAvatarPose);
            _networkService.Register(CoopMessageType.AvatarItems, _avatarDomain.OnAvatarItems);
            _networkService.Register(CoopMessageType.LineSkipped, OnLineSkipped);
            _networkService.Register(CoopMessageType.VobTrigger, OnVobTrigger);
            _networkService.Polled += Tick;

            GlobalEventDispatcher.CoopPeerConnected.AddListener(OnConnected);
            GlobalEventDispatcher.CoopPeerDisconnected.AddListener(OnDisconnected);
            // The game (and mod) is chosen once the main menu shows - the host checks it's the same.
            GlobalEventDispatcher.MainMenuSceneLoaded.AddListener(Connect);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(OnWorldLoaded);
        }

        private void Connect()
        {
            if (_isConnectStarted)
                return;

            _isConnectStarted = true;
            _networkService.Connect(_hostAddress, _port);
        }

        private void OnConnected(int peerId)
        {
            foreach (var peer in _networkService.Peers)
            {
                if (peer.Id == peerId)
                    _host = peer;
            }

            var writer = _networkService.Begin(CoopMessageType.Hello);
            writer.Put(CoopNetworkService.ProtocolVersion);
            writer.Put((int)_contextGameVersionService.Version);
            writer.Put(_configService.ModCacheSuffix ?? "");
            writer.Put(_nickname ?? "");
            SendToHost(writer, true);
        }

        private void OnDisconnected(int peerId)
        {
            _host = null;
            _isLive = false;
            _transferDomain.Abort();
            _avatarDomain.OnPeerLeft(peerId);
            var message = _networkService.LastDisconnectMessage;
            if (message.Length > 0)
                Logger.LogWarning($"[Coop] The host ended the connection: {message}. Restart the game to join " +
                                  "again.", LogCat.Coop);
            else
                Logger.LogWarning("[Coop] The host is gone. Restart the game to join again.", LogCat.Coop);
        }

        private void OnWelcome(NetPeer peer, NetDataReader reader)
        {
            var isAccepted = reader.GetBool();
            var reason = reader.GetString();
            if (isAccepted)
                Logger.Log("[Coop] The host let us in. Waiting for its save ...", LogCat.Coop);
            else
                Logger.LogError($"[Coop] The host refused us: {reason}.", LogCat.Coop);
        }

        private void OnSaveEnd()
        {
            var worldName = _transferDomain.OnSaveEnd();
            if (worldName == null)
            {
                // Without this the host's peer would stay "loading" for ever.
                if (_host != null)
                    _networkService.Disconnect(_host, "the save didn't arrive intact - rejoin");
                return;
            }

            _unityMonoService.StartCoroutine(LoadHostSaveWhenIdle(worldName));
        }

        /// <summary>
        /// A world loading here (the player clicked New game or Load) finishes first: a second load started while the
        /// first one still built its surroundings left the world without its mesh (the player fell into the void) or
        /// crashed. WorldScene unloads the loading scene as its very last step.
        /// </summary>
        private IEnumerator LoadHostSaveWhenIdle(string worldName)
        {
            if (IsLoadingScreenOn())
                Logger.Log("[Coop] A world is loading here - the host's save follows once it runs.", LogCat.Coop);

            while (IsLoadingScreenOn())
                yield return null;

            // The scene unload ends a frame later.
            yield return null;
            LoadHostSave(worldName);
        }

        private static bool IsLoadingScreenOn()
        {
            return SceneManager.GetSceneByName(Constants.SceneLoading).isLoaded;
        }

        private void LoadHostSave(string worldName)
        {
            _isJoining = true;
            _isLive = false;
            _puppetDomain.Clear();
            if (!_bootstrapService.LoadWorld(worldName, SaveGameService.SlotId.CoopSpectator,
                    SceneManager.GetActiveScene().name))
            {
                _isJoining = false;
                Logger.LogError("[Coop] The host's save doesn't load here.", LogCat.Coop);
            }
        }

        private void OnWorldLoaded()
        {
            if (!_isJoining)
                return;

            _isJoining = false;
            SendToHost(_networkService.Begin(CoopMessageType.Ready), true);
        }

        private void OnIdTable(NetPeer peer, NetDataReader reader)
        {
            _netIdDomain.ReadTable(reader);
            _isLive = true;
        }

        private void OnNpcPoses(NetPeer peer, NetDataReader reader)
        {
            if (!_isLive)
                return;

            var count = reader.GetUShort();
            for (var i = 0; i < count; i++)
            {
                var id = reader.GetInt();
                var position = CoopWire.GetPosition(reader);
                var yaw = reader.GetFloat();
                if (_netIdDomain.TryGetNpc(id, out var npc))
                    _puppetDomain.SetTarget(id, npc, position, yaw);
                else
                    WarnUnknownNpcIdOnce("pose", id);
                _posesReceived++;
            }
        }

        private void OnNpcAnimationPlayed(NetPeer peer, NetDataReader reader)
        {
            var id = reader.GetInt();
            var animationName = reader.GetString();
            _animationsReceived++;
            if (_netIdDomain.TryGetNpc(id, out var npc))
            {
                _puppetDomain.RememberPlayed(npc, animationName);
                // A body shown here for the first time gets all it missed, this animation included.
                if (_npcPresenter.MakePuppet(npc))
                    _puppetDomain.ReplayAnimations(npc);
                else
                    _npcPresenter.PlayAnimation(npc, animationName);
            }
            else
                WarnUnknownNpcIdOnce("animation played", id);
        }

        private void OnNpcAnimationStopped(NetPeer peer, NetDataReader reader)
        {
            var id = reader.GetInt();
            var animationName = reader.GetString();
            if (_netIdDomain.TryGetNpc(id, out var npc))
            {
                _puppetDomain.RememberStopped(npc, animationName);
                _npcPresenter.StopAnimation(npc, animationName);
            }
            else
                WarnUnknownNpcIdOnce("animation stopped", id);
        }

        private void WarnUnknownNpcIdOnce(string what, int id)
        {
            if (_hasWarnedUnknownNpcId)
                return;

            _hasWarnedUnknownNpcId = true;
            Logger.LogWarning($"[Coop] Unknown NPC id {id} in a {what} from the host - the id table doesn't have it. " +
                              "Shown once per session.", LogCat.Coop);
        }

        private void OnOutput(NetPeer peer, NetDataReader reader)
        {
            var id = reader.GetInt();
            var lineName = reader.GetString();
            _linesReceived++;
            _lineDomain.GetLine(lineName, out var clip, out var text, out var seconds);

            // The voice from the speaker, the subtitles only in the spectator's own view (like a cutscene): above the
            // NPCs they covered what the spectator wanted to watch.
            string speakerName;
            StopLastVoice();
            if (id < 0)
            {
                speakerName = _npcService.GetHeroContainer()?.Instance?.GetName(NpcNameSlot.Slot0);
                _contextCoopService.PlayRemoteVoice(peer.Id, clip);
            }
            else if (_netIdDomain.TryGetNpc(id, out var npc))
            {
                speakerName = npc.Instance.GetName(NpcNameSlot.Slot0);
                _npcPresenter.PlayVoice(npc, clip);
                _lastVoiceNpc = npc;
            }
            else
            {
                WarnUnknownNpcIdOnce("line", id);
                return;
            }

            if (!string.IsNullOrEmpty(text))
                _contextCoopService.ShowLine(speakerName, text, seconds);
        }

        /// <summary>
        /// The host skipped the line: it ends here too.
        /// </summary>
        private void OnLineSkipped(NetPeer peer, NetDataReader reader)
        {
            StopLastVoice();
            _contextCoopService.StopLines();
        }

        private void StopLastVoice()
        {
            if (_lastVoiceNpc != null)
                _npcPresenter.StopVoice(_lastVoiceNpc);
            _lastVoiceNpc = null;
        }

        /// <summary>
        /// A lever or trigger of the host: the same trigger here moves the same movers (gates, bars). Scripts it would
        /// reach stay closed here (IsScriptAuthority).
        /// </summary>
        private void OnVobTrigger(NetPeer peer, NetDataReader reader)
        {
            var target = reader.GetString();
            var sender = reader.GetString();
            var isUntrigger = reader.GetBool();
            if (isUntrigger)
                _vobService.DispatchUntrigger(target, sender);
            else
                _vobService.DispatchTrigger(target, sender);
        }

        private void OnGameTime(NetPeer peer, NetDataReader reader)
        {
            var day = reader.GetInt();
            var hour = reader.GetInt();
            var minute = reader.GetInt();
            _gameTimeService.SetDayAndTime(day, hour, minute);
        }

        private void Tick()
        {
            if (!_isLive || !_coopService.IsWorldRunning || _host == null)
                return;

            _puppetMoves += _puppetDomain.Tick(Time.deltaTime);
            _avatarDomain.Tick(_sendToHost);
            LogStats();
        }

        private void LogStats()
        {
            var now = Time.unscaledTime;
            if (now < _nextStatsTime)
                return;

            _nextStatsTime = now + _statsInterval;
            Logger.Log($"[Coop] Last {_statsInterval:F0} s from the host: {_posesReceived} NPC positions, " +
                       $"{_animationsReceived} animations, {_linesReceived} lines; {_puppetMoves} puppet moves.",
                LogCat.Coop);
            _posesReceived = 0;
            _animationsReceived = 0;
            _linesReceived = 0;
            _puppetMoves = 0;
        }

        private void SendToHost(NetDataWriter writer, bool isReliable)
        {
            if (_host != null)
                _networkService.Send(_host, writer, isReliable);
        }
    }
}

using System;
using System.Collections;
using System.IO;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Coop;
using Gothic.Core.Services.World;
using LiteNetLib;
using LiteNetLib.Utils;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Coop
{
    /// <summary>
    /// The host's co-op save slot goes to a joining spectator file by file in chunks (reliable, ordered). The spectator
    /// writes it into a folder of its own and swaps it into its co-op slot when the last chunk arrived.
    /// </summary>
    public class CoopSaveTransferDomain
    {
        private const int _chunkSize = 16 * 1024;
        // 4 x 16 KB per frame: a 50 MB save takes about 15 s at 60 fps without a frame hitch.
        private const int _chunksPerFrame = 4;
        private const int _maxQueuedPackets = 256;

        [Inject] private readonly CoopNetworkService _networkService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        // Spectator: the save arriving, null between transfers.
        private CoopSaveReceive _receive;

        /// <summary>
        /// Host: all files of the slot folder, a few chunks per frame so the game doesn't hitch. False if there is
        /// nothing to send. A peer that disconnects stops the transfer.
        /// </summary>
        public bool SendSlot(NetPeer peer, SaveGameService.SlotId slot, string worldName)
        {
            var folder = _saveGameService.GetSlotFolder(slot);
            if (!Directory.Exists(folder))
            {
                Logger.LogError($"[Coop] Save folder {folder} is missing - can't send it.", LogCat.Coop);
                return false;
            }

            _unityMonoService.StartCoroutine(SendSlotOverFrames(peer, folder, worldName));
            return true;
        }

        private IEnumerator SendSlotOverFrames(NetPeer peer, string folder, string worldName)
        {
            var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
            long totalBytes = 0;
            foreach (var file in files)
                totalBytes += new FileInfo(file).Length;

            var writer = _networkService.Begin(CoopMessageType.SaveBegin);
            writer.Put(worldName);
            writer.Put(files.Length);
            writer.Put(totalBytes);
            _networkService.Send(peer, writer);

            var buffer = new byte[_chunkSize];
            var chunksThisFrame = 0;
            foreach (var file in files)
            {
                var relativePath = Path.GetRelativePath(folder, file).Replace('\\', '/');
                writer = _networkService.Begin(CoopMessageType.SaveFile);
                writer.Put(relativePath);
                _networkService.Send(peer, writer);

                using var stream = File.OpenRead(file);
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    writer = _networkService.Begin(CoopMessageType.SaveChunk);
                    writer.PutBytesWithLength(buffer, 0, (ushort)read);
                    _networkService.Send(peer, writer);

                    if (++chunksThisFrame < _chunksPerFrame)
                        continue;

                    chunksThisFrame = 0;
                    yield return null;
                    // The peer's queue is full (slow link): wait, don't pile up more.
                    while (peer.ConnectionState == ConnectionState.Connected &&
                           peer.GetPacketsCountInReliableQueue(true) > _maxQueuedPackets)
                        yield return null;

                    if (peer.ConnectionState != ConnectionState.Connected)
                    {
                        Logger.LogWarning($"[Coop] Peer {peer.Id} left during the save transfer.", LogCat.Coop);
                        yield break;
                    }
                }
            }

            _networkService.Send(peer, _networkService.Begin(CoopMessageType.SaveEnd));
            Logger.Log($"[Coop] Sent the save ({files.Length} files, {totalBytes / 1024} KB) to peer {peer.Id}.",
                LogCat.Coop);
        }

        public void OnSaveBegin(NetDataReader reader)
        {
            CloseCurrentFile();
            var tempFolder = _saveGameService.GetSlotFolder(SaveGameService.SlotId.CoopSpectator) + ".coop";
            if (Directory.Exists(tempFolder))
                Directory.Delete(tempFolder, true);
            Directory.CreateDirectory(tempFolder);

            _receive = new CoopSaveReceive
            {
                WorldName = reader.GetString(),
                TempFolder = tempFolder
            };
            var fileCount = reader.GetInt();
            _receive.TotalBytes = reader.GetLong();
            Logger.Log($"[Coop] Receiving the host's save: {fileCount} files, " +
                       $"{_receive.TotalBytes / 1024} KB, world {_receive.WorldName}.",
                LogCat.Coop);
        }

        public void OnSaveFile(NetDataReader reader)
        {
            var receive = _receive;
            if (receive == null)
            {
                Logger.LogWarning("[Coop] A save file arrived without a SaveBegin - dropped.", LogCat.Coop);
                return;
            }

            CloseCurrentFile();
            var relativePath = reader.GetString();
            var tempFolder = Path.GetFullPath(receive.TempFolder);
            var path = Path.GetFullPath(Path.Combine(tempFolder, relativePath));

            // Never outside the temp folder (a path with ".."); the separator keeps "x.coop2" out of "x.coop".
            if (!path.StartsWith(tempFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                Logger.LogError($"[Coop] Refused save file path {relativePath} - the save is incomplete.",
                    LogCat.Coop);
                receive.IsFailed = true;
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            receive.CurrentFile = File.Create(path);
        }

        public void OnSaveChunk(NetDataReader reader)
        {
            var receive = _receive;
            if (receive?.CurrentFile == null)
            {
                if (receive is { IsFailed: false })
                {
                    Logger.LogError("[Coop] A save chunk arrived without an open file - the save is incomplete.",
                        LogCat.Coop);
                    receive.IsFailed = true;
                }
                return;
            }

            var bytes = reader.GetBytesWithLength();
            receive.CurrentFile.Write(bytes, 0, bytes.Length);
            receive.ReceivedBytes += bytes.Length;

            var percent = receive.TotalBytes > 0 ? 100f * receive.ReceivedBytes / receive.TotalBytes : 100f;
            if (percent - receive.LastLoggedPercent >= 25f)
            {
                receive.LastLoggedPercent = percent;
                Logger.Log($"[Coop] Save {percent:F0}%", LogCat.Coop);
            }
        }

        /// <summary>
        /// The world name of the received save, null if it went wrong.
        /// </summary>
        public string OnSaveEnd()
        {
            var receive = _receive;
            if (receive == null)
                return null;

            CloseCurrentFile();
            if (receive.IsFailed)
            {
                Logger.LogError("[Coop] The host's save is incomplete - not loading it.", LogCat.Coop);
                _receive = null;
                return null;
            }

            var slotFolder = _saveGameService.GetSlotFolder(SaveGameService.SlotId.CoopSpectator);
            try
            {
                if (Directory.Exists(slotFolder))
                    Directory.Delete(slotFolder, true);
                Directory.Move(receive.TempFolder, slotFolder);
            }
            catch (Exception e)
            {
                Logger.LogError($"[Coop] Can't put the host's save into {slotFolder}: {e.Message}", LogCat.Coop);
                _receive = null;
                return null;
            }

            Logger.Log($"[Coop] The host's save is in {slotFolder}.", LogCat.Coop);
            _receive = null;
            return receive.WorldName;
        }

        /// <summary>
        /// Spectator: the connection ended while a save arrived - the half file is closed, the rest dropped.
        /// </summary>
        public void Abort()
        {
            CloseCurrentFile();
            _receive = null;
        }

        private void CloseCurrentFile()
        {
            var receive = _receive;
            if (receive?.CurrentFile == null)
                return;

            receive.CurrentFile.Dispose();
            receive.CurrentFile = null;
        }
    }
}

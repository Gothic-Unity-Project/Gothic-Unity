using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Gothic.Core.Domain.Video;
using Gothic.Core.Logging;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Extensions;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Player
{
    public class VideoService
    {
        private const string VideoFolder = "_work/DATA/video";
        private const string VfsVideoFolder = "/_WORK/DATA/VIDEO";
        private const string CacheFolderName = "VideoCache";

        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        // Original Bink videos on disk - played directly by BinkPlayer (no conversion needed).
        private List<string> _diskVideoPaths = new();

        // Bink videos only inside the mounted archives (e.g. The Chronicles of Myrtana 2.0, a Gothic 2 mod) - played
        // from a copy extracted once to the cache folder.
        private List<string> _archiveVideoNames = new();

        /// <summary>
        /// File names (with extension) of all known videos, on disk and in the archives.
        /// </summary>
        public IReadOnlyList<string> VideoFileNames => _diskVideoPaths.Select(Path.GetFileName)
            .Concat(_archiveVideoNames).ToList();

        /// <summary>
        /// True while the platform's cinema shows videos. The world waits meanwhile, like in the engine, where the
        /// video blocks the game (e.g. the NPC AI: AiHandler).
        /// </summary>
        public bool IsPlaying { get; private set; }


        public VideoService()
        {
            GlobalEventDispatcher.VideoPlaybackStarted.AddListener(() => IsPlaying = true);
            GlobalEventDispatcher.VideoPlaybackFinished.AddListener(() => IsPlaying = false);
            // The cinema is destroyed with the player while a video runs (quit, load) without reporting the end.
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(() => IsPlaying = false);
            GlobalEventDispatcher.MainMenuSceneLoaded.AddListener(() => IsPlaying = false);
        }

        public void InitVideos()
        {
            // Any case: G2's folder is _work/Data/Video (Linux didn't find it).
            var videoFileFolder = PathExtension.FindIgnoringCase(_contextGameVersionService.RootPath, VideoFolder);
            var hasDiskFolder = videoFileFolder != null && Directory.Exists(videoFileFolder);

            _diskVideoPaths = hasDiskFolder
                ? Directory.EnumerateFiles(videoFileFolder)
                    .Where(i => Path.GetExtension(i).EqualsIgnoreCase(VideoSourceRule.BinkExtension)).ToList()
                : new List<string>();
            _archiveVideoNames = VideoSourceRule.ArchiveOnlyVideos(GetArchiveVideoFolderEntries(), _diskVideoPaths);

            if (_archiveVideoNames.Any())
            {
                Logger.Log($"{_archiveVideoNames.Count} Bink video(s) come from the mounted archives " +
                           $"({string.Join(", ", _archiveVideoNames)}), extracted to >{GetCacheFolder()}< when " +
                           "played.", LogCat.Loading);
            }

            if (!hasDiskFolder && _archiveVideoNames.IsEmpty())
            {
                Logger.LogError($"Video folder >{_contextGameVersionService.RootPath}/{VideoFolder}/< not found " +
                                "and no videos in the mounted archives!", LogCat.Loading);
            }
            else if (_diskVideoPaths.IsEmpty() && _archiveVideoNames.IsEmpty())
            {
                Logger.LogWarning($"No Bink videos found in the video folder at >{videoFileFolder}<.", LogCat.Loading);
            }
        }

        /// <summary>
        /// Path of the video a script asks for (name with or without extension), null if missing. Disk first, then the
        /// mounted archives (extracted to the cache folder on the first call, synchronously).
        /// </summary>
        public string FindVideo(string fileName)
        {
            var diskPath = VideoSourceRule.FindDiskPath(fileName, _diskVideoPaths);
            if (diskPath != null)
                return diskPath;

            var archiveEntry = VideoSourceRule.FindArchiveEntry(fileName, _archiveVideoNames);
            return archiveEntry == null ? null : ExtractFromArchive(archiveEntry);
        }

        private IEnumerable<string> GetArchiveVideoFolderEntries()
        {
            var folder = _resourceCacheService.Vfs.Resolve(VfsVideoFolder);
            if (folder == null || !folder.IsDir())
                return Enumerable.Empty<string>();

            return folder.Children.Where(i => i.IsFile()).Select(i => i.Name).ToList();
        }

        private string GetCacheFolder()
        {
            return Path.Combine(Application.persistentDataPath, CacheFolderName,
                $"{_contextGameVersionService.Version}{_configService.ModCacheSuffix}");
        }

        /// <summary>
        /// The archive video copied to the cache folder once; later calls (and later sessions) reuse the copy while
        /// its marker matches. ZenKit only hands out a file's bytes as a whole: read once, write, free.
        /// </summary>
        private string ExtractFromArchive(string entryName)
        {
            var node = _resourceCacheService.Vfs.Resolve($"{VfsVideoFolder}/{entryName}");
            if (node == null || !node.IsFile())
            {
                Logger.LogError($"[Video] '{entryName}' was listed in the archives but can't be resolved anymore.",
                    LogCat.Loading);
                return null;
            }

            var cacheFolder = GetCacheFolder();
            var cachedPath = Path.Combine(cacheFolder, entryName);
            var markerPath = cachedPath + VideoSourceRule.MarkerExtension;
            var sourceTimestamp = (long)(node.Timestamp - DateTime.UnixEpoch).TotalSeconds;

            try
            {
                long? cachedLength = File.Exists(cachedPath) ? new FileInfo(cachedPath).Length : null;
                var marker = File.Exists(markerPath) ? File.ReadAllText(markerPath) : null;
                if (VideoSourceRule.IsCachedCopyCurrent(cachedLength, marker, sourceTimestamp))
                {
                    Logger.Log($"[Video] '{entryName}' played from the cached copy >{cachedPath}< " +
                               $"({cachedLength / (1024 * 1024)} MB).", LogCat.Loading);
                    return cachedPath;
                }

                Directory.CreateDirectory(cacheFolder);
                var stopwatch = Stopwatch.StartNew();
                var tempPath = cachedPath + ".tmp";
                long length;

                // Own scope: the (up to 200 MB) array is garbage right after writing.
                {
                    var bytes = node.Buffer.Bytes;
                    length = bytes.Length;
                    File.WriteAllBytes(tempPath, bytes);
                }

                if (File.Exists(cachedPath))
                    File.Delete(cachedPath);
                File.Move(tempPath, cachedPath);
                File.WriteAllText(markerPath, VideoSourceRule.CreateMarker(length, sourceTimestamp));

                // A one-off moment (the video starts): give the large array back now, not at the next GC (Quest).
                GC.Collect();

                Logger.Log($"[Video] '{entryName}' extracted from the archives to >{cachedPath}< " +
                           $"({length / (1024 * 1024)} MB in {stopwatch.ElapsedMilliseconds} ms).", LogCat.Loading);
                return cachedPath;
            }
            catch (Exception e)
            {
                Logger.LogError($"[Video] Extracting '{entryName}' to >{cachedPath}< failed: {e.Message}",
                    LogCat.Loading);
                return null;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DirectMusic;
using Gothic.Core.Domain.Meshes;
using Gothic.Core.Domain.World;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Caches;
using Gothic.Core.Services.Context;
using JetBrains.Annotations;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using ZenKit;
using ZenKit.Vobs;
using Font = ZenKit.Font;
using Logger = Gothic.Core.Logging.Logger;
using Mesh = ZenKit.Mesh;
using Object = UnityEngine.Object;
using Texture = ZenKit.Texture;

namespace Gothic.Core.Services.Caches
{
    public class ResourceCacheService
    {
        [Inject] private readonly ContextInteractionService _contextInteractionService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        
        public readonly Vfs Vfs = new();

        // No LoaderOptions.Download! dmusic's internal auto-download error path double-frees the segment
        // (native heap corruption, kills the whole process). We call Segment.Download() ourselves in
        // TryGetSegment instead, where a failure surfaces as a catchable managed exception.
        private readonly Loader _dmLoader = Loader.Create(LoaderOptions.Default);

        private readonly HashSet<string> _brokenSegments = new();
        private readonly Dictionary<string, List<(string Instance, System.Numerics.Vector3 Position)>> _worldFileNpcs =
            new(StringComparer.OrdinalIgnoreCase);
        // Segments loaded and downloaded once - music zones switch themes back and forth, no need to parse and download
        // a theme again on the main thread while the audio thread renders (found on BoroBongo's branch).
        private readonly Dictionary<string, Segment> _downloadedSegments = new(StringComparer.OrdinalIgnoreCase);
        // Unity fonts from Resources (Constants.Fonts) for texts built at runtime - loaded once per path.
        private readonly Dictionary<string, TMP_FontAsset> _fontAssets = new();

        private ResourceCacheType<ZenKit.World> _world;
        private ResourceCacheType<IModelScript> _modelScript;
        private ResourceCacheType<IModelAnimation> _modelAnimation;
        private ResourceCacheType<IMesh> _mesh;
        private ResourceCacheType<IModel> _model;
        private ResourceCacheType<IModelHierarchy> _modelHierarchy;
        private ResourceCacheType<IModelMesh> _modelMesh;
        private ResourceCacheType<IMultiResolutionMesh> _multiResolutionMesh;
        private ResourceCacheType<IMorphMesh> _morphMesh;
        private ResourceCacheType<IFont> _font;
        private ResourceCacheType<ITexture> _texture;
        private ResourceCacheType<GameObject> _prefab;

        // Kept for TryGetDaedalusVm's loose-file fallback (mods overriding a DAT with one ZenKit can't parse).
        private string _workPath;

        public void Init(string root, bool mountModFiles = false, IReadOnlyList<string> allowedModArchives = null)
        {
            var workPath = FindWorkPath(root);
            _workPath = workPath;
            var diskPaths = FindDiskPaths(root);

            // Mount base VDFs first. Gothic's own VDFs use Older so newest content in the stack wins.
            diskPaths.Where(p => !p.EndsWith(".mod", StringComparison.OrdinalIgnoreCase))
                .ToList().ForEach(v => Vfs.MountDisk(v, VfsOverwriteBehavior.Older));

            // FIXME - As some mods tend to load thousands of additional files from local file system, we can also dynamically check when these files are
            //         requested and load them at that time. Saving multiple minutes of potential loading time.
            // The Chronicles of Myrtana 2.0 (Gothic 2 mod) ships without a loose _work folder - everything is in its .mod
            // archives.
            if (workPath != null)
                Vfs.Mount(Path.GetFullPath(workPath), "/_work", VfsOverwriteBehavior.Older);

            // Mod VDFs (.mod extension) always override base game content, regardless of timestamps.
            // Only mount when mod mode is active — vanilla Gothic has no .mod files, but patched
            // installations might, and mounting them with All would corrupt vanilla VFS.
            if (mountModFiles)
            {
                var modFiles = diskPaths.Where(p => p.EndsWith(".mod", StringComparison.OrdinalIgnoreCase));

                // Multi-language mod packages (e.g. Dolina Zombie) ship every language's .mod archives
                // side by side in Data/ — mounting all of them merges languages together. The mod ini's
                // [FILES] vdf= list says exactly which ones belong together; restrict to that when present.
                if (allowedModArchives is { Count: > 0 })
                    modFiles = modFiles.Where(p =>
                        allowedModArchives.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase));

                modFiles.ToList().ForEach(v => Vfs.MountDisk(v, VfsOverwriteBehavior.All));
            }

            _dmLoader.AddResolver(name =>
            {
                var node = Vfs.Find(name);
                return node?.Buffer.Bytes;
            });
            
            _world = new(
                (s, version) =>
                {
                    // We do not cache the world itself, but only the loading pointer. As Mesh could exhaust our memory consumption.
                    var fireWorld = new ZenKit.World(Vfs, s, version);

                    // The roots' children (smoke under a fire's light) carry the fire world's absolute positions
                    // too - zeroing only the roots put every FIRETREE_MEDIUM
                    // smoke of the world at its absolute (-36, -5, 24) m: a smoke column at the Old Camp's gate.
                    foreach (var root in fireWorld.RootObjects)
                    {
                        if (root.Position != System.Numerics.Vector3.Zero)
                            ShiftFireTreeChildren(root.Children, root.Position);
                    }

                    // FIRE worlds aren't positioned at 0,0,0. We need to do it now, to have the correct parent-child positioning.
                    // Only here, once per cached fire world - VobInitializerDomain places its VOBs relative to the slot.
                    fireWorld.RootObjects.ForEach(i => i.Position = default);

                    return fireWorld;
                }
            );
            
            _modelScript = new(s => new ModelScript(Vfs, s).Cache());
            _model = new(s => new ZenKit.Model(Vfs, s).Cache());
            _modelAnimation = new(s => new ModelAnimation(Vfs, s).Cache());
            _mesh = new(s => new Mesh(Vfs, s).Cache());
            _modelHierarchy = new(s => new ModelHierarchy(Vfs, s).Cache() );
            _modelMesh = new(s => new ModelMesh(Vfs, s).Cache());
            _multiResolutionMesh = new(s => new MultiResolutionMesh(Vfs, s).Cache());
            _morphMesh = new(s => new MorphMesh(Vfs, s).Cache());
            _font = new(s => new Font(Vfs, s).Cache());
            // Textures stay native ZenKit objects: their size and format are cheap native reads, and the pixels of a
            // mip level are decoded only when a Texture2D or the texture array asks for that level. Cache() would
            // decode every mip level as raw AND as RGBA up front - gigabytes for a big mod (Destiny of Myrtana).
            _texture = new(s => new Texture(Vfs, s));

            _prefab = new(s =>
            {
                // Lookup is done in following places:
                // 1. CONTEXT_NAME/Prefabs/... - overwrites lookup path below, used for specific prefabs, for current context (VR, Flat, ...)
                // 2. Prefabs/... - Located inside core module (Gothic-Core), if we don't need special handling.
                var contextPrefixPath = $"{_contextInteractionService.GetContextName()}/{s}";
                return new[] { contextPrefixPath, s }.Select(Resources.Load<GameObject>)
                    .FirstOrDefault(newPrefab => newPrefab != null);
            });
        }

        [CanBeNull]
        public ITexture TryGetTexture([NotNull] string key)
        {
            // 2024 - Initial idea: ZenKit texture data is not cached as we do not need to keep the pixel data in memory as managed objects.
            //        Instead, TextureCache loads the texture data when need and creates a Texture2D.
            // 2025 - But reality shows that loading time from e.g., G2.DragonIsland is reduced from 30sec to 2sec with it (called very often during calculation of WorldChunks)
            // 2026 - The cache keeps the loaded native texture, not its decoded pixels (see Init()).
            try
            {
                return _texture.TryLoad($"{GetPreparedKey(key)}-c.tex", out var item) ? item : null;
            }
            catch (Exception e)
            {
                return null;
            }
        }

        /// <summary>
        /// Once a world is loaded, release data which was cached during loading. We don't need it any longer and free up memory.
        /// </summary>
        public void ReleaseLoadedData()
        {
            _mesh.Dispose();
            _model.Dispose();
            _modelMesh.Dispose();
            _multiResolutionMesh.Dispose();
            _texture.Dispose();
        }

        [CanBeNull]
        public IModelScript TryGetModelScript([NotNull] string key, bool printNotFoundWarning = true)
        {
            var name = GetPreparedKey(key);

            // Like the G2 engine (and OpenGothic), the compiled .msb comes first: mods ship their changed animations
            // only there, while the text .mds can be the vanilla source in _work (DoM's HUMANS/ORC). G1 keeps the text.
            if (_contextGameVersionService.PrefersCompiledModelScript
                && _modelScript.TryLoad($"{name}.msb", out var compiled, false))
                return compiled;

            return _modelScript.TryLoad($"{name}.mds", out var item, printNotFoundWarning) ? item : null;
        }

        [CanBeNull]
        public IModelAnimation TryGetModelAnimation([NotNull] string mds, [NotNull] string key)
        {
            key = $"{GetPreparedKey(mds)}-{GetPreparedKey(key)}.man";
            return _modelAnimation.TryLoad(key, out var item) ? item : null;
        }

        [CanBeNull]
        public IMesh TryGetMesh([NotNull] string key, bool printNotFoundWarning = true)
        {
            return _mesh.TryLoad($"{GetPreparedKey(key)}.msh", out var item, printNotFoundWarning) ? item : null;
        }

        [CanBeNull]
        public IModelHierarchy TryGetModelHierarchy([NotNull] string key, bool printNotFoundWarning = true)
        {
            return _modelHierarchy.TryLoad($"{GetPreparedKey(key)}.mdh", out var item, printNotFoundWarning) ? item : null;
        }

        [CanBeNull]
        public IModel TryGetModel([NotNull] string key, bool printNotFoundWarning = true)
        {
            return _model.TryLoad($"{GetPreparedKey(key)}.mdl", out var item, printNotFoundWarning) ? item : null;
        }

        [CanBeNull]
        public IModelMesh TryGetModelMesh([NotNull] string key, bool printNotFoundWarning = true)
        {
            return _modelMesh.TryLoad($"{GetPreparedKey(key)}.mdm", out var item, printNotFoundWarning) ? item : null;
        }

        [CanBeNull]
        public IMultiResolutionMesh TryGetMultiResolutionMesh([NotNull] string key, bool printNotFoundWarning = true)
        {
            return _multiResolutionMesh.TryLoad($"{GetPreparedKey(key)}.mrm", out var item, printNotFoundWarning) ? item : null;
        }

        [CanBeNull]
        public IMorphMesh TryGetMorphMesh([NotNull] string key, bool printNotFoundWarning = true)
        {
            return _morphMesh.TryLoad($"{GetPreparedKey(key)}.mmb", out var item, printNotFoundWarning) ? item : null;
        }

        [CanBeNull]
        public IFont TryGetFont([NotNull] string key)
        {
            return _font.TryLoad($"{GetPreparedKey(key)}.fnt", out var item) ? item : null;
        }

        /// <summary>
        /// Loading of binary .wav data. For internal use within SoundCreator only.
        /// Please consider using SoundCreator.ToAudioClip() instead.
        /// </summary>
        [CanBeNull]
        /// <summary>
        /// A sound from _WORK/DATA/SOUND/{soundFolder} first (SFX for sound effects), then by name anywhere - a speech file
        /// with the same name (another language's dubbing) doesn't win.
        /// </summary>
        public byte[] TryGetSoundBytes([NotNull] string key, [CanBeNull] string soundFolder)
        {
            if (soundFolder != null)
            {
                var node = Vfs.Resolve($"/_WORK/DATA/SOUND/{soundFolder}/{GetPreparedKey(key)}.wav");
                if (node != null)
                    return node.Buffer.Bytes;
            }
            return TryGetSoundBytes(key);
        }

        public byte[] TryGetSoundBytes([NotNull] string key)
        {
            var node = Vfs.Find($"{GetPreparedKey(key)}.wav");
            return node == null ? null : node.Buffer.Bytes;
        }

        [CanBeNull]
        public Segment TryGetSegment([NotNull] string key)
        {
            if (_brokenSegments.Contains(key))
                return null;
            if (_downloadedSegments.TryGetValue(key, out var downloaded))
                return downloaded;

            Segment segment = null;

            try
            {
                segment = _dmLoader.GetSegment(key);

                // Mods can ship hand-crafted "silence" stubs (e.g. Dolina Zombie's Silience.sgt/.sty/.dls)
                // whose instrument data dmusic can't download.
                segment?.Download(_dmLoader);
                if (segment != null)
                    _downloadedSegments[key] = segment;
                return segment;
            }
            catch (Exception e)
            {
                _brokenSegments.Add(key);
                Logger.LogWarning($"Music segment >{key}< failed to load or download ({e.Message}). Skipping it from " +
                                  "now on.",
                    LogCat.Audio);

                // DmSegment_download leaves the native segment half-initialized on failure. Its finalizer
                // later calls DmSegment_release on that same broken state and double-frees, corrupting the
                // native heap and crashing the whole process (seen on the GC finalizer thread). Suppressing
                // the finalizer intentionally leaks this one native segment instead of risking that crash.
                if (segment != null)
                    GC.SuppressFinalize(segment);

                return null;
            }
        }

        /// <summary>
        /// Load a <b>new</b> <see cref="DaedalusVm"/> from the assets by name. VMs are not cached, thus this call will
        /// <b>always create a new VM</b>. You most likely need to use the prepared VM instances in
        /// <see cref="GameStateService"/> instead.
        /// </summary>
        /// <param name="prepare">Changes the compiled scripts before the VM reads them.</param>
        [CanBeNull]
        public DaedalusVm TryGetDaedalusVm([NotNull] string key, Func<byte[], byte[]> prepare = null)
        {
            // NOTE(lmichaelis): These are not cached, since they contain internal state
            //                   which should not be shared.
            // AllowNullInstanceAccess - Ikarus fix.
            // IgnoreConstSpecifier - Ikarus fix. It is overwriting const entries multiple times.
            // TODO - both flags could be removed for non-Ikarus mods.
            var flags = (byte)(DaedalusExecutionFlags.AllowNullInstanceAccess |
                               DaedalusExecutionFlags.IgnoreConstSpecifier);
            var fileName = $"{GetPreparedKey(key)}.dat";

            try
            {
                if (prepare != null && Vfs.Find(fileName) is { } file)
                    return new DaedalusVm(new Read(prepare(file.Buffer.Bytes)), flags);
                return new DaedalusVm(Vfs, fileName, flags);
            }
            catch (Exception e)
            {
                // A mounted .mod archive can override an engine-side DAT with one ZenKit's native
                // classes can't represent — e.g. G2 "Renovation" (a Union mod) extends C_FightAI.move
                // to 7 entries while ZenKit is fixed at 6, failing the whole VM load. The mod installer
                // still leaves the base-game DAT on disk under _work/, so fall back to that loose copy:
                // for engine data (fight moves, menus, sfx) the vanilla version is a workable stand-in.
                Logger.LogWarning($"[ResourceCacheService] DaedalusVm '{fileName}' failed to load from VFS " +
                                  $"({e.Message}) — trying loose _work fallback",
                    LogCat.ZenKit);

                if (_workPath == null)
                {
                    Logger.LogError($"[ResourceCacheService] No _work folder for a loose '{fileName}' - VM unavailable",
                        LogCat.ZenKit);
                    return null;
                }

                var looseDat = Directory.EnumerateFiles(_workPath, fileName, new EnumerationOptions
                {
                    MatchCasing = MatchCasing.CaseInsensitive,
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true
                }).FirstOrDefault();

                if (looseDat == null)
                {
                    Logger.LogError($"[ResourceCacheService] No loose '{fileName}' found under '{_workPath}' — VM " +
                                    "unavailable",
                        LogCat.ZenKit);
                    return null;
                }

                try
                {
                    var vm = new DaedalusVm(looseDat, flags);
                    Logger.LogWarning($"[ResourceCacheService] Loaded '{fileName}' from loose file '{looseDat}' " +
                                      "instead",
                        LogCat.ZenKit);
                    return vm;
                }
                catch (Exception e2)
                {
                    Logger.LogError($"[ResourceCacheService] Loose fallback '{looseDat}' also failed to load " +
                                    $"({e2.Message}) — VM unavailable",
                        LogCat.ZenKit);
                    return null;
                }
            }
        }

        // FIXME - Should it be used without Gothic game version? Or better always call with it?
        [CanBeNull]
        public ZenKit.World TryGetWorld([NotNull] string key)
        {
            return LoadWorld($"{GetPreparedKey(key)}.zen", null);
        }

        /// <summary>
        /// The NPCs left out of a world by LoadWorld(): script instance and position (cm). Empty for most worlds.
        /// </summary>
        public IReadOnlyList<(string Instance, System.Numerics.Vector3 Position)> GetWorldFileNpcs(string worldName)
        {
            return _worldFileNpcs.TryGetValue($"{GetPreparedKey(worldName)}.zen", out var npcs)
                ? npcs
                : Array.Empty<(string, System.Numerics.Vector3)>();
        }

        /// <summary>
        /// A world with a known ZenKit bug is fixed BEFORE the first parse (ZenKit bug #504, a materials archive
        /// header whose material count starts with a newline byte: The Chronicles of Myrtana 2.0's
        /// ARCHOLOS_MAINLAND.ZEN has 3338, Mroczne Tajemnice's ANCIENTTEMPLE.ZEN 266) - a cheap byte check, so such a
        /// world is parsed once. A world ZenKit still can't read is tried again without the NPCs stored in it
        /// (WorldNpcFilter). Worlds that are fine are parsed from the VFS as before.
        /// </summary>
        private ZenKit.World LoadWorld(string fileName, GameVersion? version)
        {
            byte[] data = null;
            Exception parseException;
            try
            {
                data = Vfs.Find(fileName)?.Buffer.Bytes;
                var headerFixed = TryFixWorldHeader(fileName, data);
                if (headerFixed != null)
                {
                    data = headerFixed;
                    return version == null
                        ? new ZenKit.World(new Read(data))
                        : new ZenKit.World(new Read(data), version.Value);
                }

                return version == null
                    ? new ZenKit.World(Vfs, fileName)
                    : new ZenKit.World(Vfs, fileName, version.Value);
            }
            catch (Exception e)
            {
                parseException = e;
            }

            var npcs = data == null ? null : WorldNpcFilter.HideNpcs(data);
            if (npcs == null || npcs.Count == 0)
                throw parseException;

            Logger.LogWarning($"[ResourceCacheService] {fileName} not readable ({parseException.Message}) - trying " +
                              $"without the {npcs.Count} NPCs stored in it.", LogCat.Loading);
            _worldFileNpcs[fileName] = npcs;
            return version == null
                ? new ZenKit.World(new Read(data))
                : new ZenKit.World(new Read(data), version.Value);
        }

        /// <summary>
        /// The world's bytes with ZenKit bug #504 fixed, or null when the world doesn't need it.
        /// </summary>
        private static byte[] TryFixWorldHeader(string fileName, byte[] data)
        {
            if (data == null)
                return null;

            try
            {
                var headerFixed = ZenWorldArchiveFixDomain.TryFixMaterialCountHeader(data, out var reason);
                if (headerFixed != null)
                    Logger.LogWarning($"[ResourceCacheService] {fileName}: materials archive header fixed before " +
                                      $"parsing ({reason}).", LogCat.ZenKit);
                return headerFixed;
            }
            catch (Exception e)
            {
                // Not an archive layout the check understands (e.g. binary worlds): parse it as is.
                Logger.LogEditor($"[ResourceCacheService] {fileName}: header check skipped ({e.Message}).",
                    LogCat.ZenKit);
                return null;
            }
        }

        /// <summary>
        /// A fire tree's VOBs relative to its root (the root is zeroed by the cache loader).
        /// </summary>
        private static void ShiftFireTreeChildren(List<IVirtualObject> children, System.Numerics.Vector3 offset)
        {
            foreach (var child in children)
            {
                child.Position -= offset;
                ShiftFireTreeChildren(child.Children, offset);
            }
        }

        /// <summary>
        /// We need to be careful to cache only Fire.zen files as they're small and used multiple times on a world.
        /// Therefore by default, we load uncached.
        /// </summary>
        /// <param name="key"></param>
        /// <param name="version"></param>
        /// <param name="cache"></param>
        /// <returns></returns>
        [CanBeNull]
        public ZenKit.World TryGetWorld([NotNull] string key, GameVersion version, bool cache = false)
        {
            if (cache)
            {
                return _world.TryLoad($"{GetPreparedKey(key)}.zen", version, out var item) ? item : null;
            }
            else
            {
                return LoadWorld($"{GetPreparedKey(key)}.zen", version);
            }
        }

        [CanBeNull]
        public GameObject TryGetPrefabObject(PrefabType key, string name = null, GameObject parent = null)
        {
            // worldPositionStays=false - initialize the object at 0,0,0. If needed, we will later set positions.

            var go = Object.Instantiate(TryGetPrefab(key), parent?.transform, worldPositionStays: false);
                
            if (name != null)
                go.name = name;

            return go;
        }

        /// <summary>
        /// Alternative way to load a dynamically named prefab and cache it.
        /// 
        /// HINT: Please check if using PrefabType overload is better suited before using this function.
        /// </summary>
        public GameObject TryGetPrefabObject(string prefabPath, string name = null, GameObject parent = null, bool worldPositionStays = true)
        {
            var prefab = TryGetPrefab(prefabPath);
            if (prefab == null)
                return null;

            var go = Object.Instantiate(prefab, parent?.transform, worldPositionStays);

            if (name != null)
            {
                go.name = name;
            }

            return go;
        }

        /// <summary>
        /// A TMP font from Resources (Constants.Fonts), loaded once and cached. Null if it doesn't exist.
        /// </summary>
        [CanBeNull]
        public TMP_FontAsset TryGetFontAsset([NotNull] string resourcesPath)
        {
            if (_fontAssets.TryGetValue(resourcesPath, out var font))
                return font;

            font = Resources.Load<TMP_FontAsset>(resourcesPath);
            if (font == null)
                Logger.LogWarning($"Font at >{resourcesPath}< not found.", LogCat.Loading);
            _fontAssets[resourcesPath] = font;
            return font;
        }

        [CanBeNull]
        private GameObject TryGetPrefab(PrefabType key)
        {
            return _prefab.TryLoad(key.Path(), out var item) ? item : null;
        }
        
        [CanBeNull]
        private GameObject TryGetPrefab(string prefabPath)
        {
            _prefab.TryLoad(prefabPath, out var item);

            if (item == null)
                Logger.LogError($"Prefab at >{prefabPath}< not found.", LogCat.Loading);

            return item;
        }

        /// <summary>
        /// Hint: This method only removes last file name extension on purpose (multiple endings seems like a bug in mods).
        ///       Will they be rendered in G2 normally anyway?
        ///       e.g., foo.tga.tga => foo.tga
        /// </summary>
        [NotNull]
        public string GetPreparedKey([NotNull] string key)
        {
            return Path.GetFileNameWithoutExtension(key).ToLower();
        }


        /// <summary>
        /// Determines the absolute path to a Gothic installation's <c>_work</c> directory given the installation's
        /// root directory. It does the lookup case-insensitively.
        /// </summary>
        /// <param name="root">A path to a Gothic installation's root directory</param>
        /// <returns>The absolute path to the <c>_work</c> folder of the Gothic installation, null without one (a mod
        /// that ships everything in its archives)</returns>
        private string FindWorkPath(string root)
        {
            var path = PathExtension.FindIgnoringCase(root, "_work");
            if (path == null)
            {
                Logger.LogWarning($"No _work folder in the Gothic installation {root} - only its archives are used.",
                    LogCat.Loading);
                return null;
            }

            return Path.GetFullPath(path, root);
        }

        /// <summary>
        /// Finds all <c>.vdf</c> files in a Gothic installation's <c>data</c> directory given the installation's
        /// root directory. It does the lookup case-insensitively.
        /// </summary>
        /// <param name="root">A path to a Gothic installation's root directory</param>
        /// <returns>A list of absolute paths to all <c>.vdf</c> files the <c>data</c> folder of the Gothic installation</returns>
        private List<string> FindDiskPaths(string root)
        {
            var path = PathExtension.FindIgnoringCase(root, "data") ??
                       throw new DirectoryNotFoundException($"No Data folder in the Gothic installation {root}");

            var data = Path.GetFullPath(path, root);
            var vdfs = Directory.GetFiles(data, "*.vdf", new EnumerationOptions
            {
                MatchCasing = MatchCasing.CaseInsensitive,
                RecurseSubdirectories = true,
                IgnoreInaccessible = true
            });
            var mods = Directory.GetFiles(data, "*.mod", new EnumerationOptions
            {
                MatchCasing = MatchCasing.CaseInsensitive,
                RecurseSubdirectories = true,
                IgnoreInaccessible = true
            });
            var files = vdfs.Concat(mods);

            return files.Select(v => Path.GetFullPath(v, data)).ToList();
        }
    }
}

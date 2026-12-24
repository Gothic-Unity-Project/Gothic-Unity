using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Models.Audio;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.StaticCache;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;
using Mesh = UnityEngine.Mesh;

namespace Gothic.Core.Services.Audio
{
    /// <summary>
    /// Footsteps (Gothic.ini [SOUND] footstepSounds): the ground's sound material for a step (*eventSFXGrnd "Run" ->
    /// RUN_WOOD) like the engine (OpenGothic Npc::emitSoundGround: the material group of the polygon below). Our world
    /// mesh is baked into chunks, but every vertex keeps its texture array index (uv0.z) - the index gives the texture,
    /// the world's materials its group (Ghorri on the jetty: wood, not earth). Wading is water; a VOB below or a
    /// texture we don't know falls back to stone under a ceiling, earth outside.
    /// </summary>
    public class GroundSoundService
    {
        [Inject] private readonly StaticCacheService _staticCacheService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly NpcWaterService _npcWaterService;
        // VobService builds VOBs (VobInitializerDomain), which inject AudioService, which injects this service -
        // injected here, Reflex would build them forever. Resolved on first use (a footstep).
        private VobService _vobService;
        private VobService VobService => _vobService ??= ReflexProjectInstaller.DIContainer.Resolve<VobService>();
        [Inject] private readonly Config.ConfigService _configService;

        private const float _groundRayStart = 0.3f;
        private const float _groundRayLength = 1.5f;
        private const float _wadingDepth = 0.15f;
        private const float _surfaceRayStart = 0.05f;
        private const string _transparentChunkPrefix = "Transparent";

        // Per world: texture array index -> material group; per chunk mesh: its triangles and texture indices.
        private Dictionary<int, MaterialGroup> _opaqueGroups;
        private Dictionary<int, MaterialGroup> _transparentGroups;
        private Dictionary<int, string> _opaqueTextures;
        private Dictionary<int, string> _transparentTextures;
        private readonly Dictionary<Mesh, (int[] Triangles, List<Vector4> Uvs)> _meshData = new();
        private string _worldName;
        // Gothic.ini footstepSounds, read on first use and again when the menu changes it. Stays unset while Gothic.ini
        // isn't loaded (the player scene runs before a game was picked): the default would stick otherwise.
        private bool? _isEnabled;

        public GroundSoundService()
        {
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(Reset);
            GlobalEventDispatcher.PlayerPrefUpdated.AddListener(OnPlayerPrefUpdated);
        }

        /// <summary>
        /// The player's footsteps option: the animations' ground sounds play (AnimationSystem) or are skipped.
        /// </summary>
        public bool IsEnabled
        {
            get
            {
                if (_isEnabled.HasValue)
                    return _isEnabled.Value;

                var isOn = _configService.IsGothicOptionOn(Constants.IniNames.FootstepSounds,
                    Constants.IniNames.FootstepSoundsDefaultValue == 1);
                if (_configService.Gothic != null)
                    _isEnabled = isOn;
                return isOn;
            }
        }

        private void OnPlayerPrefUpdated(string key, object value)
        {
            if (key == Constants.IniNames.FootstepSounds)
                _isEnabled = null;
        }

        public string GetSoundName(string baseName, Vector3 feet)
        {
            return $"{baseName}_{ToSoundSuffix(GetMaterial(feet))}";
        }

        private SurfaceMaterial GetMaterial(Vector3 feet)
        {
            if (_npcWaterService != null &&
                _npcWaterService.TryGetWaterSurface(feet + Vector3.up * _groundRayStart, out var groundY, out var waterY) &&
                waterY - groundY >= _wadingDepth && waterY > feet.y)
                return SurfaceMaterial.Water;

            if (Physics.Raycast(feet + Vector3.up * _groundRayStart, Vector3.down, out var hit, _groundRayLength,
                    1 << Constants.DefaultLayer, QueryTriggerInteraction.Ignore))
            {
                var material = GetTextureMaterial(hit) ?? GetVobMaterial(hit.collider);
                if (material.HasValue)
                    return material.Value;
            }

            return Domain.Audio.GroundSoundDomain.IsUnderWorldCeiling(feet, VobService.IsVobCollider)
                ? SurfaceMaterial.Stone
                : SurfaceMaterial.Earth;
        }

        /// <summary>
        /// What the world sounds like where something touched it (point and the surface's normal): water below a lake's
        /// surface, else the triangle behind the contact point.
        /// </summary>
        public SurfaceMaterial GetSurfaceMaterial(Collider surface, Vector3 point, Vector3 normal)
        {
            if (_npcWaterService != null && _npcWaterService.TryGetWaterSurface(point, out _, out var waterY) &&
                waterY > point.y)
                return SurfaceMaterial.Water;

            var ray = new Ray(point + normal * _surfaceRayStart, -normal);
            var material = surface.Raycast(ray, out var hit, _surfaceRayStart * 2f) ? GetTextureMaterial(hit) : null;
            return material ?? GetVobMaterial(surface) ?? SurfaceMaterial.Undefined;
        }

        /// <summary>
        /// A VOB whose texture tells nothing is wood.
        /// </summary>
        private SurfaceMaterial? GetVobMaterial(Collider collider)
        {
            return VobService.IsVobCollider(collider) ? SurfaceMaterial.Wood : (SurfaceMaterial?)null;
        }

        /// <summary>
        /// The texture of the triangle below (world chunks and VOBs both keep their texture array index in uv0.z): its
        /// world material group, or - G1's world has almost only UNDEF groups (2246 of 2263 materials), the engine then
        /// plays RUN_UNDEF (stone) on grass too - it is guessed from the texture's
        /// name (OWODFLGRASSMI: grass = earth, MOWOBARREL01: wood).
        /// </summary>
        private SurfaceMaterial? GetTextureMaterial(RaycastHit hit)
        {
            if (hit.collider is not MeshCollider meshCollider || meshCollider.sharedMesh == null ||
                hit.triangleIndex < 0)
                return null;

            var name = meshCollider.gameObject.name;
            var isTransparent = name.StartsWith(_transparentChunkPrefix);

            EnsureGroups();
            if (_opaqueGroups == null)
                return null;

            var mesh = meshCollider.sharedMesh;
            if (!_meshData.TryGetValue(mesh, out var data))
            {
                if (!mesh.isReadable)
                    return null;
                var uvs = new List<Vector4>();
                mesh.GetUVs(0, uvs);
                data = (mesh.triangles, uvs);
                _meshData[mesh] = data;
            }

            var vertex = hit.triangleIndex * 3;
            if (vertex >= data.Triangles.Length || data.Triangles[vertex] >= data.Uvs.Count)
                return null;
            var textureIndex = Mathf.RoundToInt(data.Uvs[data.Triangles[vertex]].z);
            var textures = isTransparent ? _transparentTextures : _opaqueTextures;
            if (!textures.TryGetValue(textureIndex, out var texture))
                return null;

            var groups = isTransparent ? _transparentGroups : _opaqueGroups;
            if (groups.TryGetValue(textureIndex, out var group) && group != MaterialGroup.Undefined)
                return ToSurfaceMaterial(group);
            return GuessMaterial(texture);
        }

        // German and English parts of Gothic's texture names.
        private static readonly (SurfaceMaterial Material, string[] Parts)[] _textureGuesses =
        {
            (SurfaceMaterial.Water, new[] { "WATER", "WASSER", "WAT_" }),
            (SurfaceMaterial.Wood, new[] { "WOOD", "HOLZ", "PLANK", "BRETT", "BARREL", "FASS", "BOARD", "BALKEN", "WO_",
                "MOWO" }),
            (SurfaceMaterial.Metal, new[] { "METAL", "EISEN", "IRON", "STAHL" }),
            (SurfaceMaterial.Sand, new[] { "SAND", "BEACH", "STRAND" }),
            (SurfaceMaterial.Earth, new[] { "GRASS", "GRAS", "EARTH", "ERDE", "MUD", "SCHLAMM", "MOOS", "MOSS", "LEAF",
                "BLATT", "DIRT", "DRECK", "WEG", "PATH", "FOREST", "WALD", "GROUND", "BODEN" }),
            (SurfaceMaterial.Stone, new[] { "STONE", "STEIN", "ROCK", "FELS", "WALL", "MAUER", "BRICK", "CAVE",
                "HOEHLE", "TILE", "MARBLE", "MARMOR" })
        };

        private static SurfaceMaterial GuessMaterial(string texture)
        {
            var name = texture.ToUpperInvariant();
            foreach (var (material, parts) in _textureGuesses)
            {
                foreach (var part in parts)
                {
                    if (name.Contains(part))
                        return material;
                }
            }
            return SurfaceMaterial.Undefined;
        }

        private void EnsureGroups()
        {
            if (_opaqueGroups != null && _worldName == _saveGameService.CurrentWorldName)
                return;

            _worldName = _saveGameService.CurrentWorldName;
            var textureGroups = new Dictionary<string, MaterialGroup>(System.StringComparer.OrdinalIgnoreCase);
            var materials = _saveGameService.CurrentWorldData?.Mesh?.Materials;
            if (materials != null)
            {
                foreach (var material in materials)
                {
                    if (!string.IsNullOrEmpty(material.Texture))
                        textureGroups.TryAdd(material.Texture, material.Group);
                }
            }

            _opaqueGroups = ToIndexGroups(_staticCacheService.LoadedTextureInfoOpaque, textureGroups);
            _transparentGroups = ToIndexGroups(_staticCacheService.LoadedTextureInfoTransparent, textureGroups);
            _opaqueTextures = ToIndexTextures(_staticCacheService.LoadedTextureInfoOpaque);
            _transparentTextures = ToIndexTextures(_staticCacheService.LoadedTextureInfoTransparent);
            Logger.Log($"[GroundSound] {_worldName}: {textureGroups.Count} textures, {_opaqueGroups.Count} opaque and " +
                       $"{_transparentGroups.Count} transparent with a material group", LogCat.Audio);
        }

        private static Dictionary<int, string> ToIndexTextures(
            Dictionary<string, (int Index, StaticCacheService.TextureInfo Data)> textures)
        {
            var result = new Dictionary<int, string>();
            if (textures == null)
                return result;
            foreach (var (texture, info) in textures)
                result[info.Index] = texture;
            return result;
        }

        private static Dictionary<int, MaterialGroup> ToIndexGroups(
            Dictionary<string, (int Index, StaticCacheService.TextureInfo Data)> textures,
            Dictionary<string, MaterialGroup> textureGroups)
        {
            var groups = new Dictionary<int, MaterialGroup>();
            if (textures == null)
                return groups;
            foreach (var (texture, info) in textures)
            {
                if (textureGroups.TryGetValue(texture, out var group))
                    groups[info.Index] = group;
            }
            return groups;
        }

        private static SurfaceMaterial ToSurfaceMaterial(MaterialGroup group)
        {
            return group switch
            {
                MaterialGroup.Metal => SurfaceMaterial.Metal,
                MaterialGroup.Stone => SurfaceMaterial.Stone,
                MaterialGroup.Wood => SurfaceMaterial.Wood,
                MaterialGroup.Water => SurfaceMaterial.Water,
                MaterialGroup.Earth => SurfaceMaterial.Earth,
                MaterialGroup.Snow => SurfaceMaterial.Earth,
                _ => SurfaceMaterial.Undefined
            };
        }

        /// <summary>
        /// The engine's names of the ground sounds (C_SFX Run_Earth, Run_Wood, ...).
        /// </summary>
        private static string ToSoundSuffix(SurfaceMaterial material)
        {
            return material switch
            {
                SurfaceMaterial.Metal => "METAL",
                SurfaceMaterial.Stone => "STONE",
                SurfaceMaterial.Wood => "WOOD",
                SurfaceMaterial.Water => "WATER",
                SurfaceMaterial.Earth => "EARTH",
                SurfaceMaterial.Sand => "SAND",
                _ => "UNDEF"
            };
        }

        private void Reset()
        {
            _opaqueGroups = null;
            _transparentGroups = null;
            _meshData.Clear();
        }
    }
}

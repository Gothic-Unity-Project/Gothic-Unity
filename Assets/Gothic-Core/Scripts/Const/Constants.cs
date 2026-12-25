using Gothic.Core.Extensions;
using Gothic.Core.Services;
using UnityEngine;
using ZenKit.Vobs;
using Material = UnityEngine.Material;

namespace Gothic.Core.Const
{
    public static class Constants
    {
        /// <summary>
        /// Gothic.ini keys of our own menu options (written by the settings menu).
        /// </summary>
        public static class IniNames
        {
            // Choice 0 Low / 1 Medium / 2 High: how often moving lights (torch, Light spell) update the world shader.
            public const string LightRefresh = "lightRefresh";
            // Choice 0 Off / 1 Hard / 2 Medium / 3 Soft (default): the dynamic shadows of the sun, moon and lights.
            // Only where the quality level draws shadows at all (PC; Quest has none).
            public const string Shadows = "shadows";
            public const int ShadowsDefaultValue = 3;
            // Slider 0...1: how many lamps/fires near the hero get URP's per-frame shadow (NPCs and the hero cast in
            // it) - 0 = 4 within 20 m, 1 = 12 within 50 m (StationaryLightsService). The others in reach keep their
            // cached shadow of walls and VOBs (LightShadowCacheDomain).
            public const string ShadowRange = "shadowRange";
            public const float ShadowRangeDefaultValue = 0.75f;
            // 1 = "-X HP" numbers over NPC heads and next to the hero's bar, 0 = off (default).
            public const string HitNumbers = "hitNumbers";
            // 1 = "HP/MAX" on health bars (and "MANA/MAX" on the hero's mana bar), 0 = off (default).
            public const string HealthNumbers = "healthNumbers";
            // Slider 0...1 for the "-X HP" numbers: 0 = smallest (default size), 1 = HitNumbersMaxScale times bigger.
            public const string HitNumbersSize = "hitNumbersSize";
            public const float HitNumbersMaxScale = 3f;
            // 1 = the hero walks around in a dialog (5 m bubble, walking away ends it), 0 = pinned (default).
            public const string DialogFreeMovement = "dialogFreeMovement";

            // 1 = the animations' ground sounds play (footsteps, GroundSoundService), 0 = off. In Gothic's own [SOUND]
            // section like zWindEnabled in [ENGINE]: footsteps play in VR and Flat.
            public const string FootstepSounds = "footstepSounds";
            public const string IniSectionSound = "SOUND";
            public const int FootstepSoundsDefaultValue = 1;

            // Gothic's own [SOUND] 0..1, the options' sound effects slider: the SoundEffects mixer group's volume
            // (AudioService). 1 = Gothic's own volume of each sound, the engine's default.
            public const string SoundVolume = "soundVolume";
            public const float SoundVolumeDefaultValue = 1f;

            // [VIDEO] 0..1, vanilla 0.5 = neutral (the menu's Brightness slider).
            public const string VideoBrightness = "zVidBrightness";
            public const float VideoBrightnessDefaultValue = 0.5f;
        }

        public static class Items
        {
            // The engine swaps a lit torch (ITEM_TORCH) for this instance - its visual holds the fire and light.
            public const string BurningTorchInstance = "ItLsTorchBurning";

            /// <summary>
            /// The engine knows the lock pick by its instance name - G1 ItKeLockpick, G2 ItKe_Lockpick (mods keep it).
            /// Keys are named by the lock itself (its Key).
            /// </summary>
            public static bool IsLockPick(string instanceName)
            {
                return string.Equals(instanceName, "ItKeLockpick", System.StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(instanceName, "ItKe_Lockpick", System.StringComparison.OrdinalIgnoreCase);
            }
        }

        public static class Animations
        {
            public const string RootBoneName = "BIP01";
            public const string HeadBoneName = "BIP01 HEAD";
            public const string RightHandBoneName = "BIP01 R HAND";

            // Model script (.mds) of all human NPCs, hero included.
            public const string HumanModelScript = "HUMANS";

            // Animation (Humans.mds) of a fist punch; its sound effect is the hero's fist swing sound.
            public const string FistAttackAnimName = "S_FISTATTACK";

            // Animations (Humans.mds) of sneaking: standing, the forward loop and the backward loop.
            public const string SneakAnimName = "S_SNEAK";
            public const string SneakLoopAnimName = "S_SNEAKL";
            public const string SneakBackAnimName = "S_SNEAKBL";

            // Morph animation of a bow mesh (ITRW_BOW_*.MMB): the frames of the draw.
            public const string BowShootMorphAnimName = "S_SHOOT";

            // Morph animation of a crossbow mesh (ITRWCROSSBOW*.MMB): the engine's reload, the string at the prod.
            public const string CrossbowReloadMorphAnimName = "S_RELAX";
        }

        /// <summary>
        /// Folder and file names of local achievements (Docs/achievements.md).
        /// </summary>
        public static class Achievements
        {
            // One folder name in two places: definition files (StreamingAssets), profiles (persistentDataPath).
            public const string FolderName = "Achievements";

            public const string G1FileName = "g1.json";
            public const string G2FileName = "g2.json";

            // A mod's own list: in its folder, or next to its ini as <ini name> + ModIniFileSuffix.
            public const string ModFileName = "Achievements.json";
            public const string ModIniFileSuffix = ".achievements.json";

            // A list shipped with Gothic-Unity for a mod: StreamingAssets/<FolderName>/<BundledModsFolderName>/
            // <mod ini name without extension>/<ModFileName>, its icons next to it.
            public const string BundledModsFolderName = "Mods";
        }

        /// <summary>
        /// Folder and file names of the in-game Changelog (Docs/changelog.md).
        /// </summary>
        public static class Changelog
        {
            // StreamingAssets/<FolderName>/<FileName>: the releases.
            public const string FolderName = "Changelog";
            public const string FileName = "changelog.json";

            // <persistentDataPath>/<SeenFileName>: the newest release the player opened.
            public const string SeenFileName = "Changelog.json";
        }

        /// <summary>
        /// Resources paths of the TMP fonts for texts built at runtime (ResourceCacheService.TryGetFontAsset).
        /// </summary>
        public static class Fonts
        {
            /// <summary>
            /// An empty font: every character falls back to the sprite asset made from Gothic's font (GothicText).
            /// </summary>
            public const string GothicEmptyPath = "FontAsset/LiberationSans SDF empty";
        }

        /// <summary>
        /// Tuning values of fireplaces and torches (FireService, VobInitializerDomain.CreateFire).
        /// </summary>
        public static class Fires
        {
            // Further away from the camera than this (meters) a fire's effects are off.
            public const float CullDistance = 60f;
            // A fire this close (meters) to light mapped polygons (houses, caves, mines) is indoors - it always burns.
            public const float IndoorRadius = 3f;
        }

        // Unity shaders
        public static readonly Shader ShaderUnlit = Shader.Find("Universal Render Pipeline/Unlit");
        public static readonly Shader ShaderUnlitParticles = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        public static readonly Shader ShaderUI = Shader.Find("Gothic/UI");
        public static readonly Shader ShaderTMPSprite = Shader.Find("TextMeshPro/Sprite");
        public static readonly Shader ShaderDecal = Shader.Find("Shader Graphs/Decal");
        public static readonly Shader ShaderStandard = Shader.Find("Standard");

        public static readonly Material LoadingMaterial; // Used for Vobs and World before applying TextureArray.
        public static readonly Material DebugMaterial = new(ShaderUnlit); // Used for Marvin mode elements like visible WayPoints.

        // Custom shaders
        // For textures like NPCs, _not_ the grouped texture array.
        public static readonly string ShaderSingleMeshLitName = "Lit/SingleMesh";
        public static readonly Shader ShaderSingleMeshLit = Shader.Find(ShaderSingleMeshLitName);
        public static readonly Shader ShaderSingleMeshLitDynamic = Shader.Find("Lit/SingleMesh-Dynamic");

        public static readonly string ShaderWorldLitName = "Lit/World";
        public static readonly Shader ShaderWorldLit = Shader.Find(ShaderWorldLitName);

        public static readonly string ShaderLitAlphaToCoverageName = "Lit/AlphaToCoverage";
        public static readonly Shader ShaderLitAlphaToCoverage = Shader.Find(ShaderLitAlphaToCoverageName);
        public static readonly Shader ShaderLitAlphaToCoverageDynamic = Shader.Find("Lit/AlphaToCoverage-Dynamic");
        
        public static readonly Shader ShaderWater = Shader.Find("Lit/Water");
        public static readonly Shader ShaderBarrier = Shader.Find("Unlit/Barrier");
        public static readonly Shader ShaderThunder = Shader.Find("Unlit/ThunderShader");

        public static readonly Texture2D TextureGothicUnityLogo = Resources.Load<Texture2D>("Gothic-Unity-logo");
        public static readonly Texture2D TextureGothicUnityLogoTransparent = Resources.Load<Texture2D>("Gothic-Unity-logo-transparent");
        public static readonly Texture2D TextureGothicUnityLogoInverse = Resources.Load<Texture2D>("Gothic-Unity-logo-inverse");
        public static readonly Texture2D TextureGothicUnityLogoInverseTransparent = Resources.Load<Texture2D>("Gothic-Unity-logo-inverse-transparent");


        /*
         * Shader properties
         */

        public static readonly int ShaderTypeDefault = 0;
        public static readonly int ShaderTypeTransparent = 3000;

        // Interactable VOB is in focus of player. Brighten up the color by this value.
        public static readonly int ShaderPropertyFocusBrightness = Shader.PropertyToID("_FocusBrightness");
        public static readonly float ShaderPropertyFocusBrightnessDefault = 1f;
        public static readonly float ShaderPropertyFocusBrightnessValue = 10f;
        // NPC textures are brighter than item textures.
        public static readonly float ShaderPropertyFocusBrightnessNpcValue = 2.5f;

        // Item is a "ghost" in hand. i.e. no collision.
        public static readonly int ShaderPropertyTransparency = Shader.PropertyToID("_Alpha");
        public static readonly float ShaderPropertyTransparencyDefault = 1f;
        public static readonly float ShaderPropertyTransparencyValue = 0.60f;

        public const string SceneBootstrap = "Bootstrap";
        public const string ScenePlayer = "Player";
        public const string SceneGameVersion = "GameVersion";
        public const string ScenePreCaching = "PreCaching";
        public const string SceneLogo = "Logo";
        public const string SceneMainMenu = "MainMenu";
        public const string SceneLoading = "Loading";
        public const string SceneDefaultWorld = "DefaultWorld";
        public const string SceneLab = "Lab";

        // Water settings
        public static readonly int ShaderPropertyWaterEffectToggle = Shader.PropertyToID("_UnderwaterEffect");
        

        // Hint: We will never be able to cache lights as their radius is always dynamic.
        public static readonly VirtualObjectType[] StaticCacheVobTypes =
        {
            VirtualObjectType.oCItem,
            VirtualObjectType.oCMOB,
            VirtualObjectType.oCMobBed,
            VirtualObjectType.oCMobContainer,
            VirtualObjectType.oCMobDoor,
            VirtualObjectType.oCMobFire,
            VirtualObjectType.oCMobInter,
            VirtualObjectType.oCMobLadder,
            VirtualObjectType.oCMobSwitch,
            VirtualObjectType.oCMobWheel,
            VirtualObjectType.zCVob,
            VirtualObjectType.zCVobAnimate,
            VirtualObjectType.zCVobStair,
            // Movers with a visual used nowhere else got no bounds (never shown): The Chronicles Of Myrtana's intro ship.
            VirtualObjectType.zCMover
        };

        /*
         * ### Layers
         */

        // Unity's built-in layers
        public static LayerMask DefaultLayer = LayerMask.NameToLayer("Default");
        public static LayerMask TransparentFXLayer = LayerMask.NameToLayer("TransparentFX");
        // solves some weird interactions between the teleport raycast and collider (musicZone/worldTriggerChange)
        public static LayerMask IgnoreRaycastLayer = LayerMask.NameToLayer("Ignore Raycast");
        public static LayerMask WaterLayer = LayerMask.NameToLayer("Water");
        public static LayerMask UILayer = LayerMask.NameToLayer("UI");

        // VR layers (used by the VR backend for player, hands and grabbables)
        public static LayerMask PlayerLayer = LayerMask.NameToLayer("Player"); // Layer 8 (VR backend default)
        public static LayerMask DynamicPoseLayer = LayerMask.NameToLayer("DynamicPose"); // Layer 9 (VR backend default)
        public static LayerMask GrabbableLayer = LayerMask.NameToLayer("Grabbable"); // Layer 20 (VR backend default)
        public static LayerMask HandLayer = LayerMask.NameToLayer("Hand"); // Layer 21 (VR backend default)

        // Custom layers
        public static LayerMask VobItemLayer = LayerMask.NameToLayer("VobItem");
        public static LayerMask VobItemNoWorldCollision = LayerMask.NameToLayer("VobItemNoWorldCollision"); // No collision with world (e.g. while item is in our hands)
        public static LayerMask VobNpcOrMonsterLayer = LayerMask.NameToLayer("VobNpcOrMonster");
        public static LayerMask VobMovableLayer = LayerMask.NameToLayer("VobMovable"); // No collision with world (e.g. for chest lid and door)
        public static LayerMask VobHitbox = LayerMask.NameToLayer("VobHitbox");
        // VR ledge grab points (VrLedgeAnchor). Collides with nothing, only the hands' near grab finds it: leave it out
        // of masks that would see everything.
        public static LayerMask ClimbAnchorLayer = LayerMask.NameToLayer("ClimbAnchor");
        // Items inside a VR slot (holster, backpack, chest). Collides with nothing (hands, body, ground check), only
        // the hands' near grab finds it.
        public static LayerMask VobItemSocketedLayer = LayerMask.NameToLayer("VobItemSocketed");
        // Hover boxes of objects only hovered by hand, e.g. signs without collision (VrInteractable.AddHoverOnly).
        // Shares the socketed items' layer for now: collides with nothing, both hand casts see it. A dedicated layer can
        // only be added in the Editor (ADR 2026-12-22-vr-signpost-names).
        public static LayerMask HoverOnlyLayer = VobItemSocketedLayer;
        // The transformed hero's body (VRSpellTransformPuppet), rendered only by the transformation PiP camera. Collides
        // with nothing.
        public static LayerMask TransformPuppetLayer = LayerMask.NameToLayer("TransformPuppet");

        // Layer mask (not an index) of the solid colliders of doors and chests: body (Default), door wing (VobItem),
        // chest lid (VobMovable), handles (Grabbable).
        public static readonly int MobLockableMask = (1 << DefaultLayer) | (1 << VobItemLayer) |
                                                     (1 << VobMovableLayer) | (1 << GrabbableLayer);

        
        /*
         * ### Tags
         */

        // Default Tags
        public const string PlayerTag = "Player";
        public const string MainCameraTag = "MainCamera";

        // Custom Tags
        public const string VobTag = "GothicVob";

        
        // We need to set the scale so that collision and NPC animation is starting at the right spot.
        public static Vector3 VobZsScale = new(0.1f, 0.1f, 0.1f);

        // e.g. for NPCs to check if they reached a FreePoint already. Value is based on best guess/testing.
        public const float NpcDestinationReachedThreshold = 0.6f;
        public const float NpcRotationSpeed = 500f;

        // An NPC's wall at hip height: a sphere of this radius (at most half the root's height) around its root, hits
        // flatter than this normal.y are floors. The root motion's wall slide (AnimationSystem) and the blocked walk's
        // obstacle probe (NpcMoveBody) use the same one - the probe must see what stopped the walk.
        public const float NpcWallProbeRadius = 0.3f;
        public const float NpcWallMaxNormalY = 0.5f;

        public static float GetNpcWallProbeRadius(float restRootHeight)
        {
            return Mathf.Min(NpcWallProbeRadius, restRootHeight * 0.5f);
        }

        // A thin ray down slips through the seam between two floor meshes, a sphere of this radius doesn't: the ground
        // under an NPC (NpcMoveBody.TryGetGround) and the "below the world" check of a fall (NpcJumpFall).
        public const float NpcGroundSeamProbeRadius = 0.15f;

        // Immersion option dialogFreeMovement: meters between hero and NPC for starting and keeping a dialog.
        public const float DialogFreeMovementRadius = 5f;
        // Immersion option dialogFreeMovement: meters between hero and NPC from which walking away slows down
        // until it stops at DialogFreeMovementRadius.
        public const float DialogSlowDownDistance = 3f;
        // Max height difference (floor, cliff, ladder) to where the hero is held during a dialog.
        public const float DialogMaxHeightDifference = 3f;
        

        // Sound effect (SFX instance) of a sword finishing move.
        public const string SfxSwordFinal = "FIG_SWORDFINAL";

        // Sound effects (SFX instances) of bows and crossbows. BowReload is also the NPCs' t_CBowReload.
        public const string SfxBowShoot = "BowShoot";
        public const string SfxBowReload = "BowReload";
        public const string SfxCrossbowShoot = "CrossbowShoot";
        public const string SfxCrossbowReload = "CrossbowReload";

        // Sound effect (SFX instance) of lighting a torch.
        public const string SfxTorchLight = "TORCH_ENLIGHT";

        public const string SlotRightHand	= "ZS_RIGHTHAND";
        public const string SlotLeftHand	= "ZS_LEFTHAND";
        public const string SlotSword		= "ZS_SWORD";
        public const string SlotLongsword	= "ZS_LONGSWORD";
        public const string SlotBow			= "ZS_BOW";
        public const string SlotCrossbow	= "ZS_CROSSBOW";
        public const string SlotHelmet		= "ZS_HELMET";
        public const string SlotTorso		= "ZS_TORSO";


        // Alter this value to enforce game to recreate cache during next start.
        public const string StaticCacheVersion = "8";

        /// <summary>
        /// Used during pre-caching to calculate world chunks to merge.
        /// We implemented a logic to overcome 9 lights on a mesh - limitation by URP forward rendering.
        /// If you change this value, you also need to alter it inside Shader: StationaryLighting.hlsl --> MAX_AFFECTING_STATIONARY_LIGHTS
        /// </summary>
        public const int MaxLightsPerWorldChunk = 16;

        /*
         * Colors
         */
        
        public static Color TextNormalColor = new Color(1, 1, 1, 1);
        public static Color TextDisabledColor = new Color(1, 1, 1, 0.4f);
        public static Color TextRedColor = new Color(1, 0, 0, 1f);
        public static Color TextYellowColor = new Color(1, 1, 0, 1);
        
        public static string YesLabel = "Yes";
        public static string NoLabel = "No";

        static Constants()
        {
            LoadingMaterial = new Material(ShaderWorldLit);
        }
    }
}

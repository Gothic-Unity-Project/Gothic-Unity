using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gothic.Core.Adapters.Properties;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Caches;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Vob.WayNet;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Services.World;
using JetBrains.Annotations;
using MyBox;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using ZenKit.Util;
using ZenKit.Vobs;
using Light = ZenKit.Vobs.Light;
using LightType = ZenKit.Vobs.LightType;
using Logger = Gothic.Core.Logging.Logger;
using Object = UnityEngine.Object;

namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// Outsourced logic to create actual VOB GO structures.
    /// </summary>
    public class VobInitializerDomain
    {
        // VobService owns this domain and MobAnimationService injects VobService (who else uses a mob) - injected
        // here, Reflex would build them forever. Resolved on first use (a mob built in a used state).
        private MobAnimationService _mobAnimationService;
        private MobAnimationService MobAnimationService =>
            _mobAnimationService ??= ReflexProjectInstaller.DIContainer.Resolve<MobAnimationService>();

        /// <summary>
        /// A child VOB got its own container (VobService makes the mobs among them usable for NPCs).
        /// </summary>
        public System.Action<VobContainer> ChildVobCreated;

        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly VobSoundCullingService _vobSoundCullingService;
        [Inject] private readonly MeshService _meshService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly StationaryLightsService _stationaryLightsService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly WindService _windService;
        [Inject] private readonly FireService _fireService;

        // Ids of logic VOBs below lazily loaded VOBs that were created with the world (MarkCreatedEarly).
        private readonly HashSet<int> _createdEarlyVobIds = new();
        private readonly HashSet<string> _loggedHelperMobs = new();
        private readonly HashSet<string> _loggedNoHierarchyMobs = new();


        /// <summary>
        /// Generic root method to create a VOB of any type.
        /// Type specific creation will be handled inside further Create*() methods.
        ///
        /// parentWorldPosition - When we load Lights, we need to assign the shader's Index. As lazy loading will randomly load them,
        ///                       and Lights could be sub-VOBs inside fire, we need to find the index from WorldPosition calculated at
        ///                       caching times. Same calculation! (ZenKit.IVirtualVob.Position + ZK.parentPos
        /// </summary>
        /// <param name="parentVob">The ZenKit parent of a child VOB of the world.</param>
        /// <param name="isRelativeToParent">A fire tree's VOB (and its children): its position is relative to the
        /// fire's slot, not in world space (the cache loader made it so).</param>
        public void InitVob(IVirtualObject vob, GameObject parent, Vector3 parentWorldPosition, bool isRootVob,
            IVirtualObject parentVob = null, bool isRelativeToParent = false)
        {
            InitVob(vob, parent, parentWorldPosition, isRootVob, parentVob, isRelativeToParent, Pose.identity);
        }

        /// <param name="parentVobPose">The stored world pose (Gothic's) of the VOB the parent GO stands for - a child
        /// VOB keeps its offset to it.</param>
        private void InitVob(IVirtualObject vob, GameObject parent, Vector3 parentWorldPosition, bool isRootVob,
            IVirtualObject parentVob, bool isRelativeToParent, Pose parentVobPose)
        {
            var worldPosition = parentWorldPosition + vob.Position.ToUnityVector();
            GameObject go = null;

            switch (vob.Type)
            {
                case VirtualObjectType.oCItem:
                    go = CreateItem((Item)vob, parent);
                    break;
                case VirtualObjectType.oCMobContainer:
                    go = CreateMobContainer((Container)vob, parent);
                    break;
                case VirtualObjectType.zCVobSound:
                    if (_configService.Dev.EnableGameSounds)
                    {
                        go = CreateSound((Sound)vob, parent);
                    }

                    break;
                case VirtualObjectType.zCVobSoundDaytime:
                    if (_configService.Dev.EnableGameSounds)
                    {
                        go = CreateSoundDaytime((SoundDaytime)vob, parent);
                    }

                    break;
                case VirtualObjectType.oCZoneMusic:
                case VirtualObjectType.oCZoneMusicDefault:
                    go = CreateZoneMusic((ZoneMusic)vob, parent);
                    break;
                case VirtualObjectType.zCVobSpot:
                case VirtualObjectType.zCVobStartpoint:
                    go = CreateSpot(vob, parent, _configService.Dev.ShowFreePoints);
                    break;
                case VirtualObjectType.oCTriggerChangeLevel:
                    go = CreateTriggerChangeLevel((TriggerChangeLevel)vob, parent);
                    break;
                case VirtualObjectType.zCVob:
                    if (vob.Visual == null)
                    {
                        CreateDebugObject(vob, parent);
                        break;
                    }

                    switch (vob.Visual!.Type)
                    {
                        case VisualType.Decal:
                            if (_configService.Dev.EnableDecalVisuals)
                            {
                                go = CreateDecal(vob, parent);
                            }

                            break;
                        case VisualType.ParticleEffect:
                            if (_configService.Dev.EnableParticleEffects)
                            {
                                go = CreatePfx(vob, parent, isRelativeToParent);
                            }

                            break;
                        default:
                            go = CreateDefaultMesh(vob, parent);
                            break;
                    }

                    break;
                case VirtualObjectType.oCMobInter:
                    if (vob.Name.ContainsIgnoreCase("bench") ||
                        vob.Name.ContainsIgnoreCase("chair") ||
                        vob.Name.ContainsIgnoreCase("throne") ||
                        vob.Name.ContainsIgnoreCase("barrelo"))
                    {
                        // go = CreateSeat(vob, parent);
                        go = CreateDefaultMesh(vob, parent);
                        break;
                    }

                    go = CreateDefaultMesh(vob, parent);
                    break;
                case VirtualObjectType.oCMobDoor:
                    go = CreateDefaultMesh(vob, parent);
                    break;
                case VirtualObjectType.oCMobSwitch:
                case VirtualObjectType.oCMOB:
                case VirtualObjectType.zCVobStair:
                case VirtualObjectType.oCMobBed:
                case VirtualObjectType.oCMobWheel:
                    go = CreateDefaultMesh(vob, parent);
                    break;
                case VirtualObjectType.zCVobAnimate:
                    go = CreateAnimatedVob((Animate)vob, parent);
                    break;
                case VirtualObjectType.oCMobFire:
                    go = CreateFire((Fire)vob, parent, worldPosition);
                    break;
                case VirtualObjectType.zCVobLight:
                    go = CreateLight((Light)vob, parent, worldPosition);
                    break;
                case VirtualObjectType.oCMobLadder:
                    go = CreateDefaultMesh(vob, parent);
                    break;
                case VirtualObjectType.zCMover:
                    go = CreateMover((IMover)vob, parent);
                    break;
                case VirtualObjectType.zCPFXController:
                    // DeveloperConfig.EnableParticleEffects: a running controller shows its effect (sparks over the
                    // pentagram, Xardas's tower). Controllers started by a trigger aren't handled yet.
                    var pfxController = vob as IParticleEffectController;
                    var pfxEffect = pfxController != null ? GetPfxControllerEffect(pfxController) : null;
                    if (_configService.Dev.EnableParticleEffects && pfxController is { InitiallyRunning: true } &&
                        !string.IsNullOrEmpty(pfxEffect))
                    {
                        go = _meshService.CreateVobPfx(pfxEffect, GetPfxPosition(vob, parent, isRelativeToParent),
                            vob.Rotation.ToUnityQuaternion(), parent);
                        break;
                    }

                    // Diagnostics (editor only - compiled out with its arguments in builds): controllers started later
                    // by a trigger (not handled yet) - which effect, where.
                    if (pfxController != null)
                        Logger.LogEditor($"[PFX] Controller '{vob.Name}' ({pfxEffect}) at " +
                                         $"{vob.Position.ToUnityVector()} waits for a trigger - not shown", LogCat.Vob);

                    // A Particle controller makes no sense without a visual to show.
                    // Therefore, removing it now (as it's also not included in official G1 saves, and not visible within Spacer)
                    if (!vob.ShowVisual)
                    {
                        break;
                    }

                    // For SaveGame comparison, we load our fallback Prefab and set VobProperties.
                    // Remove it from here once we properly implement and handle it.
                    go = CreateEmptyDefaultVob(vob, parent);
                    break;
                case VirtualObjectType.zCTriggerList:
                    // This value is always true when a new game/world is loaded. (Compared with G1 save game.)
                    ((TriggerList)vob).SendOnTrigger = true;

                    go = GetPrefab(vob, parent);
                    go.name = $"TriggerList_{vob.Name}";
                    go.GetComponent<TriggerListHandler>().Init((ITriggerList)vob);
                    break;
                case VirtualObjectType.oCTriggerScript:
                    go = CreateTriggerScript((ITriggerScript)vob, parent);
                    break;
                case VirtualObjectType.zCCodeMaster:
                    go = GetPrefab(vob, parent);
                    go.name = $"CodeMaster_{vob.Name}";
                    go.GetComponent<CodeMasterHandler>().Init((ICodeMaster)vob);
                    break;
                case VirtualObjectType.zCTrigger:
                    go = CreateTriggerZone(vob, parent, $"TriggerZone_{vob.Name}");
                    go.GetComponent<TriggerZoneHandler>().Init((ITrigger)vob);
                    break;
                case VirtualObjectType.oCTouchDamage:
                    go = CreateTriggerZone(vob, parent, $"TouchDamage_{vob.Name}");
                    go.GetComponent<TouchDamageHandler>().Init((ITouchDamage)vob);
                    break;
                case VirtualObjectType.zCTriggerUntouch:
                    go = CreateTriggerZone(vob, parent, $"TriggerUntouch_{vob.Name}");
                    go.GetComponent<TriggerUntouchHandler>().Init((ITriggerUntouch)vob);
                    break;
                case VirtualObjectType.zCTriggerWorldStart:
                    go = GetPrefab(vob, parent);
                    go.name = $"TriggerWorldStart_{vob.Name}";
                    go.GetComponent<TriggerWorldStartHandler>().Init((ITriggerWorldStart)vob);
                    break;
                case VirtualObjectType.zCMoverController:
                    go = GetPrefab(vob, parent);
                    go.name = $"MoverController_{vob.Name}";
                    go.GetComponent<MoverControllerHandler>().Init((IMoverController)vob);
                    break;
                case VirtualObjectType.zCMessageFilter:
                    go = GetPrefab(vob, parent);
                    go.name = $"MessageFilter_{vob.Name}";
                    go.GetComponent<MessageFilterHandler>().Init((IMessageFilter)vob);
                    break;
                case VirtualObjectType.Ignored:
                case VirtualObjectType.Unknown:
                case var _ when IsUnbuiltVobType(vob.Type):
                    // For SaveGame comparison, we load our fallback Prefab and set VobProperties.
                    // Remove it from here once we properly implement and handle it.
                    CreateEmptyDefaultVob(vob, parent);
                    // Their children are created anyway: G2 Irdorath's cutscene cameras carry the trigger lists that
                    // move its pillars and gates. Root ones: VobService made their children roots already.
                    if (!isRootVob)
                        InitChildren(vob, parent, worldPosition, isRelativeToParent, parentVobPose);
                    return;
                case VirtualObjectType.zCVobLevelCompo:
                    // Nothing to do.
                    return;
                default:
                    Logger.LogError($"VobType={vob.Type} not yet handled. And we didn't know we need to do so. ;-)",
                        LogCat.Vob);
                    return;
            }

            // A decal/particle VOB skipped because those visuals are off (both off in Production) still carries its
            // children: an empty GameObject holds them. G2 Irdorath's trap and bridge triggers are children of particle
            // VOBs, G2's treasure X marks children of decals. Root ones: VobService made their children roots already.
            if (!go && !isRootVob && vob.Children.Count > 0 && IsVisualDisabled(vob))
            {
                go = new GameObject($"{vob.Name} (visual off)");
                go.SetParent(parent);
                go.transform.SetPositionAndRotation(vob.Position.ToUnityVector(), vob.Rotation.ToUnityQuaternion());
            }

            // Do not check children if the current VOB can't be created.
            if (!go)
                return;

            var ownPose = new Pose(vob.Position.ToUnityVector(), vob.Rotation.ToUnityQuaternion());

            // A child VOB's position is in world space like a root's (Gothic stores it so) - it stayed at its parent's
            // origin: Mroczne Tajemnice's sacks on a cart lay 17 m away next to their parent sack, The Chronicles Of
            // Myrtana's intro ship had all its crates in one pile. A fire tree's VOBs are relative to its slot.
            if (!isRootVob && !isRelativeToParent)
            {
                PlaceAtOffsetToParent(go, parent, parentVobPose, ownPose);

                // Its lights took their position and nearby renderers when they were built - at the parent: a child
                // fireplace lit its parent's surroundings. Only a light and a fire (its fire tree) carry lights yet,
                // its own child VOBs are built after this.
                if (vob.Type == VirtualObjectType.zCVobLight && go.TryGetComponent<StationaryLight>(out var light))
                    light.Refresh();
                else if (vob.Type == VirtualObjectType.oCMobFire)
                    foreach (var fireLight in go.GetComponentsInChildren<StationaryLight>(true))
                        fireLight.Refresh();
            }

            // Trees and grass with Gothic's wind mode sway - WindService decides which.
            _windService.Register(vob, go);

            var ownContainer = isRootVob ? null : EnsureOwnVobLoader(vob, go, parentVob);

            // A mob saved in a used state (a pillar pushed over, a lever pulled) shows that state's pose. A root VOB's
            // container is the lazy loader's above it, a child's its own VobLoader.
            if (vob is IInteractiveObject)
            {
                ownContainer ??= go.GetComponentInParent<VobLoader>()?.Container;
                if (ownContainer?.Vob == vob)
                    MobAnimationService.ShowStatePose(ownContainer);
            }

            // A signpost, shop sign or grave shows its name when hovered (the platform decides how).
            if (_vmCacheService.ShowsFocusNameOnHover(vob))
            {
                ownContainer ??= go.GetComponentInParent<VobLoader>()?.Container;
                if (ownContainer?.Vob == vob)
                    GlobalEventDispatcher.NamedMobBuilt.Invoke(ownContainer, go);
            }

            // Static VOBs in caves/houses take the light of the floor below (StationaryLightsService).
            if (vob.Type is not (VirtualObjectType.oCItem or VirtualObjectType.zCVobLight or
                VirtualObjectType.zCMover or VirtualObjectType.zCPFXController))
                _stationaryLightsService.ApplyWorldLight(go);

            // Trigger zones, trigger scripts, touch damage, music zones and level changes are scaled to their bounding
            // box - their children are created next to them, below the GO that stands for their parent (a root's
            // loader stands at its own pose).
            if (IsScaledToBoundingBox(vob.Type))
                InitChildren(vob, parent, worldPosition, isRelativeToParent, isRootVob ? ownPose : parentVobPose);
            else
                InitChildren(vob, go, worldPosition, isRelativeToParent, ownPose);
        }

        /// <summary>
        /// The VOB's children, except the logic VOBs VobService already created with the world (MarkCreatedEarly).
        /// </summary>
        /// <param name="childParentVobPose">The stored world pose of the VOB childParent stands for.</param>
        private void InitChildren(IVirtualObject vob, GameObject childParent, Vector3 worldPosition,
            bool isRelativeToParent, Pose childParentVobPose)
        {
            foreach (var childVob in vob.Children)
            {
                if (childVob.Id != 0 && _createdEarlyVobIds.Contains(childVob.Id))
                    continue;
                InitVob(childVob, childParent, worldPosition, false, vob, isRelativeToParent, childParentVobPose);
            }
        }

        /// <summary>
        /// Gothic stores a child VOB in world space and keeps its offset to the parent's stored pose (OpenGothic:
        /// local = inverse(parent) * child). That offset is applied to where the parent GO is now: a mover is already
        /// at its first key (MoverAdapter), a save game stored it and its children where it had moved to.
        /// </summary>
        private static void PlaceAtOffsetToParent(GameObject go, GameObject parent, Pose parentVobPose, Pose vobPose)
        {
            var inverseParentRotation = Quaternion.Inverse(parentVobPose.rotation);
            var localPosition = inverseParentRotation * (vobPose.position - parentVobPose.position);
            var localRotation = inverseParentRotation * vobPose.rotation;

            // Position and rotation only - a GO between parent and go, or a parent's scale, doesn't change the offset.
            var parentTransform = parent.transform;
            go.transform.SetPositionAndRotation(parentTransform.position + parentTransform.rotation * localPosition,
                parentTransform.rotation * localRotation);
        }

        /// <summary>
        /// The GO is moved to the center of the VOB's bounding box and scaled to it.
        /// </summary>
        private static bool IsScaledToBoundingBox(VirtualObjectType type)
        {
            return type is VirtualObjectType.zCTrigger or VirtualObjectType.zCTriggerUntouch or
                VirtualObjectType.oCTriggerScript or VirtualObjectType.oCTouchDamage or
                VirtualObjectType.oCZoneMusic or VirtualObjectType.oCZoneMusicDefault or
                VirtualObjectType.oCTriggerChangeLevel;
        }

        /// <summary>
        /// A logic VOB below a lazily loaded VOB was created with the world (VobService) - its parent skips it.
        /// </summary>
        public void MarkCreatedEarly(IVirtualObject vob)
        {
            _createdEarlyVobIds.Add(vob.Id);
        }

        public void ClearCreatedEarly()
        {
            _createdEarlyVobIds.Clear();
        }

        /// <summary>
        /// Decal and particle VOBs aren't built while those visuals are off.
        /// </summary>
        public bool IsVisualDisabled(IVirtualObject vob)
        {
            return vob.Visual?.Type switch
            {
                VisualType.Decal => !_configService.Dev.EnableDecalVisuals,
                VisualType.ParticleEffect => !_configService.Dev.EnableParticleEffects,
                _ => false
            };
        }

        /// <summary>
        /// VOB types InitVob only creates an empty placeholder for (cutscene cameras, fog zones, ...). VobService asks it
        /// too, so both build the same ones.
        /// </summary>
        public static bool IsUnbuiltVobType(VirtualObjectType type)
        {
            return type is VirtualObjectType.zCVobScreenFX or VirtualObjectType.oCCSTrigger or
                VirtualObjectType.zCVobLensFlare or VirtualObjectType.zCZoneZFog or VirtualObjectType.zCZoneZFogDefault or
                VirtualObjectType.zCZoneVobFarPlane or VirtualObjectType.zCZoneVobFarPlaneDefault or
                VirtualObjectType.zCCSCamera or VirtualObjectType.zCCamTrj_KeyFrame or VirtualObjectType.oCTouchDamage or
                VirtualObjectType.zCEarthquake;
        }

        public void SetPosAndRot(GameObject obj, System.Numerics.Vector3 position, Matrix3x3 rotation)
        {
            obj.transform.SetLocalPositionAndRotation(position.ToUnityVector(), rotation.ToUnityQuaternion());
        }

        /// <summary>
        /// World items carry it as name or only as instance.
        /// </summary>
        private static bool IsLockPick(string itemName)
        {
            return Constants.Items.IsLockPick(itemName);
        }

        private GameObject GetPrefab(IVirtualObject vob, GameObject parent = null)
        {
            GameObject go;
            var name = vob.Name;

            switch (vob.Type)
            {
                case VirtualObjectType.oCItem:
                    var vobItem = (IItem)vob;
                    var itemName = vobItem.Instance.NotNullOrEmpty() ? vobItem.Instance : vobItem.Name;
                    var item = _vmCacheService.TryGetItemData(itemName)!;
                    var mainFlag = (VmGothicEnums.ItemFlags)item.MainFlag;

                    if (mainFlag is VmGothicEnums.ItemFlags.ItemKatNf or VmGothicEnums.ItemFlags.ItemKatFf)
                        go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobItemWeapon, name: name,
                            parent: parent);
                    else if (IsLockPick(name) || IsLockPick(itemName))
                        go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobItemLockPick, name: name,
                            parent: parent);
                    else
                        go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobItem, name: name, parent: parent);

                    break;
                case VirtualObjectType.zCVobSpot:
                case VirtualObjectType.zCVobStartpoint:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobSpot, name: name, parent: parent);
                    break;
                case VirtualObjectType.zCVobSound:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobSound, name: name, parent: parent);
                    break;
                case VirtualObjectType.zCVobSoundDaytime:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobSoundDaytime, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.oCZoneMusic:
                case VirtualObjectType.oCZoneMusicDefault:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobMusic, name: name, parent: parent);
                    break;
                case VirtualObjectType.oCMOB:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.Vob, name: name, parent: parent);
                    break;
                case VirtualObjectType.oCMobFire:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobFire, name: name, parent: parent);
                    break;
                case VirtualObjectType.oCMobInter:
                    // Mobs used with a melee tool (e.g. G2 treasure X marks + pickaxe) can be dug up by hitting them.
                    if (_vmCacheService.IsDigSpot(vob))
                    {
                        go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobInteractableDigSpot);
                    }
                    else if (vob.Name.ContainsIgnoreCase("bench") ||
                             vob.Name.ContainsIgnoreCase("chair") ||
                             vob.Name.ContainsIgnoreCase("throne") ||
                             vob.Name.ContainsIgnoreCase("barrelo"))
                    {
                        go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobInteractableSeat);
                    }
                    else
                    {
                        go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobInteractable);
                    }

                    break;
                case VirtualObjectType.oCMobBed:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobBed, name: name, parent: parent);
                    break;
                case VirtualObjectType.oCMobWheel:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobWheel, name: name, parent: parent);
                    break;
                case VirtualObjectType.oCMobSwitch:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobSwitch, name: name, parent: parent);
                    break;
                case VirtualObjectType.oCMobDoor:
                    // G2 beds are named BEDHIGH_NW_..., not only BED_... (they were built as doors - no focus, no use).
                    go = vob.IsBed()
                        ? _resourceCacheService.TryGetPrefabObject(PrefabType.VobBed, name: name, parent: parent)
                        : _resourceCacheService.TryGetPrefabObject(PrefabType.VobDoor, name: name, parent: parent);
                    break;
                case VirtualObjectType.oCMobContainer:
                    // A container without a lid (orc mummies, barrels) is set up like other mobs: highlight + use, the
                    // platform shows its loot.
                    go = _resourceCacheService.TryGetPrefabObject(
                        vob.IsLidlessContainer() ? PrefabType.VobInteractable : PrefabType.VobContainer, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.oCMobLadder:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobLadder, name: name, parent: parent);
                    break;
                case VirtualObjectType.zCVobAnimate:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobAnimate, name: name, parent: parent);
                    break;
                case VirtualObjectType.zCVobLight:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobLight, name: name, parent: parent);
                    break;
                case VirtualObjectType.oCTriggerChangeLevel:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobTriggerChangeLevel, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.oCTriggerScript:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobTriggerScript, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.zCTrigger:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobTrigger, name: name, parent: parent);
                    break;
                case VirtualObjectType.zCTriggerList:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobTriggerList, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.zCTriggerUntouch:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobTriggerUntouch, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.oCTouchDamage:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobTouchDamage, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.zCTriggerWorldStart:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobTriggerWorldStart, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.zCCodeMaster:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobCodeMaster, name: name, parent: parent);
                    break;
                case VirtualObjectType.zCMover:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobMover, name: name, parent: parent);
                    break;
                case VirtualObjectType.zCMoverController:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobMoverController, name: name,
                        parent: parent);
                    break;
                case VirtualObjectType.zCMessageFilter:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.VobMessageFilter, name: name,
                        parent: parent);
                    break;
                default:
                    go = _resourceCacheService.TryGetPrefabObject(PrefabType.Vob, name: name, parent: parent);
                    break;
            }

            return go;
        }

        /// <summary>
        /// Create nothing than an empty Prefab GO with VobProperties.
        /// Needed for proper SaveGame comparison (VOB counts).
        ///
        /// FIXME - As we have Lazy Loading now, we can remove this one and simply collect all Lazy.Components and other objects during save.
        /// </summary>
        private GameObject CreateEmptyDefaultVob(IVirtualObject vob, GameObject parent)
        {
            var go = GetPrefab(vob);

            go.SetParent(parent);

            return go;
        }

        /// <summary>
        /// Some fire slots have the light too low to cast light onto the mesh and the surroundings.
        /// </summary>
        [CanBeNull]
        private GameObject CreateFire(Fire vob, GameObject parent, Vector3 worldPosition)
        {
            var go = CreateDefaultMesh(vob, parent);

            // A fireplace without a fire tree is still a mesh - returning null dropped its child VOBs. Mroczne
            // Tajemnice's smithy on the smugglers' beach (a high fireplace below another one) was missing.
            if (vob.VobTree == "")
            {
                return go;
            }

            var fireWorld = _resourceCacheService.TryGetWorld(vob.VobTree, _contextGameVersionService.Version, true);

            if (fireWorld == null)
            {
                Logger.LogWarning($"Fire world {vob.VobTree} not found. Skipping usage...", LogCat.Loading);
                return go;
            }
            var slot = go.FindChildRecursively(vob.Slot) ?? go;
            var childCountBefore = slot.transform.childCount;
            CreateFireVobs(fireWorld.RootObjects, slot, worldPosition);

            // The fire tree burns by the scheme's mob routine (lit at night), always indoors (light mapped: houses,
            // mines), can be toggled and is off when far away (FireService).
            var fireObjects = new List<GameObject>();
            for (var i = childCountBefore; i < slot.transform.childCount; i++)
                fireObjects.Add(slot.transform.GetChild(i).gameObject);
            var scheme = vob.GetVisualScheme();
            var isIndoor =
                _stationaryLightsService.IsNearLightMappedPolygons(worldPosition, Constants.Fires.IndoorRadius);
            _fireService.Register(go, scheme, isIndoor, fireObjects);

            return go;
        }

        /// <summary>
        /// A fire itself is a .zen file which contains children.
        /// </summary>
        private void CreateFireVobs(List<IVirtualObject> vobs, GameObject parent, Vector3 worldPosition)
        {
            // A fire tree's VOB positions are relative to the fire's slot - the cache loader zeroed the roots and
            // shifted their children (ResourceCacheService.TryGetWorld).
            foreach (var vob in vobs)
                InitVob(vob, parent, worldPosition, false, isRelativeToParent: true);
        }

        private GameObject CreateLight(Light vob, GameObject parent, Vector3 worldPosition)
        {
            // Static lights are baked into the world's vertex light outdoors. In light mapped areas (caves, houses)
            // they light the walls only via lightmaps we don't render - there they get a runtime light slot.
            if (vob.LightStatic && !_stationaryLightsService.IsNearLightMappedPolygons(worldPosition, vob.Range * .01f))
                return null;

            var go = GetPrefab(vob);
            go.name = $"{vob.LightType} Light {vob.Name}";

            // TODO - We need to be careful. It might be, that a light is in a sub-GO structure, where we need the parent pos+rot.
            go.SetParent(parent, true, true);

            var lightComp = go.GetComponent<StationaryLight>();
            lightComp.Color = new Color(vob.Color.R / 255f, vob.Color.G / 255f, vob.Color.B / 255f, vob.Color.A / 255f);
            lightComp.Type = vob.LightType == LightType.Point
                ? UnityEngine.LightType.Point
                : UnityEngine.LightType.Spot;
            lightComp.Range = vob.Range * .01f;
            lightComp.SpotAngle = vob.ConeAngle;
            lightComp.Intensity = 1;

            // A static light is in the world's lightmaps (EnableWorldLightmaps) - it lights VOBs and NPCs only.
            lightComp.IsBakedIntoWorld = vob.LightStatic && _stationaryLightsService.HasWorldLightmaps;
            // Street lamps and camp fires dim by day (StationaryLightsService.SetDaylight) - not the lights under a
            // light mapped ceiling (houses, caves, Khorinis' sewers below the market).
            var isUnderCeiling = _stationaryLightsService.HasLightMappedCeiling(worldPosition);
            lightComp.IsOutdoor = !isUnderCeiling;
            // A light under a roof doesn't light the outside walls through the house (StationaryLighting.hlsl).
            lightComp.IsIndoor = isUnderCeiling;

            // All world lights share the shader slots - the ones closest to the camera get them.
            lightComp.RuntimeLinearColor = lightComp.Color.linear;
            lightComp.Init();
            _stationaryLightsService.CheckEnclosedLamp(lightComp);

            return go;
        }

        private GameObject CreateMover(IMover vob, GameObject parent)
        {
            // Each mover starts "Closed" in a world entered for the first time. A save game (or a world we left)
            // keeps its state, e.g. a move in progress (MoverAdapter), as does a loop triggered before this
            // lazy creation (VobService.DispatchTrigger).
            if (_saveGameService.IsWorldEnteredFirstTime && !vob.IsLoopRunning())
                vob.MoverState = (int)VmGothicEnums.MoverState.Closed;

            var go = CreateDefaultMesh(vob, parent);

            // Movers without a mesh (e.g. invisible anchors of a chain) still need a GO that carries the adapter.
            if (go == null)
            {
                go = GetPrefab(vob, parent);
                go.name = $"Mover_{vob.Name}";
                go.transform.SetPositionAndRotation(vob.Position.ToUnityVector(), vob.Rotation.ToUnityQuaternion());
            }

            go.GetComponent<MoverAdapter>().Init(vob, vob.Target);

            return go;
        }

        private GameObject CreateItem(IItem vob, GameObject parent)
        {
            string itemName;

            if (!string.IsNullOrEmpty(vob.Instance))
                itemName = vob.Instance;
            else if (!string.IsNullOrEmpty(vob.Name))
                itemName = vob.Name;
            else
                throw new Exception("Vob Item -> no usable name found.");

            var item = _vmCacheService.TryGetItemData(itemName);

            if (item == null)
                return null;

            var prefabInstance = GetPrefab(vob);
            var vobObj = CreateItemMesh(item, prefabInstance, parent);

            if (vobObj == null)
            {
                Object.Destroy(prefabInstance); // No mesh created. Delete the prefab instance again.
                Logger.LogWarning(
                    $"There should be no! object which can't be found n:{vob.Name} i:{vob.Instance}. " +
                    $"We need to use >PxVobItem.instance< to do it right!", LogCat.Vob);
                return null;
            }

            return vobObj;
        }

        private GameObject CreateItemMesh(ItemInstance item, GameObject go, GameObject parent)
        {
            var mrm = _resourceCacheService.TryGetMultiResolutionMesh(item.Visual);

            if (mrm != null)
            {
                return _meshService.CreateVob(item.Visual, mrm, parent: parent, rootGo: go, useColliderCache: true,
                    useTextureArray: false, colliderKind: item.GetColliderKind());
            }

            // shortbow (itrw_bow_l_01) has no mrm, but has mmb
            var mmb = _resourceCacheService.TryGetMorphMesh(item.Visual);

            return _meshService.CreateVob(item.Visual, mmb, parent: parent, rootGo: go, useColliderCache: true,
                colliderKind: item.GetColliderKind());
        }

        public GameObject CreateItemMesh(ItemInstance item, GameObject parentGo, Vector3 position)
        {
            var mrm = _resourceCacheService.TryGetMultiResolutionMesh(item.Visual);
            if (mrm != null)
            {
                return _meshService.CreateVob(item.Visual, mrm, position, default, false, parentGo,
                    useTextureArray: false);
            }

            // shortbow (itrw_bow_l_01) has no mrm, but has mmb
            var mmb = _resourceCacheService.TryGetMorphMesh(item.Visual);

            return _meshService.CreateVob(item.Visual, mmb, position, default, parentGo, useColliderCache: true,
                colliderKind: item.GetColliderKind());
        }


        [CanBeNull]
        private GameObject CreateMobContainer(Container vob, GameObject parent = null)
        {
            var vobObj = CreateDefaultMesh(vob, parent);

            if (vobObj == null)
            {
                Logger.LogWarning($"{vob.Name} - mesh for MobContainer not found.", LogCat.Vob);
                return null;
            }

            return vobObj;
        }

        [CanBeNull]
        private GameObject CreateSound(Sound vob, GameObject parent)
        {
            var go = GetPrefab(vob, parent);
            go.name = $"{vob.SoundName}";

            // This value is always true when a new game/world is loaded. (Compared with G1 save game.)
            vob.ShowVisual = false;
            vob.IsAllowedToRun = true;

            var source = go.GetComponent<AudioSource>();

            go.GetComponent<SoundHandler>().Init(vob);
            PrepareAudioSource(source, vob, vob.SoundName);

            _vobSoundCullingService.AddCullingEntry(go, vob);

            return go;
        }

        /// <summary>
        /// Creating AudioSource from PxVobSoundDaytimeData is very similar to PxVobSoundData one.
        /// There are only two differences:
        ///     1. This one has two AudioSources
        ///     2. The sources will be toggled during gameplay when start/end time is reached.
        /// </summary>
        [CanBeNull]
        private GameObject CreateSoundDaytime(SoundDaytime vob, GameObject parent)
        {
            var go = GetPrefab(vob, parent);
            go.name = $"{vob.SoundName}-{vob.SoundNameDaytime}";
            go.GetComponent<SoundDaytimeHandler>().Init(vob);

            var sources = go.GetComponents<AudioSource>();

            PrepareAudioSource(sources[0], vob, vob.SoundName);
            PrepareAudioSource(sources[1], vob, vob.SoundNameDaytime);

            _vobSoundCullingService.AddCullingEntry(go, vob);

            return go;
        }

        private void PrepareAudioSource(AudioSource source, Sound soundData, string soundName)
        {
            source.maxDistance = soundData.Radius / 100f; // Gothic's values are in cm, Unity's in m.
            // The VOB's own volume (Gothic's 0...100, Unity's 0...1). The player's sound effects slider works on top of
            // it through the prefab's SoundEffects mixer group (AudioService), also on a loop that plays.
            source.volume = soundData.Volume / 100f;

            // Random sounds shouldn't play initially, but after certain time.
            source.playOnAwake = soundData.InitiallyPlaying && soundData.Mode != SoundMode.Random;
            source.loop = soundData.Mode == SoundMode.Loop;
            source.spatialBlend = soundData.Ambient3d ? 1f : 0f;

            _ = SetClipWhenDecodedAsync(source, soundName).AwaitAndLog();
        }

        /// <summary>
        /// Decoding a sound takes up to ~400 ms (CS_Inextremo in the Old Camp), so it happens on a worker thread and
        /// the clip is set afterwards. A sound that should play already starts then, a random one starts its loop.
        /// </summary>
        private async Task SetClipWhenDecodedAsync(AudioSource source, string soundName)
        {
            var fileName = GetSoundFileName(soundName);
            if (fileName == null)
                return;

            var clip = await _audioService.CreateSfxAudioClipAsync(fileName);

            // Unloaded meanwhile (e.g. world change).
            if (source == null || clip == null)
                return;

            source.clip = clip;
            if (source.playOnAwake && source.isActiveAndEnabled && !source.isPlaying)
                source.Play();

            if (source.TryGetComponent(out SoundHandler soundHandler))
                soundHandler.OnClipLoaded();
            if (source.TryGetComponent(out SoundDaytimeHandler soundDaytimeHandler))
                soundDaytimeHandler.OnClipLoaded();
        }

        public AudioClip GetSoundClip(string soundName)
        {
            var fileName = GetSoundFileName(soundName);
            return fileName == null ? null : _audioService.CreateSfxAudioClip(fileName);
        }

        /// <summary>
        /// The .wav file of a sound (C_SFX_DEF instance or file name). Null for no sound.
        /// </summary>
        [CanBeNull]
        private string GetSoundFileName(string soundName)
        {
            if (soundName.EqualsIgnoreCase(AudioService.NoSoundName))
            {
                //instead of decoding nosound.wav which might be decoded incorrectly, just return null
                return null;
            }

            // Bugfix - Normally the data is to get C_SFX_DEF entries from VM. But sometimes there might be the real .wav file stored.
            if (soundName.EndsWithIgnoreCase(".wav"))
                return soundName;

            var sfxContainer = _vmCacheService.TryGetSfxData(soundName);

            if (sfxContainer == null)
                return null;

            var firstSound = sfxContainer.GetFirstSound();
            if (firstSound == null)
                return null;

            // Instead of decoding nosound.wav which might be decoded incorrectly, just return null.
            if (firstSound.File.EqualsIgnoreCase(AudioService.NoSoundName))
                return null;

            if (sfxContainer.Count > 1)
                Logger.LogWarning(
                    $"Multiple random elements exist for >{firstSound.File}< but only first is selected.",
                    LogCat.Audio);

            return firstSound.File;
        }

        private GameObject CreateZoneMusic(ZoneMusic vob, GameObject parent)
        {
            var go = GetPrefab(vob);
            go.SetParent(parent, true, true);
            go.name = vob.Name;

            go.layer = Constants.IgnoreRaycastLayer;

            var min = vob.BoundingBox.Min.ToUnityVector();
            var max = vob.BoundingBox.Max.ToUnityVector();

            go.transform.position = (min + max) / 2f;
            go.transform.localScale = max - min;

            return go;
        }

        /// <summary>
        /// Basically a free point where NPCs can do something like sitting on a bench etc.
        /// @see for more information: https://ataulien.github.io/Inside-Gothic/objects/spot/
        /// </summary>
        private GameObject CreateSpot(IVirtualObject vob, GameObject parent, bool debugDraw = false)
        {
            // FIXME - change to a Prefab in the future.
            var vobObj = GetPrefab(vob);

            if (debugDraw)
            {
                var rend = vobObj.AddComponent<MeshRenderer>();
                var filter = vobObj.AddComponent<MeshFilter>();
                filter.sharedMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
                rend.sharedMaterial = Constants.DebugMaterial;
            }

            var fpName = vob.Name.IsEmpty() ? "START" : vob.Name;
            vobObj.name = fpName;
            vobObj.SetParent(parent, true, true);

            var freePointData = new FreePoint
            {
                Name = fpName,
                Position = vob.Position.ToUnityVector(),
                Direction = vob.Rotation.ToUnityQuaternion().eulerAngles
            };
            vobObj.GetComponent<VobSpotProperties>().Fp = freePointData;
            _gameStateService.FreePoints.TryAdd(fpName, freePointData);

            return vobObj;
        }

        private GameObject CreateTriggerChangeLevel(TriggerChangeLevel vob, GameObject parent)
        {
            var vobObj = GetPrefab(vob, parent);

            var min = vob.BoundingBox.Min.ToUnityVector();
            var max = vob.BoundingBox.Max.ToUnityVector();
            vobObj.transform.position = (min + max) / 2f;

            vobObj.transform.localScale = max - min;

            var triggerHandler = vobObj.GetComponent<ChangeLevelTriggerHandler>();
            triggerHandler.LevelName = vob.LevelName;
            triggerHandler.StartVob = vob.StartVob;
            return vobObj;
        }

        /// <summary>
        /// Trigger VOBs that react to the player entering/leaving their bounding box (trigger collider of the prefab).
        /// </summary>
        private GameObject CreateTriggerZone(IVirtualObject vob, GameObject parent, string name)
        {
            var go = GetPrefab(vob, parent);
            go.name = name;

            var min = vob.BoundingBox.Min.ToUnityVector();
            var max = vob.BoundingBox.Max.ToUnityVector();
            go.transform.position = (min + max) / 2f;
            // The bounding box is a world-space AABB, but the loader above may be rotated.
            go.transform.rotation = Quaternion.identity;
            go.transform.localScale = Vector3.Max(max - min, Vector3.one * 0.01f);

            return go;
        }

        private GameObject CreateTriggerScript(ITriggerScript vob, GameObject parent)
        {
            var vobObj = GetPrefab(vob, parent);

            var min = vob.BoundingBox.Min.ToUnityVector();
            var max = vob.BoundingBox.Max.ToUnityVector();
            vobObj.transform.position = (min + max) / 2f;
            // The bounding box is a world-space AABB, but the loader above may be rotated.
            vobObj.transform.rotation = Quaternion.identity;

            vobObj.transform.localScale = max - min;

            vobObj.GetComponent<TriggerScriptHandler>().Init(vob);

            return vobObj;
        }

        private GameObject CreateAnimatedVob(Animate vob, GameObject parent = null)
        {
            var go = CreateDefaultMesh(vob, parent);
            var morph = go.GetComponent<VobAnimateMorph>();
            morph.StartAnimation(vob.Visual!.Name);
            return go;
        }

        /// <summary>
        /// Child vobs are created inside their parent's GO without a VobLoader of their own. Their adapters
        /// (VRVobContainer, chest lid physics, door lock picking, VRFocus) call
        /// GetComponentInParent&lt;VobLoader&gt;() and got the PARENT's vob (often an unnamed zCVob) -
        /// InvalidCastExceptions, "No door or container found for ><", doors/chests that don't work (G2 Xardas' tower).
        /// Returns the VOB's own container (found or made), null for VOBs that need none.
        /// </summary>
        [CanBeNull]
        private VobContainer EnsureOwnVobLoader(IVirtualObject vob, GameObject go, [CanBeNull] IVirtualObject parentVob)
        {
            // A child signpost (G2 has one below a zCVob, The Chronicles Of Myrtana ten on movers) needs its own name.
            if (vob is not (IInteractiveObject or IItem) && !vob.Type.IsLookedUpByName() &&
                !_vmCacheService.IsNamedPlainMob(vob))
                return null;

            var loader = go.GetComponentInParent<VobLoader>();
            if (loader != null && loader.Container?.Vob == vob)
                return loader.Container;

            var ownContainer = AddOwnVobLoader(vob, go, parentVob);
            // Movers, triggers and chests are looked up by name (Wld_SendTrigger, chained targets, Mob_HasItems),
            // child VOBs included.
            if (vob.Type.IsLookedUpByName())
                _gameStateService.RegisterNamedVob(ownContainer);
            ChildVobCreated?.Invoke(ownContainer);
            Logger.Log($"[ChildVob] '{vob.Name}' ({vob.Type}) under '{loader?.Container?.Vob?.Name}' got its own " +
                       "VobLoader.", LogCat.Vob);
            return ownContainer;
        }

        private static VobContainer AddOwnVobLoader(IVirtualObject vob, GameObject go,
            [CanBeNull] IVirtualObject parentVob)
        {
            var ownLoader = go.AddComponent<VobLoader>();
            ownLoader.Container = new VobContainer(vob) { Go = go, ParentVob = parentVob };
            ownLoader.IsLoaded = true;
            return ownLoader.Container;
        }

        private GameObject CreateDefaultMesh(IVirtualObject vob, GameObject parent)
        {
            var go = BuildDefaultMesh(vob, parent);
            if (go != null && !vob.ShowVisual)
                HideVisual(go, vob is IInteractiveObject);

            return go;
        }

        /// <summary>
        /// Draws nothing: the renderers stay enabled with forceRenderingOff, so their bounds still work (focus, dig
        /// spots). Colliders are switched off unless keepColliders is set.
        /// showVisual=FALSE (Spacer): like in the engine (OpenGothic ObjVisual::setVisual) the mesh isn't drawn and a
        /// plain vob doesn't collide. Mods place such vobs as interaction anchors on world geometry (DoM: ore piles,
        /// dig spots, campfires) - a mob stays usable: it keeps its colliders (focus, grab, use) and its nodes.
        /// A helper mob (only its slots count) loses its colliders too: the hero can't focus or grab it (the helper
        /// mesh would be an invisible plank on the wall).
        /// </summary>
        private static void HideVisual(GameObject go, bool keepColliders)
        {
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                renderer.forceRenderingOff = true;

            if (keepColliders)
                return;

            foreach (var collider in go.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
        }

        /// <summary>
        /// Slot nodes (ZS_POS0, ...) are where an NPC stands or uses the mob.
        /// </summary>
        private bool HasSlotNodes(ZenKit.IModel mdl, string meshName)
        {
            var nodes = mdl.Hierarchy?.Nodes;
            if (nodes == null)
            {
                // Broken or modded models: no hierarchy, so no slots. Warn once per visual, don't fail the world load.
                if (_loggedNoHierarchyMobs.Add(meshName))
                    Logger.LogWarning($"[VobInitializer] Model {meshName} has no hierarchy - no slot nodes.",
                        LogCat.Vob);
                return false;
            }

            return nodes.Any(node => node?.Name != null
                                     && node.Name.StartsWith("ZS_", StringComparison.OrdinalIgnoreCase));
        }

        private GameObject BuildDefaultMesh(IVirtualObject vob, GameObject parent)
        {
            var go = GetPrefab(vob);
            var meshName = vob.GetVisualName();

            if (meshName.IsNullOrEmpty())
            {
                Logger.LogWarning("VisualName is empty.", LogCat.Vob);
                Object.Destroy(go);
                return null;
            }

            // MDL
            var mdl = _resourceCacheService.TryGetModel(meshName, false);
            if (mdl != null)
            {
                // G2's treasure X marks (TREASURE_ADDON_01) are a color-only mesh without texture. MeshService skips
                // those on purpose (G1's empty harp or WASH_SLOT), but the X needs its mesh to be diggable. Where the
                // world hides it (showVisual=FALSE, Newworld's spots) it isn't drawn, like in the original.
                var isDigSpot = _vmCacheService.IsDigSpot(vob);
                // A mob whose model is only an untextured helper (G1/G2 REPAIR_PLANK: ZM_REP_HIDDEN and the slot
                // ZS_POS0) is invisible in the original, but its slots are where the NPC stands. Without them
                // Wld_IsMobAvailable said no, so Fellan in Khorinis' harbour never hammered at his hut.
                // Only models with slot nodes: G1's empty harp, flute and WASH_SLOT stay skipped on purpose.
                var isHiddenMob = !isDigSpot && vob is IInteractiveObject && !MeshService.HasTexturedMeshes(mdl.Mesh)
                                  && HasSlotNodes(mdl, meshName);
                var isUntextured = isDigSpot || isHiddenMob;
                var ret = _meshService.CreateVob(meshName, mdl, parent: parent, rootGo: go,
                    useTextureArray: !isUntextured, allowUntextured: isUntextured);

                // A few objects are broken and have no meshes. We need to destroy them immediately again.
                if (ret == null)
                    Object.Destroy(go);
                else if (isHiddenMob)
                {
                    HideVisual(ret, keepColliders: false);
                    if (_loggedHelperMobs.Add(meshName))
                        Logger.LogEditor($"[VobInitializer] Hidden helper mob {meshName} built for its slots.",
                            LogCat.Vob);
                }

                return ret;
            }

            // MDH+MDM (without MDL as wrapper)
            var mdh = _resourceCacheService.TryGetModelHierarchy(meshName, false);
            var mdm = _resourceCacheService.TryGetModelMesh(meshName, false);
            if (mdh != null && mdm != null)
            {
                var ret = _meshService.CreateVob(meshName, mdm, mdh, parent: parent, rootGo: go);

                // A few objects are broken and have no meshes. We need to destroy them immediately again.
                if (ret == null)
                {
                    Object.Destroy(go);
                }

                return ret;
            }

            // MMB
            var mmb = _resourceCacheService.TryGetMorphMesh(meshName, false);
            if (mmb != null)
            {
                var ret = _meshService.CreateVob(meshName, mmb, parent: parent, rootGo: go, useTextureArray: true);

                // A few objects are broken and have no meshes. We need to destroy them immediately again.
                if (ret == null)
                {
                    Object.Destroy(go);
                }

                return ret;
            }

            // MRM
            var mrm = _resourceCacheService.TryGetMultiResolutionMesh(meshName, false);
            if (mrm != null)
            {
                // If the object is a dynamic one, it will collide.
                var withCollider = vob.CdDynamic;

                var ret = _meshService.CreateVob(meshName, mrm, withCollider: withCollider, parent: parent, rootGo: go);

                // A few objects are broken and have no meshes. We need to destroy them immediately again.
                if (ret == null)
                {
                    Object.Destroy(go);
                }

                return ret;
            }

            Logger.LogWarning($">{meshName}<'s has no mdl/mdh+mdm/mmb/mrm.", LogCat.Vob);
            return null;
        }

        /// <summary>
        /// The decal builder places locally. Like the other visuals, the VOB's pose is a world pose: a root decal's
        /// lazy loader stands at it already - as a local pose it was applied twice, rotated, and G2's RAKEPLACE decals
        /// with the treasure X below them stood hundreds of meters away (no X to dig). A child is then placed at its
        /// offset to its parent (InitVob).
        /// </summary>
        private GameObject CreateDecal(IVirtualObject vob, GameObject parent)
        {
            var go = _meshService.CreateVobDecal(vob, (VisualDecal)vob.Visual, parent: parent);
            if (go != null)
                go.transform.SetPositionAndRotation(vob.Position.ToUnityVector(), vob.Rotation.ToUnityQuaternion());
            return go;
        }

        /// <summary>
        /// The controller's effect is its particle visual like the engine
        /// (zCPFXControler, OpenGothic PfxController) - pfxName is mostly a Spacer leftover ".PFX". Before, G2's active
        /// teleport platforms (RESURRECTION.pfx) and cauldrons showed nothing ("PFX '.PFX' not found in VM").
        /// </summary>
        private string GetPfxControllerEffect(IParticleEffectController controller)
        {
            if (controller.Visual?.Type == VisualType.ParticleEffect &&
                controller.Visual.Name.NotNullOrEmpty())
                return controller.Visual.Name;
            return controller.EffectName;
        }

        private GameObject CreatePfx(IVirtualObject vob, GameObject parent, bool isRelativeToParent)
        {
            return _meshService.CreateVobPfx(vob, GetPfxPosition(vob, parent, isRelativeToParent),
                vob.Rotation.ToUnityQuaternion(), parent);
        }

        /// <summary>
        /// Particle effects are placed in world space. In a fire tree (oCMobFire vobTree) the VOB position is relative
        /// to the fire's slot - taken as world position, every fire, torch flame and smoke of the world burned at the
        /// world's origin (torches showed no fire at all).
        /// </summary>
        private Vector3 GetPfxPosition(IVirtualObject vob, GameObject parent, bool isRelativeToParent)
        {
            var position = vob.Position.ToUnityVector();
            if (isRelativeToParent && parent != null)
                position += parent.transform.position;
            return position;
        }

        /// <summary>
        /// Some objects are kind of null. We have Position only. this method is to compare with Gothic Spacer and remove if not needed later.
        /// </summary>
        private GameObject CreateDebugObject(IVirtualObject vob, GameObject parent = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"{vob.Name} - Empty DEBUG object. Check with Spacer if buggy.";
            return go;
        }
    }
}

using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.VR.Adapters;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services
{
    /// <summary>
    /// Signposts, shop signs and graves (plain mobs with a focus name, VmCacheService.IsNamedPlainMob) show their name
    /// when a hand hovers them, like the other mobs (Docs/mobs.md, ADR 2026-12-22-vr-signpost-names). They have no VR
    /// prefab: once built (GlobalEventDispatcher.NamedMobBuilt), each gets a hover-only interactable and VRFocus with
    /// the mob prefabs' name canvas. Nothing to grab or use. Off with DeveloperConfig.ShowNamesOnHoveredVOBs (nothing
    /// is added then). Nothing is saved: the world builds them again after a load.
    /// </summary>
    public class VRMobNameService
    {
        private const string _nameCanvasPrefabPath = "Prefabs/UI/NameCanvas";

        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        private bool _isInitialized;
        private bool _isNamesOffLogged;

        /// <summary>
        /// Called once the VR scope is built (ReflexVRSceneInstaller), before a world is loaded.
        /// </summary>
        public void Init()
        {
            if (_isInitialized)
                return;

            _isInitialized = true;
            GlobalEventDispatcher.NamedMobBuilt.AddListener(OnNamedMobBuilt);
        }

        private void OnNamedMobBuilt(VobContainer mob, GameObject mobGo)
        {
            if (!_configService.Dev.ShowNamesOnHoveredVOBs)
            {
                if (!_isNamesOffLogged)
                {
                    _isNamesOffLogged = true;
                    Logger.Log("[VRMobName] ShowNamesOnHoveredVOBs is off - signposts and signs aren't hoverable.",
                        LogCat.VR);
                }
                return;
            }

            var nameCanvas = _resourceCacheService.TryGetPrefabObject(_nameCanvasPrefabPath, "NameCanvas");
            if (nameCanvas == null)
                return;

            if (VRFocus.AddNameOnly(mobGo, nameCanvas) != null)
                Logger.LogEditor($"[VRMobName] '{mob.Props.GetFocusName()}' ({mob.Vob.Visual?.Name}) shows its " +
                                 "name when hovered.", LogCat.VR);
        }
    }
}

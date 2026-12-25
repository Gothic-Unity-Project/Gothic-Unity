using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Inventory;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Vob
{
    public class VRVobContainer : MonoBehaviour
    {
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly VrChestKneelService _chestKneelService;
        [Inject] private readonly VrLootService _vrLootService;
        [Inject] private readonly InventoryTransferService _inventoryTransferService;

        // The crouched hero kneels at the chest in Gothic's pose for its scheme (S_CHESTSMALL_S0, VrHeroKneel).
        private Transform _chestRoot;
        private string _kneelPose;
        private bool _isInitialized;
        private IContainer _container;
        private VrInteractable _lid;

        
        private static Dictionary<string, AudioClip> _containerOpenedClips = new();
        private static Dictionary<string, AudioClip> _containerClosedClips= new();
        
        
        private void Start()
        {
            var vobContainer = GetComponentInParent<VobLoader>().Container;
            var container = vobContainer.VobAs<IContainer>();

            if (container == null)
            {
                if (SceneManager.GetActiveScene().name != Constants.SceneLab)
                {
                    Logger.LogError("oCMobContainer properties not set for GameObject.", LogCat.VR);
                    return;
                }
            }

            PrepareSounds(container);
            var hinge = VrHinges.Find(this);
            VRMobHinge.Follow(hinge, vobContainer);
            SubscribeQuickLoot(container, hinge);

            var scheme = vobContainer.Vob.GetVisualScheme();
            _chestRoot = vobContainer.Go != null ? vobContainer.Go.transform : null;
            _kneelPose = string.IsNullOrEmpty(scheme) ? null : MobStateNames.GetUserLoopName(scheme, "_", 0);
            _isInitialized = true;
            RegisterKneel();
        }

        private void OnDestroy()
        {
            if (_lid != null)
                _lid.Grabbed -= OnLidGrabbed;
        }

        /// <summary>
        /// Quick loot: the lid grabbed with the trigger already held takes the whole content into the hero's inventory
        /// at once. The lid itself is held and opens as usual (the chest is empty then).
        /// </summary>
        private void SubscribeQuickLoot(IContainer container, IVrHinge hinge)
        {
            if (container == null || hinge == null)
                return;

            _container = container;
            _lid = VrInteractable.Find(hinge.Transform);
            if (_lid != null)
                _lid.Grabbed += OnLidGrabbed;
        }

        private void OnLidGrabbed(VrGrabArgs args)
        {
            if (!_vrLootService.IsQuickLootGrab(args))
                return;

            // A locked chest stays locked - the lock is picked or opened with the key first.
            if (_container.IsLocked)
            {
                Logger.Log($"[VrLoot] Quick loot: chest '{_container.Name}' is locked - nothing taken.", LogCat.VR);
                return;
            }

            var slots = GetComponentInParent<VobLoader>()?.GetComponentInChildren<VrChestSlots>(true);
            if (slots != null && slots.IsSpawning)
            {
                Logger.Log($"[VrLoot] Quick loot: chest '{_container.Name}' is still filling its slots - nothing " +
                           "taken.", LogCat.VR);
                return;
            }

            _vrLootService.TakeAll(_inventoryTransferService.GetOwner(_container), transform.position,
                _container.Name);
            if (slots != null)
                slots.RemoveTakenContent();
        }

        private void OnEnable()
        {
            // The first OnEnable runs before Start, which registers then.
            if (_isInitialized)
                RegisterKneel();
        }

        private void OnDisable()
        {
            if (_isInitialized)
                _chestKneelService.Unregister(_chestRoot);
        }

        /// <summary>
        /// Only with a pose: a chest without a visual scheme has none to kneel in.
        /// </summary>
        private void RegisterKneel()
        {
            if (!string.IsNullOrEmpty(_kneelPose))
                _chestKneelService.Register(_chestRoot, _kneelPose);
        }

        /// <summary>
        /// Add opening and closing sound to the container's hinge (lid).
        /// The hinge itself decides when to play them.
        /// </summary>
        private void PrepareSounds(IContainer vobContainer)
        {
            if (vobContainer == null)
            {
                return;
            }

            var mdsName = vobContainer.Visual!.Name;

            // If the sound isn't already loaded and cached: Do it now.
            if (!_containerClosedClips.ContainsKey(mdsName.ToLower()))
            {
                var mds = _resourceCacheService.TryGetModelScript(mdsName, false);

                if (mds == null)
                {
                    Logger.LogError($"ModelScript >{mdsName}< for oCMobContainer not found.", LogCat.VR);
                    return;
                }

                var openSoundEffect = mds.Animations.First(i => i.Name.EqualsIgnoreCase("t_S0_2_S1")).SoundEffects.First().Name;
                var closeSoundEffect = mds.Animations.First(i => i.Name.EqualsIgnoreCase("t_S1_2_S0")).SoundEffects.First().Name;

                _containerOpenedClips.Add(mdsName.ToLower(), _audioService.GetRandomSoundClip(openSoundEffect));
                _containerClosedClips.Add(mdsName.ToLower(), _audioService.GetRandomSoundClip(closeSoundEffect));
            }

            // We leverage the same "door" script for containers (As it's also just an object to be rotated.
            var hinge = VrHinges.Find(this);
            hinge?.SetSounds(_containerOpenedClips[mdsName.ToLower()], _containerClosedClips[mdsName.ToLower()]);
        }
    }
}

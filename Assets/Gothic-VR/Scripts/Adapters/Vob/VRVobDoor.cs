using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Manager;
using Gothic.Core.Services.Caches;
using Gothic.Core;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Vob
{
    public class VRVobDoor : MonoBehaviour
    {
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        
        private static Dictionary<string, AudioClip> _doorOpenedClips = new();
        private static Dictionary<string, AudioClip> _doorClosedClips= new();

        private VobContainer _door;
        private IVrHinge _hinge;

        private void Start()
        {
            _door = GetComponentInParent<VobLoader>().Container;
            _hinge = VrHinges.Find(this);
            PrepareSounds(_door.VobAs<IDoor>());
            VRMobHinge.Follow(_hinge, _door);
            GlobalEventDispatcher.DoorMovedByNpc.AddListener(OnMovedByNpc);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.DoorMovedByNpc.RemoveListener(OnMovedByNpc);
        }

        /// <summary>
        /// An NPC opens (B_MoveMob's AI_UseMob(DOOR, 1)) or shuts this door: the leaf swings like the engine's
        /// T_S0_2_S1.
        /// </summary>
        private void OnMovedByNpc(VobContainer mob, int state)
        {
            if (mob != _door)
                return;
            if (_hinge == null)
            {
                Logger.LogWarningOnce($"VRVobDoor.NoHinge.{_door.Vob.Name}",
                    $"[NpcDoor] Door '{_door.Vob.Name}' has no hinge - an NPC opened it, the leaf doesn't move.",
                    LogCat.VR);
                return;
            }

            _hinge.SwingTo(state > 0);
        }
        
        /// <summary>
        /// Add opening and closing sound to the door's hinge.
        /// The hinge itself decides when to play them.
        /// </summary>
        private void PrepareSounds(IDoor props)
        {
            if (props == null)
            {
                return;
            }

            var mdsName = props.Visual?.Name;

            if (string.IsNullOrEmpty(mdsName))
            {
                return;
            }

            // Check if the sound is already loaded and cached.
            
            // If the sound isn't already loaded and cached: Do it now.
            if (!_doorClosedClips.ContainsKey(mdsName.ToLower()))
            {
                var mds = _resourceCacheService.TryGetModelScript(mdsName);

                if (mds == null)
                {
                    return;
                }

                var openSoundEffect = mds.Animations.First(i => i.Name.EqualsIgnoreCase("t_S0_2_S1")).SoundEffects.First().Name;
                var closeSoundEffect = mds.Animations.First(i => i.Name.EqualsIgnoreCase("t_S1_2_S0")).SoundEffects.First().Name;

                _doorOpenedClips.Add(mdsName.ToLower(), _audioService.GetRandomSoundClip(openSoundEffect));
                _doorClosedClips.Add(mdsName.ToLower(), _audioService.GetRandomSoundClip(closeSoundEffect));
            }

            var hinge = VrHinges.Find(this);
            hinge?.SetSounds(_doorOpenedClips[mdsName.ToLower()], _doorClosedClips[mdsName.ToLower()]);
        }
    }
}

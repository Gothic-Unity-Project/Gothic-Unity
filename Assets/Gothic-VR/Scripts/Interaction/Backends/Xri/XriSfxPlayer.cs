using System;
using System.Collections.Generic;
using Gothic.Core.Manager;
using Gothic.VR.Interaction.Ports;
using UnityEngine;

namespace Gothic.VR.Interaction.Backends.Xri
{
    /// <summary>
    /// Minimal 3D one-shot player via AudioService.PlaySfxAtPoint (fully spatial, default rolloff, the sound effects
    /// mixer group).
    /// HVR's pool used a reference AudioSource from HVRGlobal.prefab; an own pool with the same settings is a later
    /// phase.
    /// </summary>
    public class XriSfxPlayer : IVrSfxPlayer
    {
        private readonly AudioService _audioService;
        private readonly Dictionary<Guid, float> _lastPlayTimes = new();

        public XriSfxPlayer(AudioService audioService)
        {
            _audioService = audioService;
        }

        public void Play(AudioClip clip, Vector3 position)
        {
            if (clip == null)
                return;

            _audioService.PlaySfxAtPoint(clip, position);
        }

        public void PlayWithCooldown(AudioClip clip, Vector3 position, Guid sourceId, float cooldownTime)
        {
            if (_lastPlayTimes.TryGetValue(sourceId, out var lastPlayTime) && Time.time - lastPlayTime < cooldownTime)
                return;

            _lastPlayTimes[sourceId] = Time.time;
            Play(clip, position);
        }
    }
}

using System;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Through the hero's eyes while a script's animation bends his head back or down (VRPlayerService
    /// .IsHeroScriptPose, HeroScriptLookPitch, set by VrHeroDownPose): the tracking space tilts around the head for the
    /// picture. With a level horizon he saw his own headless body from outside. A view that tilts by itself can make
    /// players sick - to be tested in the headset. Part of VrCutsceneView (new().Inject()), which puts the tracking
    /// space back after rendering.
    /// </summary>
    public class VrScriptViewTilt
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;

        // Degrees: less isn't worth moving the tracking space.
        private const float _minPitch = 0.1f;

        /// <summary>
        /// A script's animation moves the hero's body: his view stays with his eyes, cutscene cameras leave it to him.
        /// </summary>
        public bool IsHeroScriptPose => _vrPlayerService.IsHeroScriptPose;

        /// <summary>
        /// Tilts the tracking space for this frame's picture. saveTrackingSpace runs first, only if it tilts.
        /// </summary>
        public void Tilt(IVrRig rig, Action saveTrackingSpace)
        {
            if (!IsHeroScriptPose)
                return;

            var pitch = _vrPlayerService.HeroScriptLookPitch;
            if (Mathf.Abs(pitch) < _minPitch)
                return;

            var head = rig.Camera.transform;
            var right = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(head.forward, Vector3.up)).normalized;
            saveTrackingSpace();
            rig.TrackingSpace.RotateAround(head.position, right, -pitch);
        }
    }
}

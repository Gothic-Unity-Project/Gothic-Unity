using System;
using System.Collections.Generic;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Interaction.Models;
using UnityEngine;

namespace Gothic.VR.Interaction.Ports
{
    /// <summary>
    /// The VR player body: tracked head/controllers, character controller, locomotion and screen fade.
    /// Implemented by XriRig, which lives on the player prefab root.
    /// </summary>
    public interface IVrRig
    {
        /// <summary>
        /// Root of the player. Moved by locomotion and teleports, rotated by thumbstick turning.
        /// </summary>
        Transform Root { get; }

        /// <summary>
        /// Origin of the tracked devices. Controller velocities (IVrInput) are relative to it.
        /// </summary>
        Transform TrackingSpace { get; }

        Transform Head { get; }

        /// <summary>
        /// Tracked controller pose (not the physics hand, which can be blocked by colliders).
        /// </summary>
        Transform LeftHand { get; }

        /// <summary>
        /// Tracked controller pose (not the physics hand, which can be blocked by colliders).
        /// </summary>
        Transform RightHand { get; }

        Camera Camera { get; }
        CharacterController CharacterController { get; }
        float CameraHeight { get; }
        bool IsGrounded { get; }
        bool IsClimbing { get; }

        /// <summary>
        /// The player's own jump runs, from the take-off until the landing (the hero's jump: BS_JUMP, T_STAND_2_JUMP).
        /// Default: false, for backends without jumping.
        /// </summary>
        bool IsJumping => false;

        /// <summary>
        /// How far in m the backend pulls the player down to the ground per frame (slopes, stairs) - a smaller drop is
        /// no fall for the hero (HeroBodySample). Default: 0, for backends without snapping.
        /// </summary>
        float GroundSnapHeight => 0f;

        /// <summary>
        /// A running jump's leap (Gothic's T_RUNL_2_JUMP): the rig moves horizontally at this velocity (m/s) until it
        /// lands, instead of the stick's movement - not on top of it. Vector3.zero ends it; the backend also ends it on
        /// the ground, on a teleport and when a hand grabs a ladder or ledge. Default: not supported, the jump stays as
        /// the stick moves it.
        /// </summary>
        void SetLeapVelocity(Vector3 velocity)
        {
        }

        /// <summary>
        /// The player crouches (crouch button or the head held low). Crouched = sneaking for the scripts.
        /// </summary>
        bool IsCrouching { get; }

        /// <summary>
        /// Extra camera height on top of the tracked one (m). Lowered while the hero lies on the ground, changed to a
        /// monster's eye height while transformed. Save it before changing it and set it back afterwards.
        /// </summary>
        float CameraYOffset { get; set; }

        bool MovementEnabled { get; set; }
        bool TurnEnabled { get; set; }
        bool TeleportEnabled { get; set; }
        bool CanJump { get; set; }
        bool CanCrouch { get; set; }
        bool CanSprint { get; set; }
        float Gravity { get; set; }
        float MaxFallSpeed { get; set; }
        /// <summary>
        /// Walking and sprinting speed (m/s) right now. VRHeroMovement is the only writer.
        /// </summary>
        float MoveSpeed { get; set; }
        float RunSpeed { get; set; }

        /// <summary>
        /// The backend's own walking and sprinting speed (m/s) as configured - setting MoveSpeed/RunSpeed never changes
        /// them. The hero moves at them without an animated VR hero body.
        /// </summary>
        float DefaultMoveSpeed { get; }
        float DefaultRunSpeed { get; }

        float StepOffset { get; set; }

        /// <summary>
        /// Current screen fade. 0 = clear, 1 = black.
        /// </summary>
        float FadeAlpha { get; }

        /// <summary>
        /// Direct (Hand) and distance grabbers of both hands.
        /// </summary>
        IReadOnlyList<IVrGrabber> HandGrabbers { get; }

        /// <summary>
        /// Raised with the new feet position whenever the player is teleported.
        /// </summary>
        event Action<Vector3> Teleported;

        void ApplyComfortSettings(VrSitStand sitStand, VrMoveDirection direction, VrTurnType turn, float snapDegrees,
            float smoothSpeed);

        /// <summary>
        /// Moves the camera up (positive) or down (negative) in m on top of the sit/stand setting. Fine-tuning for
        /// the player, e.g. when the seated height doesn't match.
        /// </summary>
        void SetHeightOffset(float meters);

        void Teleport(Vector3 position, Quaternion rotation);

        /// <summary>
        /// Grabbing and hovering of both hands (direct and distance). Disabled hands are fully opened.
        /// </summary>
        void SetGrabbingEnabled(bool isEnabled);

        /// <summary>
        /// false after SetGrabbingEnabled(false) (e.g. swimming). The block hands open meanwhile.
        /// Default: true, for backends whose hand visuals open by themselves (HVR).
        /// </summary>
        bool IsGrabbingEnabled(VrHandSide side)
        {
            return true;
        }

        /// <summary>
        /// The hand as the player sees it (HVR: the physics hand's model, XRI: the block hand). Unlike LeftHand/RightHand
        /// it stops at walls. Gestures, the favorites ring and spells measure from it. Asked per frame: backends cache
        /// it (XriRig: per side).
        /// </summary>
        Transform GetHandVisual(VrHandSide side);

        /// <summary>
        /// The solid (non-trigger) colliders of a hand - not the triggers it finds grabbables with. The list can be the
        /// backend's cache (XriRig: per side, until the physics hand builds a new body) - read it, don't change it.
        /// </summary>
        IReadOnlyList<Collider> GetHandColliders(VrHandSide side);

        /// <summary>
        /// Range in m of a hand's distance grab (force grab, the far ray). Telekinesis and spell targeting extend it.
        /// </summary>
        float GetDistanceGrabRange(VrHandSide side);

        /// <summary>
        /// Extends (or shortens) a hand's distance grab. ResetDistanceGrabRange goes back to the backend's range.
        /// </summary>
        void SetDistanceGrabRange(VrHandSide side, float range);

        void ResetDistanceGrabRange(VrHandSide side);

        /// <summary>
        /// What the hand's distance grab points at (item, mob, NPC), null if nothing.
        /// </summary>
        VrInteractable GetDistanceHovered(VrHandSide side);

        /// <summary>
        /// The hand's far ray (start and direction) - also while the hand holds something, when the distance grab
        /// hovers nothing far away (spell targeting with the rune hand). false without that hand.
        /// </summary>
        bool TryGetAimRay(VrHandSide side, out Ray ray);

        /// <summary>
        /// Pulls the item the hand's distance grab points at into the hand (telekinesis). false if there is none.
        /// </summary>
        bool TryDistanceGrabHovered(VrHandSide side);

        /// <summary>
        /// Puts the interactable straight into the hand, as if grabbed (the victim's pockets when pickpocketing). The
        /// hand lets go of what it holds. false if the backend couldn't (e.g. not grabbable yet - spawned this frame).
        /// </summary>
        bool TryGrabIntoHand(VrHandSide side, VrInteractable interactable);

        /// <summary>
        /// Fades the screen towards alpha (0 = clear, 1 = black) with speed alpha per second.
        /// </summary>
        void Fade(float alpha, float speed);

        /// <summary>
        /// Camera height above the feet once standing: CameraHeight without a crouch of the backend.
        /// Default: CameraHeight, for backends without crouching (HVR).
        /// </summary>
        float StandingCameraHeight => CameraHeight;

        /// <summary>
        /// Asked by jumps and teleports near ledges (ledge climbing). null: normal jumps and teleports only.
        /// Default: ignored, for backends without (HVR).
        /// </summary>
        void SetLedgeHandler(IVrLedgeHandler handler)
        {
        }

        /// <summary>
        /// Asked first by every jump press (the hero's jump back in a fight). null: normal jumps only.
        /// Default: ignored, for backends without (HVR).
        /// </summary>
        void SetJumpBackHandler(IVrJumpBackHandler handler)
        {
        }

        /// <summary>
        /// Camera height in m above the floor the crouch button lowers the view to when it goes on, null = the rig's
        /// own. From there the real head moves the view up and down (never into the floor), so the camera is only at
        /// this height while the head stays where it was. The VR hero body sets the eye height of its sneak or kneel
        /// pose. Default: not supported.
        /// </summary>
        float? CrouchHeightOverride
        {
            get => null;
            set { }
        }

        /// <summary>
        /// How far in m the crouch button has moved the camera down right now - it moves there and back up smoothly.
        /// Default: 0, for backends without crouching.
        /// </summary>
        float CrouchOffset => 0f;

        /// <summary>
        /// Holds the camera at this height in m above the floor (the hero lying on the ground without the VR hero
        /// body), null ends it. The camera jumps there in the next frame, so it's set behind a fade. Head tracking keeps
        /// working on top. Default: not supported, the camera stays.
        /// </summary>
        void SetEyeHeightOverride(float? meters)
        {
        }

        /// <summary>
        /// The ground straight under the feet (a ray down from the body's center, so stair risers and walls beside it
        /// don't count), within a step below the feet - the world mesh only (Default layer: world and solid VOBs), not
        /// NPCs, items or movables. Asked per frame: backends probe once per frame.
        /// Default: no ground known (no slides).
        /// </summary>
        bool TryGetGround(out Vector3 point, out Vector3 normal)
        {
            point = default;
            normal = Vector3.up;
            return false;
        }

        /// <summary>
        /// The hero slides down a slope with this world velocity (m/s), zero = no slide (HeroSlideService decides). Set
        /// every frame. Meanwhile the backend moves the body with it, removes the player's own movement up the slope,
        /// holds gravity's fall speed and counts the body as grounded (a slide is no fall).
        /// Default: not supported, the body stands on any slope.
        /// </summary>
        Vector3 SlideVelocity
        {
            get => Vector3.zero;
            set { }
        }

        /// <summary>
        /// The ground is too steep to jump from (SLIDE_ANGLE): a press of the jump button does nothing until released.
        /// Set every frame. Default: not supported.
        /// </summary>
        bool IsTakeOffBlocked
        {
            get => false;
            set { }
        }
    }
}

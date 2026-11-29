using Gothic.Core.Const;
using Gothic.Core.Domain.Movement;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Context;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Movement
{
    /// <summary>
    /// The hero's jumps and falls like the engine's: BS_JUMP / BS_FALL while in the air, fall damage at the landing
    /// (always, also without the combat system), lying and getting up after a fall flat. The platform measures (VR:
    /// the rig port, VrHeroJumpFall) and HeroBodyService ticks this every frame, before the slide; the phases come
    /// from HeroAirborneDomain.
    /// Pose and damage are separate rules:
    /// - Pose: S_FALLDN as soon as he falls; a fall deeper than NpcFallDomain.LyingFallHeight (2 m, like NPCs), a jump
    ///   deeper than FALLDOWN_HEIGHT below its take-off (like OpenGothic), falls flat (FallPose: on his face, on
    ///   his back when he went over the edge backwards and his model has the back set) and lands lying - he lies a
    ///   moment and gets up, walking locked meanwhile. This service times it from his animations (HeroLanding
    ///   StandUpStart / StandUpEnd), the platform's body follows those times.
    /// - Damage - one place, once per landing, never per frame: only a lying landing hurts (landing on his feet costs
    ///   nothing, also from high up). It comes from the drop from the highest point of the jump/fall to the landing
    ///   point, NpcFallDomain.GetFallDamage = (drop - FALLDOWN_HEIGHT) * FALLDOWN_DAMAGE - PROT_FALL, at least 0. A
    ///   lying landing from 3 m costs nothing, damage starts above FALLDOWN_HEIGHT (5 m for humans). FightService
    ///   applies it (a deep fall kills, god mode ignores it).
    /// Not tracked (no damage): in water (water level not normal, swimming, diving, no gravity), climbing, teleported
    /// (OnTeleported, or a step no fall can make), transformed, down (dead, unconscious) or busy (sitting, mobs).
    /// Not saved: a loaded game starts on the ground (LoadGameStart / WorldSceneLoaded reset it, the first seconds
    /// after it aren't tracked - VOBs under the spawn point may still be loading).
    /// Owners of the hero's movement body states (BodyStateExtension): BS_JUMP / BS_FALL are this service's,
    /// BS_STAND / BS_WALK / BS_RUN / BS_SNEAK the platform's movement (VR: VRHeroMovement), BS_SWIM / BS_DIVE the
    /// water's (VR: VRSwimDive). Each writes only over the others' movement states, never over lying, sitting, ...
    /// </summary>
    public class HeroFallService
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly ContextInteractionService _contextInteractionService;
        [Inject] private readonly AnimationService _animationService;

        // The hero lies this long (FallPose.Lying) after a fall flat's landing before he gets up (FallPose.StandUp).
        private const float _fallenHoldSeconds = 0.3f;

        // A lying landing without the hero's animations: T_FALL_2_FALLEN + S_FALLEN + T_FALLEN_2_STAND (G1).
        private const float _defaultLyingLandingSeconds = 1.7f;

        // Just after a world load or a loaded game, objects under the spawn point may still be loading (bridges,
        // platforms): a drop through them meanwhile is no fall.
        private const float _settleSeconds = 2f;

        private readonly HeroAirborneDomain _airborne = new();

        private bool _isLandingLocked;
        private float _landingUnlockTime;
        private float _settleEndTime;
        // Why the hero isn't tracked right now (logged once when it changes), None = tracked.
        private HeroFallHold _hold;
        // The body state of a HeroFallHold.BodyState hold - another one logs again.
        private VmGothicEnums.BodyState _holdBodyState;

        /// <summary>
        /// The hero's phase this frame (VR hero body: which jump/fall animation).
        /// </summary>
        public HeroAirPhase Phase => _airborne.Phase;

        /// <summary>
        /// Falling deeper than NpcFallDomain.LyingFallHeight: he falls flat (FallPose.Flight) instead of S_FALLDN
        /// and lands lying. Pose only - no damage until the landing, and only above FALLDOWN_HEIGHT.
        /// </summary>
        public bool IsLyingFall => _airborne.IsLyingFall;

        /// <summary>
        /// The fall flat's animations (IsLyingFall): on his back (FallPose.Back) when he went over the edge backwards
        /// and his model has the back set, else on his face. The landing's pose is HeroLanding.Pose.
        /// </summary>
        public FallPose LyingFallPose { get; private set; } = FallPose.Front;

        /// <summary>
        /// The jump running now was taken at running speed: Gothic's running jump - the platform leaps forward (VR:
        /// VrHeroJumpFall) and plays T_RUNL_2_JUMP, a jump-up otherwise. From the take-off until the landing.
        /// </summary>
        public bool IsRunningJump => _airborne.IsRunningJump;

        /// <summary>
        /// He lies after a fall flat and gets up (walking locked) - no slide meanwhile (HeroSlideService).
        /// </summary>
        public bool IsLyingAfterFall => _isLandingLocked;

        /// <summary>
        /// The hero's horizontal movement (m/s) at the take-off of the jump running now - IsRunningJump is decided
        /// from it, the platform's leap goes in its direction. Zero on the ground.
        /// </summary>
        public Vector3 TakeOffVelocity => _airborne.TakeOffVelocity;

        public HeroFallService()
        {
            GlobalEventDispatcher.LoadGameStart.AddListener(ResetAll);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(ResetAll);
            // The landing's lock is timed by Tick, which only the platform's frames call - a dead hero doesn't get up.
            GlobalEventDispatcher.HeroDied.AddListener(_ => Unlock());
        }

        /// <summary>
        /// One frame's measurement of the player's body - every frame, also on the ground. Only HeroBodyService
        /// calls it (it decides the order with the slide). Returns what this frame changed, handled already (None
        /// while not tracked) - HeroBodyService hands it on to the platform (VR: JumpStarted starts the running
        /// jump's leap).
        /// </summary>
        internal HeroAirEvent Tick(in HeroBodySample sample)
        {
            UpdateLandingLock();

            var hero = _npcService.GetHeroContainer();
            if (hero?.Props == null)
                return HeroAirEvent.None;

            var hold = Time.time < _settleEndTime ? HeroFallHold.WorldLoading : GetHold(hero, sample);
            if (hold != HeroFallHold.None)
            {
                Hold(hero, sample.FeetPosition, hold);
                return HeroAirEvent.None;
            }
            _hold = HeroFallHold.None;

            var safeHeight = NpcFallDomain.GetSafeFallHeight(_gameStateService.GuildValues, hero);
            var airEvent = _airborne.Tick(sample, safeHeight, out var landing);
            switch (airEvent)
            {
                case HeroAirEvent.JumpStarted:
                    SetAirBodyState(hero, VmGothicEnums.BodyState.BsJump);
                    Logger.Log($"[HeroFall] {(_airborne.IsRunningJump ? "Running jump" : "Jump")} from " +
                               $"{_airborne.TakeOffY:F2} (running from {sample.RunSpeed:F2} m/s)", LogCat.Npc);
                    break;
                case HeroAirEvent.FallStarted:
                    SetAirBodyState(hero, VmGothicEnums.BodyState.BsFall);
                    Logger.Log($"[HeroFall] Falls from {_airborne.PeakY:F2} (FALLDOWN_HEIGHT {safeHeight:F1} m - " +
                               "no damage within it)", LogCat.Npc);
                    break;
                case HeroAirEvent.LyingFallStarted:
                    var isBackwards = IsBackFall(hero, _airborne.IsBackwards);
                    LyingFallPose = FallPose.Get(isBackwards);
                    Logger.Log($"[HeroFall] More than {_airborne.LyingDepth:F1} m below " +
                               $"{_airborne.LyingReferenceY:F2} (jump take-off or fall start) - falls flat " +
                               $"({(isBackwards ? "on his back" : "on his face")}), lands lying; damage only above " +
                               $"FALLDOWN_HEIGHT {safeHeight:F1} m, at the landing", LogCat.Npc);
                    break;
                case HeroAirEvent.Landed:
                    EndAirBodyState(hero);
                    Land(hero, landing, safeHeight, sample.FeetY);
                    break;
                case HeroAirEvent.TeleportDetected:
                    EndAirBodyState(hero);
                    Logger.Log($"[HeroFall] Moved too far in one frame (to {sample.FeetY:F2}) - a teleport, the " +
                               "fall is ignored", LogCat.Npc);
                    break;
            }
            return airEvent;
        }

        /// <summary>
        /// The player was teleported (thumbstick, Marvin, AI_Teleport, spawn, loading, ledge/ladder exits): whatever
        /// fall ran is dropped, a new one starts at the target. A lying landing's lock ends - he arrives standing.
        /// </summary>
        internal void OnTeleported(Vector3 feetPosition)
        {
            Unlock();
            var hero = _npcService.GetHeroContainer();
            if (hero?.Props != null)
                Hold(hero, feetPosition, HeroFallHold.Teleported);
            else
                _airborne.Hold(feetPosition);
        }

        /// <summary>
        /// Why the hero isn't tracked now, None if he is. A drawn weapon or a VR melee fight keeps him tracked: like
        /// Gothic the hero stays BS_STAND / BS_WALK / BS_RUN / BS_SNEAK then (no BS_FIGHT is set for him).
        /// </summary>
        private static HeroFallHold GetHold(NpcContainer hero, in HeroBodySample sample)
        {
            if (sample.IsClimbing)
                return HeroFallHold.Climbing;
            if (sample.IsTransformed)
                return HeroFallHold.Transformed;
            if (sample.Gravity <= 0f)
                return HeroFallHold.NoGravity;

            var ai = hero.Vob?.AiHuman;
            if (ai != null && ai.WaterLevel != (int)ZenGineConst.WaterLevel.Normal)
                return HeroFallHold.InWater;

            var bodyState = hero.Props.BodyState;
            return bodyState.IsLocomotion() || bodyState.IsAirborne() ? HeroFallHold.None : HeroFallHold.BodyState;
        }

        /// <summary>
        /// Not tracked: a running jump or fall ends without a landing. Logged once when the reason changes (strings are
        /// only built then).
        /// </summary>
        private void Hold(NpcContainer hero, Vector3 feet, HeroFallHold hold)
        {
            var bodyState = hero.Props.BodyState;
            var isChanged = hold != _hold || (hold == HeroFallHold.BodyState && bodyState != _holdBodyState);
            var feetY = feet.y;
            if (_airborne.Phase != HeroAirPhase.Grounded)
                Logger.Log($"[HeroFall] {_airborne.Phase} ended without a landing ({Describe(hold, bodyState)}) at " +
                           $"{feetY:F2}, {_airborne.PeakY - feetY:F2} m below the top - no fall damage", LogCat.Npc);
            else if (isChanged)
                Logger.Log($"[HeroFall] Not tracked: {Describe(hold, bodyState)}", LogCat.Npc);
            _hold = hold;
            _holdBodyState = bodyState;

            _airborne.Hold(feet);
            EndAirBodyState(hero);
        }

        private static string Describe(HeroFallHold hold, VmGothicEnums.BodyState bodyState)
        {
            return hold switch
            {
                HeroFallHold.WorldLoading => "world just loaded",
                HeroFallHold.Climbing => "climbing",
                HeroFallHold.Transformed => "transformed (the transformation falls itself)",
                HeroFallHold.NoGravity => "no gravity (swimming, diving)",
                HeroFallHold.InWater => "in water",
                HeroFallHold.BodyState => $"body state {bodyState}",
                HeroFallHold.Teleported => "teleported",
                _ => hold.ToString()
            };
        }

        /// <summary>
        /// The landing, once: damage from the measured drop (lying landings only), the lying landing's times and lock,
        /// the event for the platform's body.
        /// </summary>
        private void Land(NpcContainer hero, HeroLanding landing, float safeHeight, float feetY)
        {
            if (landing.IsLying)
                landing = TimeLyingLanding(hero, landing);

            // Only a lying landing hurts (author's choice): landing on his feet costs nothing, also from high up -
            // without the fall on his face the damage looked like a twisted ankle.
            var damage = landing.IsLying
                ? NpcFallDomain.GetFallDamage(_gameStateService.GuildValues, hero, landing.Height)
                : 0;
            var kind = landing.IsLying
                ? landing.IsBackwards ? "lying landing on his back" : "lying landing on his face"
                : landing.IsJump ? "jump" : "fall";
            Logger.Log($"[HeroFall] Landed ({kind}) at {feetY:F2} after {landing.Height:F2} m, FALLDOWN_HEIGHT " +
                       $"{safeHeight:F1} m, damage {damage}", LogCat.Npc);

            // Before the damage: a deadly fall's HeroDied comes after it, the VR body knows it lands lying.
            GlobalEventDispatcher.HeroLanded.Invoke(landing);
            if (landing.IsLying)
                LockForLyingLanding(landing);

            if (damage > 0)
                GlobalEventDispatcher.FallDamage.Invoke(hero, damage);
        }

        /// <summary>
        /// The lying landing's pose and timeline, the one for the lock and the platform's body: the pose's landing,
        /// lying for _fallenHoldSeconds, standing up - as long as the hero's animations take.
        /// </summary>
        private HeroLanding TimeLyingLanding(NpcContainer hero, HeroLanding landing)
        {
            var isBackwards = IsBackFall(hero, landing.IsBackwards);
            var pose = FallPose.Get(isBackwards);
            var standUpStart = GetAnimationSeconds(hero, pose.Landing) + _fallenHoldSeconds;
            var standUpEnd = standUpStart + GetAnimationSeconds(hero, pose.StandUp);
            if (standUpEnd <= _fallenHoldSeconds)
            {
                standUpStart = _defaultLyingLandingSeconds;
                standUpEnd = _defaultLyingLandingSeconds;
            }
            return new HeroLanding(landing.Height, landing.IsJump, true, isBackwards, standUpStart, standUpEnd);
        }

        /// <summary>
        /// He lies and gets up: no walking or teleporting until then (turning and the hands stay free).
        /// </summary>
        private void LockForLyingLanding(HeroLanding landing)
        {
            _contextInteractionService.LockPlayer(PlayerLocks.FallLanding, PlayerControls.Walking);
            _isLandingLocked = true;
            _landingUnlockTime = Time.time + landing.StandUpEnd;
            Logger.Log($"[HeroFall] Lying landing ({landing.Pose.Landing}) - gets up after " +
                       $"{landing.StandUpStart:F2} s, movement locked for {landing.StandUpEnd:F2} s", LogCat.Npc);
        }

        /// <summary>
        /// On his back only when he went over the edge backwards and his model has the back set - else on his face.
        /// </summary>
        private bool IsBackFall(NpcContainer hero, bool isBackwards)
        {
            if (!isBackwards || HasPose(hero, FallPose.Back))
                return isBackwards;
            Logger.Log("[HeroFall] No back fall animations - falls on his face", LogCat.Npc);
            return false;
        }

        /// <summary>
        /// The hero's model can fall flat in this pose, land in it and get up from it (lying itself may be missing -
        /// then he holds the landing's last frame).
        /// </summary>
        private bool HasPose(NpcContainer hero, FallPose pose)
        {
            return GetAnimationSeconds(hero, pose.Flight) > 0f && GetAnimationSeconds(hero, pose.Landing) > 0f &&
                   GetAnimationSeconds(hero, pose.StandUp) > 0f;
        }

        private float GetAnimationSeconds(NpcContainer hero, string animationName)
        {
            return _animationService.GetTrack(animationName, hero.Props.MdsNameBase, hero.Props.MdsNameOverlay)
                ?.Duration ?? 0f;
        }

        private void UpdateLandingLock()
        {
            if (!_isLandingLocked || Time.time < _landingUnlockTime)
                return;
            Unlock();
        }

        private void Unlock()
        {
            if (!_isLandingLocked)
                return;
            _isLandingLocked = false;
            _contextInteractionService.UnlockPlayer(PlayerLocks.FallLanding);
            Logger.Log("[HeroFall] Lying landing over - movement unlocked", LogCat.Npc);
        }

        /// <summary>
        /// BS_JUMP / BS_FALL only over the hero's own moving states - swimming, lying, sitting stay.
        /// </summary>
        private static void SetAirBodyState(NpcContainer hero, VmGothicEnums.BodyState bodyState)
        {
            if (hero.Props.BodyState.IsLocomotion() || hero.Props.BodyState.IsAirborne())
                hero.Props.BodyState = bodyState;
        }

        /// <summary>
        /// Back on his feet: BS_STAND, the platform's movement (VR: VRHeroMovement) makes it walk/run again.
        /// </summary>
        private static void EndAirBodyState(NpcContainer hero)
        {
            if (hero.Props.BodyState.IsAirborne())
                hero.Props.BodyState = VmGothicEnums.BodyState.BsStand;
        }

        private void ResetAll()
        {
            _airborne.Reset();
            _hold = HeroFallHold.None;
            _settleEndTime = Time.time + _settleSeconds;
            Unlock();
        }
    }
}

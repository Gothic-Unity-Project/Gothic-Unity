using Gothic.Core.Const;
using Gothic.Core.Domain.Movement;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Context;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Movement
{
    /// <summary>
    /// The hero's jumps and falls like the engine's: BS_JUMP / BS_FALL while in the air, fall damage at the landing
    /// (DeveloperConfig.EnableHeroFallDamage), lying and getting up after a deep fall. The platform measures (VR: the
    /// rig port, VrHeroJumpFall) and calls Tick every frame; the phases come from HeroAirborneDomain.
    /// Damage rule - one place, once per landing, never per frame and never from the fall animation: the drop from the
    /// highest point of the jump/fall to the landing point, NpcFallDomain.GetFallDamage = (drop - FALLDOWN_HEIGHT) *
    /// FALLDOWN_DAMAGE - PROT_FALL, at least 0. S_FALLDN starts early and S_FALL past FALLDOWN_HEIGHT is only visual: a
    /// fall landing within FALLDOWN_HEIGHT (5 m for humans) costs nothing. FightService applies it (a deep fall kills,
    /// god mode ignores it).
    /// Not tracked (no damage): in water (water level not normal, swimming, diving, no gravity), climbing, teleported
    /// (OnTeleported, or a step no fall can make), transformed, down (dead, unconscious) or busy (sitting, mobs).
    /// Not saved: a loaded game starts on the ground (LoadGameStart / WorldSceneLoaded reset it, the first seconds
    /// after it aren't tracked - VOBs under the spawn point may still be loading).
    /// </summary>
    public class HeroFallService
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly ContextInteractionService _contextInteractionService;
        [Inject] private readonly AnimationService _animationService;

        /// <summary>
        /// The hero lies this long in S_FALLEN after a deep fall (T_FALL_2_FALLEN) before he gets up (T_FALLEN_2_STAND).
        /// </summary>
        public const float FallenHoldSeconds = 0.3f;

        public const string DeepLandingAnimation = "T_FALL_2_FALLEN";
        public const string FallenAnimation = "S_FALLEN";
        public const string StandUpAnimation = "T_FALLEN_2_STAND";

        // Lock after a deep landing without the hero's animations: T_FALL_2_FALLEN + S_FALLEN + T_FALLEN_2_STAND (G1).
        private const float _defaultDeepLandingSeconds = 1.7f;

        private readonly HeroAirborneDomain _airborne = new();

        private bool _isLandingLocked;
        private float _landingUnlockTime;
        // Why the hero isn't tracked right now (logged when it changes mid-air), null = tracked.
        private string _holdReason;

        // Just after a world load or a loaded game, objects under the spawn point may still be loading (bridges,
        // platforms): a drop through them meanwhile is no fall.
        private const float _settleSeconds = 2f;
        private float _settleEndTime;

        /// <summary>
        /// The hero's phase this frame (VR hero body: which jump/fall animation).
        /// </summary>
        public HeroAirPhase Phase => _airborne.Phase;

        /// <summary>
        /// Falling deeper than FALLDOWN_HEIGHT: S_FALL instead of S_FALLDN. Visual only - no damage until the landing.
        /// </summary>
        public bool IsDeepFall => _airborne.IsDeepFall;

        /// <summary>
        /// Counts the landings - a new value: LastLanding just happened (the VR hero body picks the landing animation).
        /// </summary>
        public int LandingCount { get; private set; }

        public HeroLanding LastLanding { get; private set; }

        public HeroFallService()
        {
            GlobalEventDispatcher.LoadGameStart.AddListener(ResetAll);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(ResetAll);
        }

        /// <summary>
        /// One frame's measurement of the player's body. Called every frame by the platform, also on the ground.
        /// </summary>
        public void Tick(in HeroFallSample sample)
        {
            UpdateLandingLock();

            var hero = _npcService.GetHeroContainer();
            if (hero?.Props == null)
                return;

            var holdReason = Time.time < _settleEndTime ? "world just loaded" : GetHoldReason(hero, sample);
            if (holdReason != null)
            {
                Hold(hero, sample.FeetY, holdReason);
                return;
            }
            _holdReason = null;

            var safeHeight = NpcFallDomain.GetSafeFallHeight(_gameStateService.GuildValues, hero);
            switch (_airborne.Tick(sample, safeHeight, out var landing))
            {
                case HeroAirEvent.JumpStarted:
                    SetAirBodyState(hero, VmGothicEnums.BodyState.BsJump);
                    Logger.Log($"[HeroFall] Jump from {_airborne.TakeOffY:F2}", LogCat.Npc);
                    break;
                case HeroAirEvent.FallStarted:
                    SetAirBodyState(hero, VmGothicEnums.BodyState.BsFall);
                    Logger.Log($"[HeroFall] Falls from {_airborne.PeakY:F2} (FALLDOWN_HEIGHT {safeHeight:F1} m - " +
                               "no damage within it)", LogCat.Npc);
                    break;
                case HeroAirEvent.DeepFallStarted:
                    Logger.Log($"[HeroFall] Deeper than FALLDOWN_HEIGHT {safeHeight:F1} m - S_FALL, the damage " +
                               "follows at the landing", LogCat.Npc);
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
        }

        /// <summary>
        /// The player was teleported (thumbstick, Marvin, AI_Teleport, spawn, loading, ledge/ladder exits): whatever
        /// fall ran is dropped, a new one starts at the target.
        /// </summary>
        public void OnTeleported(float feetY)
        {
            var hero = _npcService.GetHeroContainer();
            if (hero?.Props != null)
                Hold(hero, feetY, "teleported");
            else
                _airborne.Hold(feetY);
        }

        /// <summary>
        /// Why the hero isn't tracked now, null if he is.
        /// </summary>
        private static string GetHoldReason(NpcContainer hero, in HeroFallSample sample)
        {
            if (sample.IsClimbing)
                return "climbing";
            if (sample.IsTransformed)
                return "transformed (the transformation falls itself)";
            if (sample.Gravity <= 0f)
                return "no gravity (swimming, diving)";

            var ai = hero.Vob?.AiHuman;
            if (ai != null && ai.WaterLevel != (int)ZenGineConst.WaterLevel.Normal)
                return "in water";

            return hero.Props.BodyState is VmGothicEnums.BodyState.BsStand or VmGothicEnums.BodyState.BsWalk
                or VmGothicEnums.BodyState.BsRun or VmGothicEnums.BodyState.BsSneak or VmGothicEnums.BodyState.BsJump
                or VmGothicEnums.BodyState.BsFall
                ? null
                : $"body state {hero.Props.BodyState}";
        }

        private void Hold(NpcContainer hero, float feetY, string reason)
        {
            if (_airborne.Phase != HeroAirPhase.Grounded)
                Logger.Log($"[HeroFall] {_airborne.Phase} ended without a landing ({reason}) at {feetY:F2}, " +
                           $"{_airborne.PeakY - feetY:F2} m below the top - no fall damage", LogCat.Npc);
            else if (reason != _holdReason)
                Logger.LogEditor($"[HeroFall] Not tracked: {reason}", LogCat.Npc);
            _holdReason = reason;

            _airborne.Hold(feetY);
            EndAirBodyState(hero);
        }

        /// <summary>
        /// The landing, once: damage from the measured drop, the deep landing's lock, the event for the VR body.
        /// </summary>
        private void Land(NpcContainer hero, HeroLanding landing, float safeHeight, float feetY)
        {
            LandingCount++;
            LastLanding = landing;

            var isDamageOn = _configService.Dev.EnableHeroFallDamage;
            var damage = NpcFallDomain.GetFallDamage(_gameStateService.GuildValues, hero, landing.Height);
            var kind = landing.IsJump ? "jump" : landing.IsDeep ? "deep fall" : "fall";
            Logger.Log($"[HeroFall] Landed ({kind}) at {feetY:F2} after {landing.Height:F2} m, FALLDOWN_HEIGHT " +
                       $"{safeHeight:F1} m, damage {damage}" +
                       (isDamageOn ? "" : " - not applied (DeveloperConfig.EnableHeroFallDamage off)"), LogCat.Npc);

            // Before the damage: a deadly fall's HeroDied comes after it, the VR body knows it lands lying.
            GlobalEventDispatcher.HeroLanded.Invoke(landing.Height, landing.IsDeep);
            if (landing.IsDeep)
                LockForDeepLanding(hero);

            if (isDamageOn && damage > 0)
                GlobalEventDispatcher.FallDamage.Invoke(hero, damage);
        }

        /// <summary>
        /// He lies and gets up: no walking or teleporting until then (turning and the hands stay free).
        /// </summary>
        private void LockForDeepLanding(NpcContainer hero)
        {
            var seconds = GetAnimationSeconds(hero, DeepLandingAnimation) + FallenHoldSeconds +
                          GetAnimationSeconds(hero, StandUpAnimation);
            if (seconds <= FallenHoldSeconds)
                seconds = _defaultDeepLandingSeconds;

            _contextInteractionService.LockPlayer(PlayerLocks.FallLanding, PlayerControls.Walking);
            _isLandingLocked = true;
            _landingUnlockTime = Time.time + seconds;
            Logger.Log($"[HeroFall] Deep landing - movement locked for {seconds:F2} s", LogCat.Npc);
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
        }

        /// <summary>
        /// BS_JUMP / BS_FALL only over the hero's own moving states - swimming, lying, sitting stay.
        /// </summary>
        private static void SetAirBodyState(NpcContainer hero, VmGothicEnums.BodyState bodyState)
        {
            if (hero.Props.BodyState is VmGothicEnums.BodyState.BsStand or VmGothicEnums.BodyState.BsWalk
                or VmGothicEnums.BodyState.BsRun or VmGothicEnums.BodyState.BsSneak or VmGothicEnums.BodyState.BsJump
                or VmGothicEnums.BodyState.BsFall)
                hero.Props.BodyState = bodyState;
        }

        /// <summary>
        /// Back on his feet: BS_STAND, the platform's movement (VR: VRHeroMovement) makes it walk/run again.
        /// </summary>
        private static void EndAirBodyState(NpcContainer hero)
        {
            if (hero.Props.BodyState is VmGothicEnums.BodyState.BsJump or VmGothicEnums.BodyState.BsFall)
                hero.Props.BodyState = VmGothicEnums.BodyState.BsStand;
        }

        private void ResetAll()
        {
            _airborne.Reset();
            _holdReason = null;
            _settleEndTime = Time.time + _settleSeconds;
            Unlock();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Animations;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Npc;
using JetBrains.Annotations;
using Reflex.Attributes;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Vobs
{
    /// <summary>
    /// Like the engine's oCMobInter (OpenGothic Interactive::setState), a mob plays its own state animations while an
    /// NPC or the hero changes its state: the anvil rings and sparks, the forge roars, the grindstone turns, a lever
    /// swings. They live in the mob's own model script (BSANVIL_OC.MDS: T_S0_2_S1, S_S1, T_S1_2_S0), not in the
    /// user's. This service looks the tracks up and decides; the MobAnimator adapter on the mob plays them.
    /// Docs/mobs.md.
    /// </summary>
    public class MobAnimationService
    {
        [Inject] private readonly AnimationService _animationService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly FrameSkipperService _frameSkipperService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly IMobAnimatorFactory _mobAnimatorFactory;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly VobService _vobService;


        // Model scripts (visual names, any casing) whose tracks are looked up already.
        private readonly HashSet<string> _warmedModels = new(StringComparer.OrdinalIgnoreCase);
        // One-shot logs: a model without a hierarchy, an animation a model doesn't have.
        private readonly HashSet<string> _loggedMissingSkeletons = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _loggedMissingTracks = new(StringComparer.OrdinalIgnoreCase);

        // The mob the hero uses while his mob dialog is open (the smithy), see StartHeroUse.
        private VobContainer _heroMob;
        private NpcContainer _hero;


        public void Init()
        {
            GlobalEventDispatcher.MobDialogEnded.AddListener(StopHeroUse);
            GlobalEventDispatcher.LoadGameStart.AddListener(ForgetHeroUse);
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(ForgetHeroUse);
        }

        /// <summary>
        /// The mob plays state animations of its own: an oCMobInter family member with an .MDS visual. Not doors,
        /// chests and beds (the VR hand moves them, IsHingeMob/IsBed) and no fireplaces (FireService burns them).
        /// Mobs with a plain mesh (Fellan's REPAIR_PLANK.MDL) have no animation file.
        /// </summary>
        public bool IsAnimated([CanBeNull] VobContainer mob)
        {
            var vob = mob?.Vob;
            if (vob is not IInteractiveObject || vob is IFire || vob.IsHingeMob() || vob.IsBed())
                return false;

            return vob.HasModelScriptVisual();
        }

        /// <summary>
        /// The mob's state changed (from -> to, -1 = not used). With a user (an NPC at the mob, the hero at his smithy)
        /// the transition plays, then the state's loop while the user stays; -1 ends the user's usage (Stop). Without
        /// a user (the hero pulled a lever) only the transition plays and the mob rests in its last pose.
        /// A second user of a mob already in the state (or higher) just joins it - the mob goes on for the others.
        /// A door swings on the platform's hinge instead (DoorMovedByNpc).
        /// Who uses the mob isn't kept here: it's the NPCs' CurrentInteractable and state (HasOtherUser).
        /// </summary>
        public void OnStateChanged([CanBeNull] VobContainer mob, [CanBeNull] NpcContainer user, int from, int to)
        {
            // A door is the platform's hinge: it swings into the state (an NPC opening it). Leaving it (-1) doesn't
            // move it - the door stays open. A chest lid doesn't follow an NPC yet (IsAnimated: no).
            if (mob != null && mob.Vob.IsDoor())
            {
                if (to >= 0 && to != from)
                    GlobalEventDispatcher.DoorMovedByNpc.Invoke(mob, to);
                return;
            }

            if (!IsAnimated(mob))
                return;

            if (to < 0)
            {
                StopIfLastUser(mob, user);
                return;
            }

            var animator = _mobAnimatorFactory.TryGet(mob);
            if (user != null && animator != null && to <= animator.State && HasOtherUser(mob, user))
                return;

            var visualName = mob.Vob.Visual.Name;
            var skeleton = GetSkeleton(visualName);
            if (skeleton == null)
                return;

            var transition = GetTrack(visualName, MobStateNames.GetTransitionName(from, to));
            var loop = user != null ? GetTrack(visualName, MobStateNames.GetLoopName(to)) : null;
            if (transition == null && loop == null)
                return;

            animator ??= _mobAnimatorFactory.GetOrCreate(mob, skeleton);
            if (animator == null)
                return;

            animator.Play(to, transition, loop);
            Logger.LogEditor($"[MobAnimation] {mob.Vob.Name} ({visualName}): {MobStateNames.GetStateName(from)} -> " +
                             $"{MobStateNames.GetStateName(to)} by {user?.Instance?.GetName(NpcNameSlot.Slot0) ?? "nobody"}",
                LogCat.Vob);
        }

        /// <summary>
        /// The mob animates itself when the hero uses it (a pillar that falls over): it plays state animations of its
        /// own, at least T_S0_2_S1. MobInteractionService decides when such a mob is used this way.
        /// </summary>
        public bool HasOwnUseAnimation([CanBeNull] VobContainer mob)
        {
            if (!IsAnimated(mob))
                return false;

            var visualName = mob.Vob.Visual.Name;
            return GetSkeleton(visualName) != null && GetTrack(visualName, MobStateNames.GetTransitionName(0, 1)) != null;
        }

        /// <summary>
        /// The mob's own transition plays (a pillar falling, a lever swinging): the engine takes no new use meanwhile.
        /// </summary>
        public bool IsInTransition([CanBeNull] VobContainer mob)
        {
            return _mobAnimatorFactory.TryGet(mob)?.IsInTransition ?? false;
        }

        /// <summary>
        /// The hero used a self-animating mob (MobHeroUseDomain): the transition from -> to plays and the mob rests
        /// there; isComingBack plays the way back right after it (there and back). Without the transition the mob
        /// shows the pose of the state it ends in at once.
        /// </summary>
        public void PlayHeroUse([CanBeNull] VobContainer mob, int from, int to, bool isComingBack)
        {
            if (!IsAnimated(mob))
                return;

            var visualName = mob.Vob.Visual.Name;
            var skeleton = GetSkeleton(visualName);
            var animator = skeleton != null ? _mobAnimatorFactory.GetOrCreate(mob, skeleton) : null;
            if (animator == null)
                return;

            var transition = GetTrack(visualName, MobStateNames.GetTransitionName(from, to));
            if (transition == null)
            {
                var restState = isComingBack ? from : to;
                animator.ShowPose(restState, GetStatePoseTrack(visualName, restState));
                return;
            }

            animator.Play(to, transition, null);
            if (isComingBack)
                animator.PlayBackAndStop(GetTrack(visualName, MobStateNames.GetTransitionName(to, from)));

            Logger.Log($"[MobAnimation] {mob.Vob.Name} ({visualName}): the hero's use plays {MobStateNames.GetStateName(from)} -> " +
                       $"{MobStateNames.GetStateName(to)}{(isComingBack ? " and back" : string.Empty)}.", LogCat.Vob);
        }

        /// <summary>
        /// A mob is built (VobInitializerDomain) in a used state - a loaded game (MobStatesSaveSection) or a revisited
        /// world: it shows that state's pose at once, no sound. A pillar pushed over lies as a bridge, a lever stays
        /// down. Mobs at rest have their rest pose already.
        /// </summary>
        public void ShowStatePose([CanBeNull] VobContainer mob)
        {
            if (mob == null || mob.MobState <= 0 || !IsAnimated(mob))
                return;

            var visualName = mob.Vob.Visual.Name;
            var skeleton = GetSkeleton(visualName);
            var poseTrack = skeleton != null ? GetStatePoseTrack(visualName, mob.MobState) : null;
            if (poseTrack == null)
                return;

            var animator = _mobAnimatorFactory.GetOrCreate(mob, skeleton);
            if (animator == null)
                return;

            animator.ShowPose(mob.MobState, poseTrack);
            Logger.Log($"[MobAnimation] {mob.Vob.Name} ({visualName}) built in {MobStateNames.GetStateName(mob.MobState)} - " +
                       "shown in its pose.", LogCat.Vob);
        }

        /// <summary>
        /// The track whose last frame is the state's pose: its loop S_S[n], else the transition that ends in it.
        /// </summary>
        [CanBeNull]
        private AnimationTrack GetStatePoseTrack(string visualName, int state)
        {
            return GetTrack(visualName, MobStateNames.GetLoopName(state)) ??
                   GetTrack(visualName, MobStateNames.GetTransitionName(state - 1, state)) ??
                   GetTrack(visualName, MobStateNames.GetTransitionName(state + 1, state));
        }

        /// <summary>
        /// The NPC's usage of the mob ends (NpcService.ReleaseMob, before it clears the NPC's mob and state). The last
        /// user stops the mob's animation. An NPC that only walked there (state -1) never started it - a lever the
        /// hero switched stays. After AI_UseMob(-1) the state is -1 already: its S0 -> Stand stopped it before.
        /// </summary>
        public void Stop([CanBeNull] VobContainer mob, [CanBeNull] NpcContainer user)
        {
            if (user == null || !user.IsUsingMob())
                return;

            StopIfLastUser(mob, user);
        }

        /// <summary>
        /// The user leaves the mob. Without another one the mob stops: a running transition ends, the transition back
        /// plays (T_S1_2_S0, a lever swings back), then the mob rests.
        /// </summary>
        private void StopIfLastUser([CanBeNull] VobContainer mob, [CanBeNull] NpcContainer user)
        {
            if (mob == null || user == null)
                return;

            var animator = _mobAnimatorFactory.TryGet(mob);
            if (animator == null || HasOtherUser(mob, user))
                return;

            var state = animator.State;
            var back = state > 0 ? GetTrack(mob.Vob.Visual.Name, MobStateNames.GetTransitionName(state, state - 1)) : null;
            animator.PlayBackAndStop(back);
            Logger.LogEditor($"[MobAnimation] {mob.Vob.Name}: last user left - stopping from {MobStateNames.GetStateName(state)}.",
                LogCat.Vob);
        }

        /// <summary>
        /// The hero uses a mob with a dialog (the anvil's smithing choices, the grindstone, a rune table): it works
        /// like for a smith, S0 -> S1 and its loop, until StopHeroUse (the dialog closed). One at a time. VR: a water
        /// pipe's mouthpiece at the mouth too (VRWaterPipe) - it bubbles and smokes, nothing else.
        /// </summary>
        public void StartHeroUse([CanBeNull] VobContainer mob, [CanBeNull] NpcContainer hero)
        {
            StopHeroUse();
            if (hero == null || !IsAnimated(mob))
                return;

            _heroMob = mob;
            _hero = hero;
            OnStateChanged(mob, hero, 0, 1);
        }

        /// <summary>
        /// Ends the hero's use only if it is this mob: a water pipe taken from the mouth doesn't stop the anvil whose
        /// dialog opened meanwhile.
        /// </summary>
        public void StopHeroUse([CanBeNull] VobContainer mob)
        {
            if (mob != null && mob == _heroMob)
                StopHeroUse();
        }

        public void StopHeroUse()
        {
            if (_heroMob == null)
                return;

            var mob = _heroMob;
            var hero = _hero;
            _heroMob = null;
            _hero = null;
            StopIfLastUser(mob, hero);
        }

        /// <summary>
        /// The world is left (world change, a loaded game): its mobs are gone with it, so the hero's mob is just
        /// forgotten - a dialog anchor that went with the world never raised MobDialogEnded.
        /// </summary>
        private void ForgetHeroUse()
        {
            _heroMob = null;
            _hero = null;
        }

        /// <summary>
        /// Someone else uses the mob: the hero while his mob dialog is open, or another NPC in one of its states
        /// (IsUsingMob, Docs/mobs.md "Who uses a mob"). An NPC still walking there doesn't keep it going.
        /// </summary>
        private bool HasOtherUser(VobContainer mob, NpcContainer user)
        {
            if (mob == _heroMob && user != _hero)
                return true;

            return _vobService.GetOtherMobUsers(mob, user).Any(i => i.IsUsingMob());
        }

        /// <summary>
        /// The skeleton of the mob's model (its nodes). Null (logged once) if the model has no hierarchy.
        /// </summary>
        [CanBeNull]
        private AnimationSkeleton GetSkeleton(string visualName)
        {
            var skeleton = _animationService.GetSkeleton(visualName);
            if (skeleton == null && _loggedMissingSkeletons.Add(visualName))
                Logger.LogWarning($"[MobAnimation] {visualName} has no model hierarchy - it won't animate.",
                    LogCat.Vob);
            return skeleton;
        }

        /// <summary>
        /// A track of the mob's own model script. AnimationService strips the extension and remembers missing names.
        /// Most mobs miss some names (T_STAND_2_S0): logged once, in the Editor only.
        /// </summary>
        [CanBeNull]
        private AnimationTrack GetTrack(string visualName, string animationName)
        {
            var track = _animationService.GetTrack(animationName, visualName, null);
            if (track == null && _loggedMissingTracks.Add(visualName + "/" + animationName))
                Logger.LogEditor($"[MobAnimation] {visualName} has no {animationName}.", LogCat.Vob);
            return track;
        }

        /// <summary>
        /// The tracks of the world's mobs are baked while the world loads (P3, WorldScene after the VOBs, the loading
        /// screen is still shown): the first anvil hit or lever pull would read and bake the model's .MAN files in the
        /// middle of the game otherwise. Their sounds are decoded too. Each model only once per game session
        /// (AnimationService keeps the baked tracks). One track per step, the frame skipper yields in between.
        /// </summary>
        public async Task WarmWorldMobsAsync()
        {
            var watch = Stopwatch.StartNew();

            // Collected first: the dictionary may change while we yield.
            var visualNames = new List<string>();
            foreach (var mobs in _gameStateService.VobsInteractable.Values)
            {
                foreach (var mob in mobs)
                {
                    if (IsAnimated(mob) && _warmedModels.Add(mob.Vob.Visual.Name))
                        visualNames.Add(mob.Vob.Visual.Name);
                }
            }

            var trackCount = 0;
            foreach (var visualName in visualNames)
            {
                trackCount += await WarmModelAsync(visualName);
                await _frameSkipperService.TrySkipToNextFrame();
            }

            if (visualNames.Count > 0)
                Logger.Log($"[MobAnimation] {trackCount} animations of {visualNames.Count} mob models baked in " +
                           $"{watch.ElapsedMilliseconds} ms.", LogCat.Vob);
        }

        /// <summary>
        /// Bakes every state animation the model script has (MobStateNames.IsOwnStateAnimation: T_S0_2_S1, S_S2,
        /// T_STAND_2_S0, ...), not a guessed list - a mob can reach S2 or more.
        /// </summary>
        private async Task<int> WarmModelAsync(string visualName)
        {
            if (GetSkeleton(visualName) == null)
                return 0;

            var mds = _resourceCacheService.TryGetModelScript(visualName, false);
            if (mds == null)
                return 0;

            var animationNames = mds.Animations.Select(i => i.Name)
                .Concat(mds.AnimationAliases.Select(i => i.Name))
                .Concat(mds.AnimationCombines.Select(i => i.Name))
                .Where(MobStateNames.IsOwnStateAnimation)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var found = new StringBuilder();
            foreach (var animationName in animationNames)
            {
                WarmTrack(visualName, animationName, found);
                await _frameSkipperService.TrySkipToNextFrame();
            }

            var foundNames = found.Length > 0 ? found.ToString() : "no state animations";
            Logger.LogEditor($"[MobAnimation] {visualName}: {foundNames}", LogCat.Vob);
            return animationNames.Count;
        }

        private void WarmTrack(string visualName, string animationName, StringBuilder found)
        {
            var track = GetTrack(visualName, animationName);
            if (track == null)
                return;

            found.Append(found.Length > 0 ? ", " : string.Empty).Append(animationName);
            if (track.SoundEffects == null)
                return;

            foreach (var sfx in track.SoundEffects)
                _audioService.GetRandomSoundClip(sfx.Name);
        }
    }
}

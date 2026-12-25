using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Animations;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using JetBrains.Annotations;
using Reflex.Attributes;
using Unity.Collections;
using UnityEngine;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Npc
{
    /// <summary>
    /// Resolves Gothic animations (MDS base + overlay) into AnimationTracks. Pose data is baked once into
    /// persistent NativeArrays, sampled and blended at runtime by AnimationPoseJob inside each NPC's
    /// PlayableGraph. (Baking runtime AnimationClips is not possible: AnimationClip.SetCurve only works on
    /// legacy clips outside the Editor, and legacy clips can't be used with Playables.)
    /// </summary>
    public class AnimationService
    {
        // Tracks whose root moves faster than this are movement animations (root motion is applied to the NPC).
        // Speed-based, not displacement-based: short walk cycles of small creatures (e.g. Bloodfly's
        // s_FistWalkL moves only 0.45m per loop) must count, while slow pose drifts (t_Warn) must not.
        private const float _minMovementSpeed = 0.1f; // m/s

        // GetReversedAnimationName: "{animName}_REVERSED", built once per animation name.
        private const string _reversedSuffix = "_REVERSED";
        private readonly Dictionary<string, string> _reversedNames = new(StringComparer.OrdinalIgnoreCase);

        // Per MDS name (any spelling): the animations its aniDisable hides (null: none), whether the file exists.
        private readonly Dictionary<string, HashSet<string>> _disabledByMds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _hasModelScript = new(StringComparer.OrdinalIgnoreCase);

        // Track cache, two levels: MDS name (as passed by callers, any casing/extension) -> animation name -> track.
        // Both levels ignore case, so the per-PlayAnimation hot path runs without any string normalization
        // allocations (ToLower/extension stripping) - important on mobile chipsets (GC pressure).
        // Inner values can be null: a null track is the negative cache for unknown animation names.
        private readonly Dictionary<string, Dictionary<string, AnimationTrack>> _tracksByMdsVariant = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, AnimationTrack>> _tracksByPreparedMds = new();

        // First track baked per real animation (mds-animName). AniAlias tracks share these native buffers
        // instead of baking duplicates - in HUMANS.MDS every 4th entry is an alias.
        private readonly Dictionary<string, AnimationTrack> _bakedSourceTracks = new();

        // Skeleton data (bone paths, rest pose, root node) per model hierarchy.
        private Dictionary<string, AnimationSkeleton> _skeletons = new();

        // Gothic 2's parades (GetParadeAnimationName).
        private static readonly string[] _paradeNames = { "Parade_0", "Parade_0_A2", "Parade_0_A3" };

        [Inject] private readonly ResourceCacheService _resourceCacheService;


        public AnimationService()
        {
            // Tracks and skeletons hold persistent NativeArrays - free them when the game (or PlayMode) ends.
            Application.quitting += DisposeNativeData;
        }

        private void DisposeNativeData()
        {
            Application.quitting -= DisposeNativeData;

            foreach (var mdsTracks in _tracksByPreparedMds.Values)
            {
                foreach (var track in mdsTracks.Values)
                {
                    // Alias tracks share the buffers of their baked source track (OwnsBakedData == false).
                    track?.Dispose();
                }
            }
            _tracksByPreparedMds.Clear();
            _tracksByMdsVariant.Clear();
            _bakedSourceTracks.Clear();

            foreach (var skeleton in _skeletons.Values)
            {
                skeleton.Dispose();
            }
            _skeletons.Clear();
        }


        /// <summary>
        /// The NPC's animation: from the newest overlay that has it, else from the base MDS (ResolveMds).
        /// </summary>
        public AnimationTrack GetTrack(string animName, string mdsBase, MdsOverlayStack overlays)
        {
            return GetTrack(animName, ResolveMds(animName, mdsBase, overlays));
        }

        /// <summary>
        /// The MDS an NPC plays the animation from, like the engine: the newest overlay that has it. An overlay's
        /// aniDisable ("T_X") hides it from the older overlays and the base MDS - the model has none then. Null if no
        /// MDS has it. Remembered per NPC (MdsOverlayStack) until its overlays change - no list walk per frame.
        /// </summary>
        [CanBeNull]
        public string ResolveMds(string animName, string mdsBase, MdsOverlayStack overlays)
        {
            if (animName == null)
                return null;
            if (overlays == null || overlays.Count == 0)
                return GetTrack(animName, mdsBase) != null ? mdsBase : null;
            if (overlays.TryGetSource(animName, mdsBase, out var cached))
                return cached;

            string source = null;
            var isDisabled = false;
            for (var i = overlays.Count - 1; i >= 0; i--)
            {
                var overlay = overlays[i];
                if (GetTrack(animName, overlay) != null)
                {
                    source = overlay;
                    break;
                }
                if (IsDisabled(animName, overlay))
                {
                    isDisabled = true;
                    Logger.LogEditor($"[AnimationService] {animName} disabled by overlay {overlay} (aniDisable).",
                        LogCat.Animation);
                    break;
                }
            }
            if (source == null && !isDisabled && GetTrack(animName, mdsBase) != null)
                source = mdsBase;

            overlays.SetSource(animName, source);
            return source;
        }

        /// <summary>
        /// The overlay MDS hides the animation of the ones below (aniDisable). Read once per MDS.
        /// </summary>
        private bool IsDisabled(string animName, string mdsName)
        {
            if (!_disabledByMds.TryGetValue(mdsName, out var disabled))
            {
                var mds = _resourceCacheService.TryGetModelScript(mdsName, printNotFoundWarning: false);
                if (mds != null && mds.DisabledAnimationsCount > 0)
                    disabled = new HashSet<string>(mds.DisabledAnimations, StringComparer.OrdinalIgnoreCase);
                _disabledByMds[mdsName] = disabled;
            }
            return disabled != null && disabled.Contains(animName);
        }

        /// <summary>
        /// The model script exists (e.g. a fight talent's overlay, which monsters don't have). Asked once per name.
        /// </summary>
        public bool HasModelScript(string mdsName)
        {
            if (string.IsNullOrEmpty(mdsName))
                return false;
            if (!_hasModelScript.TryGetValue(mdsName, out var exists))
            {
                exists = _resourceCacheService.TryGetModelScript(mdsName, printNotFoundWarning: false) != null;
                _hasModelScript[mdsName] = exists;
            }
            return exists;
        }

        /// <summary>
        /// The fight talent's overlay of the NPC's model for the skill level (the engine's oCNpc::SetTalentSkill,
        /// OpenGothic Npc::invalidateTalentOverlays): the other level's goes, a new one becomes the newest overlay - one
        /// the scripts apply later (a fighting style) still wins over it. The same level keeps its place. Models
        /// without one (monsters) get none. isMissingOldest: a missing one goes below all others (older saves).
        /// </summary>
        public bool UpdateTalentOverlay(NpcContainer npc, VmGothicEnums.Talent talent, int level,
            bool isMissingOldest = false)
        {
            var props = npc?.Props;
            if (props == null)
                return false;

            var overlays = props.MdsOverlays;
            var wanted = MdsOverlayStack.GetTalentOverlayName(props.MdsNameBase, talent, level);
            if (wanted != null && !HasModelScript(wanted))
                wanted = null;

            var isChanged = false;
            foreach (var name in MdsOverlayStack.GetTalentOverlayNames(props.MdsNameBase, talent))
            {
                if (!name.EqualsIgnoreCase(wanted))
                    isChanged |= overlays.Remove(name);
            }

            if (wanted != null && !overlays.Contains(wanted))
            {
                if (isMissingOldest)
                    overlays.InsertOldest(wanted);
                else
                    overlays.Apply(wanted);
                isChanged = true;
            }

            if (isChanged)
                Logger.LogEditor($"[AnimationService] {npc.Vob?.Name}: {talent} skill {level} - overlays " +
                                 $"{overlays}", LogCat.Animation);
            return isChanged;
        }

        /// <summary>
        /// UpdateTalentOverlay for all fight talents with the NPC's skills (VOB talents).
        /// </summary>
        public void UpdateTalentOverlays(NpcContainer npc, bool isMissingOldest = false)
        {
            if (npc?.Vob == null)
                return;

            foreach (var talent in MdsOverlayStack.TalentsWithOverlay)
                UpdateTalentOverlay(npc, talent, npc.Vob.GetTalent((int)talent)?.Skill ?? 0, isMissingOldest);
        }

        /// <summary>
        /// The model changed (Mdl_SetVisual): the old model's talent overlays go, the new model's come.
        /// </summary>
        public void ChangeTalentOverlaysModel(NpcContainer npc, string oldMdsBase)
        {
            var props = npc?.Props;
            if (props == null)
                return;

            if (!string.IsNullOrEmpty(oldMdsBase) && !oldMdsBase.EqualsIgnoreCase(props.MdsNameBase))
            {
                foreach (var talent in MdsOverlayStack.TalentsWithOverlay)
                {
                    foreach (var name in MdsOverlayStack.GetTalentOverlayNames(oldMdsBase, talent))
                        props.MdsOverlays.Remove(name);
                }
            }
            UpdateTalentOverlays(npc);
        }

        /// <summary>
        /// Whether the model script has the animation (also as an AniAlias or AniComb) - without baking its track, for
        /// rule checks like "can the hero step into this mob state" (MobInteractionService).
        /// </summary>
        public bool HasAnimation(string animName, string mdsName)
        {
            if (mdsName == null)
                return false;

            if (GetMdsTrackCache(mdsName).TryGetValue(animName, out var track))
                return track != null;

            var mds = _resourceCacheService.TryGetModelScript(mdsName, printNotFoundWarning: false);
            return mds != null && FindAnimation(mds, animName, out _, out _) != null;
        }

        /// <summary>
        /// The model script's animation behind the name: its own, an AniAlias' (animAlias set) or an AniComb's middle
        /// variant (animCombine set). Null if the model script has none of them.
        /// </summary>
        [CanBeNull]
        private static IAnimation FindAnimation(IModelScript mds, string animName, out IAnimationAlias animAlias,
            out IAnimationCombine animCombine)
        {
            var anim = mds.Animations.FirstOrDefault(i => i.Name.EqualsIgnoreCase(animName));
            animAlias = null;

            // AniAlias lookup
            // Looking up multiple animation types (Animation/AniAlias) for the actual animation name.
            if (anim == null)
            {
                animAlias = mds.AnimationAliases.FirstOrDefault(i => i.Name.EqualsIgnoreCase(animName));
                if (animAlias != null)
                {
                    var aliasTarget = animAlias.Alias;
                    anim = mds.Animations.FirstOrDefault(i => i.Name.EqualsIgnoreCase(aliasTarget));
                }
            }

            // AniComb lookup - the name stands for numbered variants of one
            // animation (c_Ore_S1_1..3), the engine picks one by the angle to a target. Mobs have no target: the middle
            // one. The ore vein's S1 (t_Ore_S0_2_S1, s_Ore_S1) only exists like this - miners stood at it frozen.
            animCombine = null;
            if (anim == null)
            {
                animCombine = mds.AnimationCombines.FirstOrDefault(i => i.Name.EqualsIgnoreCase(animName));
                if (animCombine != null)
                {
                    var variantName = $"{animCombine.Model}{(Math.Max(1, animCombine.LastFrame) + 1) / 2}";
                    anim = mds.Animations.FirstOrDefault(i => i.Name.EqualsIgnoreCase(variantName));
                    if (anim == null)
                        animCombine = null;
                }
            }

            return anim;
        }

        /// <summary>
        /// The animation played back to front (e.g. a walk loop as walking backwards for models without a backwards
        /// walk). Registered next to the real tracks under "{animName}_REVERSED" - share the baked samples, root motion
        /// runs the other way. Returns the name to play, or null if the animation doesn't exist.
        /// </summary>
        public string GetReversedAnimationName(string animName, string mdsBase, MdsOverlayStack overlays)
        {
            // Reversed from the MDS that plays the animation, like GetTrack. No name allocation for a cached one.
            return GetReversedAnimationName(animName, ResolveMds(animName, mdsBase, overlays));
        }

        /// <summary>
        /// GetReversedAnimationName of one MDS.
        /// </summary>
        public string GetReversedAnimationName(string animName, string mdsName)
        {
            if (mdsName == null)
                return null;

            var mdsTracks = GetMdsTrackCache(mdsName);
            if (!_reversedNames.TryGetValue(animName, out var reversedName))
            {
                reversedName = animName + _reversedSuffix;
                _reversedNames[animName] = reversedName;
            }
            if (mdsTracks.TryGetValue(reversedName, out var cached) && cached != null)
                return reversedName;

            var source = GetTrack(animName, mdsName);
            if (source == null)
                return null;

            var reversed = new AnimationTrack
            {
                TrackType = AnimationTrack.Type.Alias,
                Name = source.Name,
                AliasName = reversedName,
                Layer = source.Layer,
                NextAni = source.IsLooping ? reversedName : source.NextAni,
                BlendIn = source.BlendIn,
                BlendOut = source.BlendOut,
                Flags = source.Flags,
                Direction = source.Direction == AnimationDirection.Backward
                    ? AnimationDirection.Forward
                    : AnimationDirection.Backward,
                IsLooping = source.IsLooping,
                FirstFrame = source.FirstFrame,
                FrameCount = source.FrameCount,
                Fps = source.Fps,
                FpsSource = source.FpsSource,
                Duration = source.Duration,
                FrameTime = source.FrameTime,
                EventTags = source.EventTags,
                SoundEffects = source.SoundEffects,
                ParticleEffects = source.ParticleEffects,
                MorphAnimations = source.MorphAnimations,
                ParticleEffectsStop = source.ParticleEffectsStop,
                HasEvents = source.HasEvents,
                IsMoving = source.IsMoving,
                MovementSpeed = -source.MovementSpeed
            };
            reversed.ShareBakedSamples(source);
            mdsTracks[reversedName] = reversed;
            return reversedName;
        }

        /// <summary>
        /// How far the animation lifts the root bone from its first to its last frame (e.g. one ladder climb cycle).
        /// 0 if unknown.
        /// </summary>
        public float GetRootHeightChange(string animName, string mdsBase, MdsOverlayStack overlays)
        {
            return TryGetRootHeightOffsets(animName, mdsBase, overlays, out var first, out var last) ? last - first : 0f;
        }

        /// <summary>
        /// Root bone height offset (from the rest height) at the first and last played frame - the pose offset
        /// AnimationSystem applies on top of the NPC's position (reversed tracks start at their last baked frame).
        /// </summary>
        public bool TryGetRootHeightOffsets(string animName, string mdsBase, MdsOverlayStack overlays, out float first,
            out float last)
        {
            return TryGetRootHeightOffsets(GetTrack(animName, mdsBase, overlays), mdsBase, out first, out last);
        }

        /// <summary>
        /// TryGetRootHeightOffsets of a track of the model (mdsBase: its skeleton).
        /// </summary>
        public bool TryGetRootHeightOffsets(AnimationTrack track, string mdsBase, out float first, out float last)
        {
            first = last = 0f;
            var skeleton = GetSkeleton(mdsBase);
            if (track == null || skeleton == null || track.BakedFrameCount < 2 || !track.Positions.IsCreated)
                return false;

            for (var bone = 0; bone < track.BoneCount; bone++)
            {
                if (track.BoneToNode[bone] != skeleton.RootNodeIndex)
                    continue;
                first = track.Positions[bone].y;
                last = track.Positions[(track.BakedFrameCount - 1) * track.BoneCount + bone].y;
                if (track.Direction == AnimationDirection.Backward)
                    (first, last) = (last, first);
                return true;
            }
            return false;
        }

        /// <summary>
        /// The animation of one MDS (no overlays). Null if the MDS doesn't have it.
        /// </summary>
        public AnimationTrack GetTrack(string animName, string mdsName)
        {
            if (mdsName == null)
            {
                return null;
            }

            var mdsTracks = GetMdsTrackCache(mdsName);

            if (mdsTracks.TryGetValue(animName, out var track))
            {
                return track;
            }

            var mds = _resourceCacheService.TryGetModelScript(mdsName);
            if (mds == null)
            {
                mdsTracks.Add(animName, null);
                return null;
            }

            var anim = FindAnimation(mds, animName, out var animAlias, out var animCombine);

            // Nothing found
            if (anim == null)
            {
                // Caching an empty track means, we don't need to try creating this track again.
                mdsTracks.Add(animName, null);
                return null;
            }

            var modelAnimation = _resourceCacheService.TryGetModelAnimation(mdsName, anim.Name);
            if (modelAnimation == null)
            {
                // Caching an empty track means, we don't need to try creating this track again.
                mdsTracks.Add(animName, null);
                return null;
            }

            // For animations: mdhName == mdsName (with different file ending of course ;-))
            var mdhName = mdsName;
            var mdh = _resourceCacheService.TryGetModelHierarchy(mdhName);

            var skeleton = GetSkeleton(mdhName, mdh);

            // Aliases bake bit-identical buffers (samples are always baked forward; reversed Direction is
            // applied at playback via AnimationTrackInstance.CurrentFrame), so all tracks of the same real
            // animation share the buffers of whichever track got baked first.
            var bakedKey = GetCombinedAnimationKey(mdsName, anim.Name);
            _bakedSourceTracks.TryGetValue(bakedKey, out var bakedSource);

            track = CreateTrack(modelAnimation, skeleton, anim, animAlias, bakedSource, animCombine);
            SetClipMovementSpeed(track, modelAnimation, skeleton);

            if (bakedSource == null)
            {
                _bakedSourceTracks.Add(bakedKey, track);
            }

            mdsTracks.Add(animName, track);

            return track;
        }

        /// <summary>
        /// The animation's sound events. Its ground sounds (*eventSFXGrnd, the steps of walk/run loops) too, marked -
        /// the ground's material is added when they play (GroundSoundDomain), the footsteps option is checked there.
        /// </summary>
        private List<IEventSoundEffect> GetSoundEffects(IAnimation anim)
        {
            var soundEffects = anim.SoundEffects.Select(i => i.Cache()).ToList();
            if (anim.SoundEffectGroundCount == 0)
                return soundEffects;

            foreach (var ground in anim.SoundEffectsGround)
            {
                soundEffects.Add(new CachedEventSoundEffect
                {
                    Frame = ground.Frame,
                    Name = Gothic.Core.Domain.Audio.GroundSoundDomain.GroundEventPrefix + ground.Name,
                    Range = ground.Range,
                    EmptySlot = ground.EmptySlot
                });
            }
            return soundEffects;
        }

        /// <summary>
        /// Own lists: tracks sharing baked data share the variant's (empty) event lists too.
        /// </summary>
        private static void AddCombineEvents(AnimationTrack track, int frame,
            (int Frame, string Sfx, string Pfx, string PfxSlot) combineEvent)
        {
            track.SoundEffects = new List<IEventSoundEffect>(track.SoundEffects)
            {
                new CachedEventSoundEffect
                {
                    Frame = frame,
                    Name = combineEvent.Sfx,
                    Range = _defaultSoundRange,
                    EmptySlot = true
                }
            };
            track.ParticleEffects = new List<IEventParticleEffect>(track.ParticleEffects)
            {
                new CachedEventParticleEffect
                {
                    Frame = frame,
                    Index = 1,
                    Name = combineEvent.Pfx,
                    Position = combineEvent.PfxSlot
                }
            };
        }

        /// <summary>
        /// Per-MDS track dictionary. Callers pass MDS names in different spellings (casing, file extension):
        /// each spelling is normalized exactly once, afterwards lookups are two allocation-free TryGetValues.
        /// </summary>
        private Dictionary<string, AnimationTrack> GetMdsTrackCache(string mdsName)
        {
            if (_tracksByMdsVariant.TryGetValue(mdsName, out var mdsTracks))
            {
                return mdsTracks;
            }

            var preparedKey = GetPreparedKey(mdsName);
            if (!_tracksByPreparedMds.TryGetValue(preparedKey, out mdsTracks))
            {
                mdsTracks = new Dictionary<string, AnimationTrack>(StringComparer.OrdinalIgnoreCase);
                _tracksByPreparedMds.Add(preparedKey, mdsTracks);
            }

            _tracksByMdsVariant.Add(mdsName, mdsTracks);
            return mdsTracks;
        }

        // Events of aniComb blocks - ZenKit doesn't expose them
        // (IAnimationCombine has no event lists). From G1/G2's HUMANS.MDS: s_Ore_S1 { *eventPFX (25 1 "pickore"
        // "ZS_RIGHTHAND") *eventSFX (25 "pickore" EMPTY_SLOT) } - the pickaxe hits with sound and ore splinters. The
        // frame counts from the variant's first frame.
        private static readonly Dictionary<string, (int Frame, string Sfx, string Pfx, string PfxSlot)> _combineEvents =
            new(StringComparer.OrdinalIgnoreCase)
            {
                { "s_Ore_S1", (25, "PICKORE", "PICKORE", "ZS_RIGHTHAND") }
            };

        // ZenKit's default range of an eventSFX without one (cm).
        private const float _defaultSoundRange = 1000f;

        private AnimationTrack CreateTrack(IModelAnimation modelAnimation,
            AnimationSkeleton skeleton, IAnimation anim, IAnimationAlias animAlias, AnimationTrack bakedSource,
            IAnimationCombine animCombine = null)
        {
            var isAlias = animAlias != null;
            var isCombine = animCombine != null;
            var track = new AnimationTrack
            {
                // A combination behaves like an alias: its own name, layer, next, blending and flags.
                TrackType = isAlias || isCombine ? AnimationTrack.Type.Alias : AnimationTrack.Type.Animation,
                Name = anim.Name,
                AliasName = isAlias ? animAlias.Name : isCombine ? animCombine.Name : null,

                // Alias entries overwrite layer/next/blend/flags/direction of the aliased animation.
                Layer = isAlias ? animAlias.Layer : isCombine ? animCombine.Layer : anim.Layer,
                NextAni = isAlias ? animAlias.Next : isCombine ? animCombine.Next : anim.Next,
                BlendIn = isAlias ? animAlias.BlendIn : isCombine ? animCombine.BlendIn : anim.BlendIn,
                BlendOut = isAlias ? animAlias.BlendOut : isCombine ? animCombine.BlendOut : anim.BlendOut,
                Flags = isAlias ? animAlias.Flags : isCombine ? animCombine.Flags : anim.Flags,
                Direction = isAlias ? animAlias.Direction : anim.Direction,

                FirstFrame = anim.FirstFrame,
                FrameCount = modelAnimation.FrameCount,
                Fps = modelAnimation.Fps,
                FpsSource = modelAnimation.FpsSource,
                Duration = modelAnimation.FrameCount / modelAnimation.Fps,
                FrameTime = 1 / modelAnimation.Fps,

                // Cache() turns the native interop objects into plain managed copies once. The event lists are
                // read-only at runtime, so tracks sharing baked data also share them instead of re-marshalling.
                EventTags = bakedSource?.EventTags ?? anim.EventTags.Select(i => i.Cache()).ToList(),
                SoundEffects = bakedSource?.SoundEffects ?? GetSoundEffects(anim),
                ParticleEffects = bakedSource?.ParticleEffects ?? anim.ParticleEffects.Select(i => i.Cache()).ToList(),
                MorphAnimations = bakedSource?.MorphAnimations ?? anim.MorphAnimations.Select(i => i.Cache()).ToList(),
                ParticleEffectsStop = bakedSource?.ParticleEffectsStop ??
                                      anim.ParticleEffectsStop.Select(i => i.Cache()).ToList()
            };

            if (isCombine && _combineEvents.TryGetValue(animCombine.Name, out var combineEvent))
                AddCombineEvents(track, anim.FirstFrame + combineEvent.Frame, combineEvent);

            // Looping if this == next. If an alias is used, we expect the same alias being selected.
            track.IsLooping = track.DisplayName.EqualsIgnoreCase(track.NextAni);

            // Cached so the per-frame event scan can skip the vast majority of tracks without any events.
            track.HasEvents = track.EventTags.Count > 0 || track.SoundEffects.Count > 0 ||
                              track.ParticleEffects.Count > 0 || track.MorphAnimations.Count > 0 ||
                              track.ParticleEffectsStop.Count > 0;

            if (bakedSource != null)
            {
                track.ShareBakedSamples(bakedSource);
            }
            else if (modelAnimation.NodeIndices.Any())
            {
                BakeSamples(track, modelAnimation, skeleton, modelAnimation.NodeIndices.ToArray());
            }
            else
            {
                Logger.LogWarning($"{track.Name}: animation has no node indices, skipping pose baking.",
                    LogCat.Animation);
            }

            if (track.Flags.HasFlag(AnimationFlags.Rotate))
            {
                Logger.LogWarning($"{track.Name}: Rotation animations are not supported yet.", LogCat.Animation);
            }

            return track;
        }

        /// <summary>
        /// Bake the .man samples into NativeArrays read by AnimationPoseJob (localPosition + localRotation per
        /// bone per frame). The job interpolates linearly between frames, matching the original game's sampling.
        /// </summary>
        private void BakeSamples(AnimationTrack track, IModelAnimation modelAnimation,
            AnimationSkeleton skeleton, int[] nodeIndices)
        {
            var samples = modelAnimation.Samples;
            var boneCount = nodeIndices.Length;
            var frameCount = Math.Min(track.FrameCount, samples.Count / boneCount);

            track.BoneCount = boneCount;
            track.BakedFrameCount = frameCount;
            track.Positions = new NativeArray<Vector3>(frameCount * boneCount, Allocator.Persistent);
            track.Rotations = new NativeArray<Quaternion>(frameCount * boneCount, Allocator.Persistent);
            track.BoneToNode = new NativeArray<int>(nodeIndices, Allocator.Persistent);

            for (var boneIndex = 0; boneIndex < boneCount; boneIndex++)
            {
                // The hierarchy root isn't always named BIP01 (e.g. Bloodfly uses "BIP01 CENTER").
                // Its horizontal translation is applied separately as root motion
                // (AnimationSystem.ApplyFinalMovement), so X/Z stay pinned at zero. The vertical channel is
                // kept as an offset from the skeleton rest height: the NPC root rests at RootHeight above the
                // ground (walk capsule), so this offset poses the bone at the animated world height
                // (e.g. Bloodfly flying at 1.25m instead of its 0.4m rest height, jump arcs, sitting down).
                var isRootBone = nodeIndices[boneIndex] == skeleton.RootNodeIndex;

                var previousRotation = Quaternion.identity;
                for (var frame = 0; frame < frameCount; frame++)
                {
                    var sampleIndex = frame * boneCount + boneIndex;
                    var sample = samples[sampleIndex];

                    // W is negated to convert from Gothic's to Unity's coordinate system handedness.
                    var rotation = new Quaternion(sample.Rotation.X, sample.Rotation.Y, sample.Rotation.Z, -sample.Rotation.W);

                    // Keep neighboring quaternions on the same hemisphere so the job Slerps the short way.
                    if (frame > 0 && Quaternion.Dot(previousRotation, rotation) < 0f)
                    {
                        rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
                    }
                    previousRotation = rotation;

                    var position = sample.Position.ToUnityVector();
                    track.Positions[sampleIndex] = isRootBone
                        ? new Vector3(0f, position.y - skeleton.RootHeight, 0f)
                        : position;
                    track.Rotations[sampleIndex] = rotation;
                }
            }
        }

        private AnimationSkeleton GetSkeleton(string mdhName, IModelHierarchy mdh)
        {
            var key = GetPreparedKey(mdhName);
            if (_skeletons.TryGetValue(key, out var cachedSkeleton))
            {
                return cachedSkeleton;
            }

            var nodes = mdh.Nodes;
            var skeleton = new AnimationSkeleton
            {
                Paths = new string[nodes.Count],
                RestPositions = new NativeArray<Vector3>(nodes.Count, Allocator.Persistent),
                RestRotations = new NativeArray<Quaternion>(nodes.Count, Allocator.Persistent),
                EmptyBoneMap = new NativeArray<int>(0, Allocator.Persistent),
                RootNodeIndex = -1,
                RootHeight = mdh.RootTranslation.ToUnityVector().y
            };

            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                var isRootNode = node.ParentIndex == -1;

                skeleton.Paths[i] = isRootNode
                    ? node.Name
                    : $"{skeleton.Paths[node.ParentIndex]}/{node.Name}";

                if (isRootNode && skeleton.RootNodeIndex == -1)
                {
                    skeleton.RootNodeIndex = i;
                }

                // Same decomposition the mesh builders use to place the bone GameObjects (AbstractMeshBuilder).
                // The root node rests at zero: its position is owned by root motion and pinned in every track.
                var restMatrix = node.Transform.ToUnityMatrix();
                skeleton.RestPositions[i] = isRootNode ? Vector3.zero : restMatrix.GetPosition() / 100f;
                skeleton.RestRotations[i] = restMatrix.rotation;
            }

            _skeletons.Add(key, skeleton);
            return skeleton;
        }

        /// <summary>
        /// Skeleton of the given model script - used by AnimationSystem to build its stream handles and job data, and
        /// by MobAnimationService for the nodes of a mob. A model can keep its hierarchy inside its .MDL (hierarchy
        /// and mesh in one file) instead of an .MDH, like VobInitializerDomain builds such meshes. Once cached here,
        /// GetTrack finds the skeleton under the same name.
        /// </summary>
        [CanBeNull]
        public AnimationSkeleton GetSkeleton(string mdsName)
        {
            if (mdsName == null)
            {
                return null;
            }

            var mdh = _resourceCacheService.TryGetModelHierarchy(mdsName, false) ??
                      _resourceCacheService.TryGetModel(mdsName, false)?.Hierarchy;
            return mdh == null ? null : GetSkeleton(mdsName, mdh);
        }

        /// <summary>
        /// Resting height of the skeleton root above the feet (mdh RootTranslation.y) in meters.
        /// Needed to place the physics walk capsule: as every clip pins the root bone to local zero, the
        /// capsule below it has to end exactly this far down for the feet to touch the ground.
        /// </summary>
        public float GetRootBoneHeight(string mdsName)
        {
            return GetSkeleton(mdsName)?.RootHeight ?? 0f;
        }

        /// <summary>
        /// Based on the root node, we calculate its start position and end position of the animation.
        /// If XZ movement is above a threshold, it is a movement animation (walk, run, strafe).
        /// Vertical root motion is not part of MovementSpeed: it is baked into the root bone's Y channel
        /// as a pose offset (see BakeSamples), which is sample-exact and never fights the physics capsule.
        ///
        /// We don't use Flags.Move as also idle animations would move the characters (based on animation data).
        /// Using our own calculation is a workaround found on OpenGothic.
        /// </summary>
        private void SetClipMovementSpeed(AnimationTrack track, IModelAnimation modelAnim, AnimationSkeleton skeleton)
        {
            // We assume, that only lowest level animations are movement animations. (e.g. S_WALKL)
            if (track.Layer != 1)
            {
                return;
            }

            // A mod's .man can fail to parse its node list (e.g. a malformed MDS event section) and come back
            // empty - skip movement-speed detection for it instead of crashing the shared animation-track cache.
            if (!modelAnim.NodeIndices.Any())
            {
                Logger.LogWarning($"{track.Name}: animation has no node indices, skipping movement-speed detection.",
                    LogCat.Animation);
                return;
            }

            // The root isn't always named BIP01 (e.g. Bloodfly's "BIP01 CENTER") - match by hierarchy instead.
            if (modelAnim.NodeIndices.First() != skeleton.RootNodeIndex)
            {
                return;
            }

            var boneCount = modelAnim.NodeCount;
            var firstSample = modelAnim.Samples[0];
            var lastSample = modelAnim.Samples[modelAnim.SampleCount - boneCount];

            var unityFirstSamplePos = firstSample.Position.ToUnityVector();
            var unityLastSamplePos = lastSample.Position.ToUnityVector();

            var movement = unityLastSamplePos - unityFirstSamplePos;

            // Only XZ motion counts: vertical pose motion (fly height, sit, jump arcs) lives in the
            // baked root bone Y channel, not in root motion.
            var xzMovement = new Vector3(movement.x, 0, movement.z);
            if (xzMovement.magnitude / track.Duration >= _minMovementSpeed)
            {
                track.IsMoving = true;
                track.MovementSpeed = xzMovement / track.Duration;

                // Reversed tracks (e.g. t_Bench_S1_2_S0 aliasing t_Bench_S0_2_S1 with direction R) play the
                // samples back to front, so their root motion runs the opposite way too.
                if (track.Direction == AnimationDirection.Backward)
                    track.MovementSpeed = -track.MovementSpeed;
            }
        }

        /// <summary>
        /// .man files are combined of MDSNAME-ANIMATIONNAME.man
        /// </summary>
        private string GetCombinedAnimationKey(string mdsKey, string animKey)
        {
            var preparedMdsKey = GetPreparedKey(mdsKey);
            var preparedAnimKey = GetPreparedKey(animKey);

            return preparedMdsKey + "-" + preparedAnimKey;
        }

        /// <summary>
        /// Basically extract file ending and lower names.
        /// </summary>
        private string GetPreparedKey(string key)
        {
            if (key == null)
                return string.Empty;

            var lowerKey = key.ToLower();
            var extension = Path.GetExtension(lowerKey);

            if (extension == string.Empty)
            {
                return lowerKey;
            }

            return lowerKey.Replace(extension, "");
        }

        /// <summary>
        /// A parade (OpenGothic AnimationSolver, Anim::AttackBlock): Gothic 2 has up to three that take turns, named with
        /// a zero (T_1HPARADE_0, _A2, _A3), Gothic 1 one, named with the letter O (T_1HPARADE_O, high). The model
        /// decides, not the game version: mods bring their own.
        /// </summary>
        private string GetParadeAnimationName(string weaponStateString, NpcContainer npc)
        {
            var first = UnityEngine.Random.Range(0, _paradeNames.Length);
            for (var i = 0; i < _paradeNames.Length; i++)
            {
                var name = $"t_{weaponStateString}{_paradeNames[(first + i) % _paradeNames.Length]}";
                if (GetTrack(name, npc.Props.MdsNameBase, npc.Props.MdsOverlays) != null)
                    return name;
            }

            return $"t_{weaponStateString}Parade_O";
        }

        /// <summary>
        /// The animation of a type for the NPC's weapon and walk mode. AttackBlock is one of Gothic 2's parades by chance -
        /// ask once and keep the name.
        /// </summary>
        public string GetAnimationName(VmGothicEnums.AnimationType type, NpcContainer npc, VmGothicEnums.WeaponState? overrideWeaponState = null)
        {
            // The name of the currently active weapon == prefix of animation.
            var fightMode = (VmGothicEnums.WeaponState)npc.Vob.FightMode;

            var weaponStateString = GetWeaponAnimationPrefix(overrideWeaponState ?? fightMode);

            var walkMode = GetWaterWalkMode(npc, weaponStateString);
            var walkModeString = GetWalkModeString(walkMode);
            // Swimming/diving animations exist only once, without weapon variants (S_SWIM, T_SWIMTURNL, ...).
            if (walkMode is VmGothicEnums.WalkMode.Swim or VmGothicEnums.WalkMode.Dive)
                weaponStateString = string.Empty;
            var animationName = type switch
            {
                VmGothicEnums.AnimationType.Idle => GetIdleAnimationName(weaponStateString, walkModeString),
                VmGothicEnums.AnimationType.Move => GetMoveAnimationName(weaponStateString, walkMode, walkModeString),
                // Ranged/Mage have no s_*Attack — use their actual shoot/cast animations.
                VmGothicEnums.AnimationType.Attack or VmGothicEnums.AnimationType.AttackL or VmGothicEnums.AnimationType.AttackR
                    when weaponStateString is "BOW" => "s_BowShoot",
                VmGothicEnums.AnimationType.Attack or VmGothicEnums.AnimationType.AttackL or VmGothicEnums.AnimationType.AttackR
                    when weaponStateString is "CBOW" => "s_CBowShoot",
                VmGothicEnums.AnimationType.Attack or VmGothicEnums.AnimationType.AttackL or VmGothicEnums.AnimationType.AttackR
                    when weaponStateString is "MAG" => "t_MagRun_2_FBTShoot", // wind-up, the spell leaves at its end
                VmGothicEnums.AnimationType.Attack => $"s_{weaponStateString}Attack",
                VmGothicEnums.AnimationType.MoveL => $"t_{weaponStateString}{walkModeString}StrafeL",
                VmGothicEnums.AnimationType.MoveR => $"t_{weaponStateString}{walkModeString}StrafeR",
                VmGothicEnums.AnimationType.RotL => $"T_{weaponStateString}{walkModeString}TurnL",
                VmGothicEnums.AnimationType.RotR => $"T_{weaponStateString}{walkModeString}TurnR",
                VmGothicEnums.AnimationType.StumbleA => "T_Stumble",
                VmGothicEnums.AnimationType.StumbleB => "T_StumbleB",
                VmGothicEnums.AnimationType.DeadA => "T_Dead",
                VmGothicEnums.AnimationType.DeadB => "T_DeadB",
                // Walking backwards (e.g. s_WalkBL, s_FistWalkBL). A run-backwards loop doesn't exist in the assets.
                VmGothicEnums.AnimationType.MoveBack => $"S_{weaponStateString}{walkModeString}BL",
                VmGothicEnums.AnimationType.AttackL => $"t_{weaponStateString}AttackL",
                VmGothicEnums.AnimationType.AttackR => $"t_{weaponStateString}AttackR",
                VmGothicEnums.AnimationType.AttackBlock => GetParadeAnimationName(weaponStateString, npc),
                VmGothicEnums.AnimationType.AttackFinish => $"t_{weaponStateString}SFinish",
                VmGothicEnums.AnimationType.AimBow => $"S_{weaponStateString}Aim",
                VmGothicEnums.AnimationType.Fall => "S_FallDn",
                VmGothicEnums.AnimationType.FallDeep or
                VmGothicEnums.AnimationType.FallDeepA => "S_Fall",
                VmGothicEnums.AnimationType.FallDeepB => "S_FallB",
                VmGothicEnums.AnimationType.Fallen or
                VmGothicEnums.AnimationType.FallenA => "S_Fallen",
                VmGothicEnums.AnimationType.FallenB => "S_FallenB",
                VmGothicEnums.AnimationType.Jump => "S_Jump",
                VmGothicEnums.AnimationType.JumpUpLow => "S_JumpUpLow",
                VmGothicEnums.AnimationType.JumpUpMid => "S_JumpUpMid",
                VmGothicEnums.AnimationType.JumpUp => "S_JumpUp",
                VmGothicEnums.AnimationType.JumpHang => "S_Hang",
                VmGothicEnums.AnimationType.SlideA => "S_Slide",
                VmGothicEnums.AnimationType.SlideB => "S_SlideB",
                VmGothicEnums.AnimationType.UnconsciousA => "S_Wounded",
                VmGothicEnums.AnimationType.UnconsciousB => "S_WoundedB",
                VmGothicEnums.AnimationType.PointAt => "T_Point",
                VmGothicEnums.AnimationType.ItmGet => "T_Stand_2_IGet",
                // No animations exist in the assets for these (checked against the original .mds files).
                VmGothicEnums.AnimationType.NoAnim or
                VmGothicEnums.AnimationType.WhirlL or
                VmGothicEnums.AnimationType.WhirlR or
                VmGothicEnums.AnimationType.InteractIn or
                VmGothicEnums.AnimationType.InteractOut or
                VmGothicEnums.AnimationType.InteractToStand or
                VmGothicEnums.AnimationType.InteractFromStand or
                VmGothicEnums.AnimationType.ItmDrop or
                VmGothicEnums.AnimationType.MagNoMana or
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
            };

            // Wading has no own idle animation in the assets (only the WalkW move/turn/strafe loops exist).
            // Stand with the on-land Walk idle instead.
            if (type == VmGothicEnums.AnimationType.Idle && walkMode == VmGothicEnums.WalkMode.Water &&
                GetTrack(animationName, npc.Props.MdsNameBase, npc.Props.MdsOverlays) == null)
            {
                animationName = GetIdleAnimationName(weaponStateString, "WALK");
            }

            // Some monsters like Gobbo are *W1H* with their Mace, but the animations are *Fist* only.
            if (GetTrack(animationName, npc.Props.MdsNameBase, npc.Props.MdsOverlays) == null &&
                overrideWeaponState == null)
            {
                Logger.LogWarning(
                    $"[AnimFallback] >{npc.Go.name}< anim >{animationName}< not found " +
                    $"(base={npc.Props.MdsNameBase}, overlays={npc.Props.MdsOverlays}, fightMode={(VmGothicEnums.WeaponState)npc.Vob.FightMode}) → falling back to Fist",
                    LogCat.Animation);
                return GetAnimationName(type, npc, VmGothicEnums.WeaponState.Fist);
            }

            return animationName;
        }

        /// <summary>
        /// The engine picks the water animations itself, AI_SetWalkMode only says walk/run (
        /// level set by NpcWaterService). Only if the model has them - most monsters have no wading loop.
        /// </summary>
        private VmGothicEnums.WalkMode GetWaterWalkMode(NpcContainer npc, string weaponStateString)
        {
            var walkMode = (VmGothicEnums.WalkMode)npc.Vob.AiHuman.WalkMode;
            if (npc.Vob.Player || walkMode is VmGothicEnums.WalkMode.Swim or VmGothicEnums.WalkMode.Dive)
                return walkMode;

            switch ((ZenGineConst.WaterLevel)npc.Vob.AiHuman.WaterLevel)
            {
                case ZenGineConst.WaterLevel.Chest
                    when GetTrack(DaedalusConst.AniSwimForward, npc.Props.MdsNameBase,
                        npc.Props.MdsOverlays) != null:
                    return VmGothicEnums.WalkMode.Swim;
                case ZenGineConst.WaterLevel.Knee
                    when GetTrack($"S_{weaponStateString}WALKWL", npc.Props.MdsNameBase, npc.Props.MdsOverlays) != null:
                    return VmGothicEnums.WalkMode.Water;
                default:
                    return walkMode;
            }
        }

        private string GetWalkModeString(VmGothicEnums.WalkMode walkMode)
        {
            return walkMode switch
            {
                VmGothicEnums.WalkMode.Walk => "WALK",
                VmGothicEnums.WalkMode.Run => "RUN",
                VmGothicEnums.WalkMode.Sneak => "SNEAK",
                // Wading is named WalkW inside the .mds files (s_WalkWL, t_WalkWTurnL, ...).
                VmGothicEnums.WalkMode.Water => "WALKW",
                VmGothicEnums.WalkMode.Swim => "SWIM",
                VmGothicEnums.WalkMode.Dive => "DIVE",
                _ => throw new ArgumentOutOfRangeException(nameof(walkMode), walkMode, null)
            };
        }

        /// <summary>
        /// Animation names carry these weapon prefixes (e.g. s_1hRun, t_2hRunTurnL, s_MagWalk).
        /// The WeaponState enum names (W1H, W2H, Mage) do not match the names inside the .mds files.
        /// </summary>
        public static string GetWeaponAnimationPrefix(VmGothicEnums.WeaponState weaponState)
        {
            return weaponState switch
            {
                VmGothicEnums.WeaponState.NoWeapon => "",
                VmGothicEnums.WeaponState.Fist => "FIST",
                VmGothicEnums.WeaponState.W1H => "1H",
                VmGothicEnums.WeaponState.W2H => "2H",
                VmGothicEnums.WeaponState.Bow => "BOW",
                VmGothicEnums.WeaponState.CBow => "CBOW",
                VmGothicEnums.WeaponState.Mage => "MAG",
                _ => throw new ArgumentOutOfRangeException(nameof(weaponState), weaponState, null)
            };
        }

        /// <summary>
        /// The jump back of a fight mode (OpenGothic Anim::MoveBack): the parade jump of the fists or the drawn melee
        /// weapon (T_FISTPARADEJUMPB, T_1HPARADEJUMPB, T_2HPARADEJUMPB), otherwise the plain T_JUMPB: bow, crossbow,
        /// magic, and NoWeapon (AI_Dodge of G1's orcs and monsters, which have no parade jump). A fight without a weapon
        /// is a fist fight - the fight AI's jump back passes Fist for it (Attack).
        /// </summary>
        public static string GetJumpBackAnimationName(VmGothicEnums.WeaponState weaponState)
        {
            return weaponState is VmGothicEnums.WeaponState.Fist or VmGothicEnums.WeaponState.W1H or
                VmGothicEnums.WeaponState.W2H
                ? $"T_{GetWeaponAnimationPrefix(weaponState)}PARADEJUMPB"
                : "T_JUMPB";
        }

        /// <summary>
        /// How far (m, horizontal root motion) and how long (s) an animation of a model moves it. false when it
        /// doesn't exist or doesn't move.
        /// </summary>
        public bool TryGetRootMotion(string animName, string mdsBase, MdsOverlayStack overlays, out float meters,
            out float seconds)
        {
            var track = GetTrack(animName, mdsBase, overlays);
            seconds = track?.Duration ?? 0f;
            var speed = track == null ? 0f : new Vector2(track.MovementSpeed.x, track.MovementSpeed.z).magnitude;
            meters = speed * seconds;
            return meters > 0f && seconds > 0f;
        }

        private static string GetMoveAnimationName(string weaponStateString, VmGothicEnums.WalkMode walkMode, string walkModeString)
        {
            // Swimming and diving have no walk loop - forward movement is a dedicated F animation without weapon variants.
            if (walkMode is VmGothicEnums.WalkMode.Swim or VmGothicEnums.WalkMode.Dive)
                return $"S_{walkModeString}F";

            return $"{GetIdleAnimationName(weaponStateString, walkModeString)}L";
        }

        /// <summary>
        /// Will be reused. Therefore, it's a separate method.
        /// </summary>
        private static string GetIdleAnimationName(string weaponStateString, string walkModeString)
        {
            return $"S_{weaponStateString}{walkModeString}";
        }
    }
}

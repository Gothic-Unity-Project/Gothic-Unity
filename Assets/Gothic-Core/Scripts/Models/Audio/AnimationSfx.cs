using UnityEngine;

namespace Gothic.Core.Models.Audio
{
    /// <summary>
    /// What an animation sound event (*eventSFX, *eventSFXGrnd) plays with, decided by AudioService.GetAnimationSfx().
    /// Nothing to play if Clip is null (footsteps off, no sound by that name).
    /// </summary>
    public readonly struct AnimationSfx
    {
        /// <summary>The sound to play, null if there is none.</summary>
        public readonly AudioClip Clip;
        /// <summary>Gothic's volume of the picked sound (0..1).</summary>
        public readonly float Volume;
        /// <summary>Range in which the sound is audible, in meters.</summary>
        public readonly float RangeMeters;
        /// <summary>A footstep: plays as a one-shot on top of other sounds instead of as the source's clip.</summary>
        public readonly bool IsStep;

        public AnimationSfx(AudioClip clip, float volume, float rangeMeters, bool isStep)
        {
            Clip = clip;
            Volume = volume;
            RangeMeters = rangeMeters;
            IsStep = isStep;
        }
    }
}

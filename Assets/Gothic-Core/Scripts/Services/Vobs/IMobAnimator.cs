using Gothic.Core.Models.Animations;

namespace Gothic.Core.Services.Vobs
{
    /// <summary>
    /// Plays a mob's own animations (the MobAnimator adapter on the mob). MobAnimationService decides what to play and
    /// gets it from IMobAnimatorFactory. It only plays: who uses the mob is the NPCs' state, the service asks that.
    /// Docs/mobs.md.
    /// </summary>
    public interface IMobAnimator
    {
        /// <summary>
        /// The mob state the animation is in or plays towards. 0 while the mob rests.
        /// </summary>
        int State { get; }

        /// <summary>
        /// A transition plays (e.g. T_S0_2_S1, a pillar falling) - the mob can't be used meanwhile, like in the engine.
        /// </summary>
        bool IsInTransition { get; }

        /// <summary>
        /// Plays the transition into the state (e.g. T_S0_2_S1), then its loop (S_S1). Either may be null: without a
        /// loop the mob rests in the transition's last pose (a lever stays down).
        /// </summary>
        void Play(int state, AnimationTrack transition, AnimationTrack loop);

        /// <summary>
        /// Lets a running transition end, plays the transition back (e.g. T_S1_2_S0, may be null) and rests. Its
        /// particles fade out.
        /// </summary>
        void PlayBackAndStop(AnimationTrack backTransition);

        /// <summary>
        /// Stops whatever plays and shows the last frame of the track (e.g. S_S1) at once, without sounds or particles:
        /// the pose of a mob's state after a load. A null track only sets the state.
        /// </summary>
        void ShowPose(int state, AnimationTrack poseTrack);
    }
}

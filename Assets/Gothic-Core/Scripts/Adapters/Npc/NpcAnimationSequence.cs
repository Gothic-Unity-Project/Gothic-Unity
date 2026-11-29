using UnityEngine;

namespace Gothic.Core.Adapters.Npc
{
    /// <summary>
    /// Animations played on an NPC one after another, each for its own duration - a landing (NpcJumpFall) or a climb
    /// (NpcLedgeClimb). Animations the model doesn't have are skipped. Can't move any more (died, swimming): the rest
    /// plays none of them (the death's or swimming's animations take over), the time still runs to the end.
    /// </summary>
    internal class NpcAnimationSequence
    {
        private readonly NpcMoveBody _body;

        public NpcAnimationSequence(NpcMoveBody body)
        {
            _body = body;
        }

        public string[] Animations { get; private set; }

        /// <summary>
        /// s per animation, 0 for one the model doesn't have.
        /// </summary>
        public float[] Durations { get; private set; }

        /// <summary>
        /// The animation playing now; Animations.Length when all are done.
        /// </summary>
        public int Index { get; private set; }

        /// <summary>
        /// s since the current animation began.
        /// </summary>
        public float AnimationTime { get; private set; }

        /// <summary>
        /// s since the sequence began.
        /// </summary>
        public float Elapsed { get; private set; }

        /// <summary>
        /// s the whole sequence lasts - the sum of the animations, a climb may set its own.
        /// </summary>
        public float Duration { get; set; }

        public bool IsDone => Elapsed >= Duration;

        /// <summary>
        /// 0..1 of Duration.
        /// </summary>
        public float Progress => Mathf.Clamp01(Elapsed / Duration);

        public void Start(string[] animations)
        {
            Animations = animations;
            Durations = new float[animations.Length];
            Duration = 0f;
            for (var i = 0; i < animations.Length; i++)
            {
                Durations[i] = _body.HasTrack(animations[i])
                    ? _body.Animations.GetAnimationDuration(animations[i])
                    : 0f;
                Duration += Durations[i];
            }

            Index = -1;
            AnimationTime = 0f;
            Elapsed = 0f;
            Next();
        }

        public void Tick(float deltaTime)
        {
            Elapsed += deltaTime;
            AnimationTime += deltaTime;
            if (Index < Animations.Length && AnimationTime >= Durations[Index])
                Next();
        }

        /// <summary>
        /// Stops the animation playing now - the sequence is over.
        /// </summary>
        public void Stop()
        {
            if (Animations != null && Index >= 0 && Index < Animations.Length)
                _body.Animations.StopAnimation(Animations[Index]);
            Animations = null;
        }

        private void Next()
        {
            if (Index >= 0 && Index < Animations.Length)
                _body.Animations.StopAnimation(Animations[Index]);

            Index++;
            AnimationTime = 0f;
            while (Index < Animations.Length && Durations[Index] <= 0f)
                Index++;

            // Can't move any more: the move ends without our animations (the death's or swimming's play).
            if (Index < Animations.Length && _body.CanMove())
                _body.Animations.PlayAnimation(Animations[Index]);
        }
    }
}

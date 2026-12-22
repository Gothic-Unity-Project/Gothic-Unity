using Gothic.Core.Models.Container;
using JetBrains.Annotations;
using UnityEngine;

namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// One NPC's walk progress against obstacles (NpcWalkObstacleDomain): the last progress sample, the slide it walks
    /// along an obstacle, its tries at one spot, where it gave up and the door ahead. Kept on the NPC
    /// (NpcProperties.WalkBlock), not in the walk action: the fight's run is a new action every half second. Not saved -
    /// a loaded NPC walks on fresh.
    /// </summary>
    public class NpcWalkBlock
    {
        // The last frame a walk asked (a gap: it stood meanwhile, the sampling starts over).
        public float LastTickTime = float.MinValue;
        public float SampleTime;
        public Vector3 SamplePosition;
        // No samples until then: a new slide turns and speeds up first.
        public float SettleUntil = float.MinValue;

        // Walking along an obstacle (the engine's bounce): this heading until SlideUntil, no turn to the target.
        public float SlideUntil = float.MinValue;
        public Vector3 SlideDirection;

        // Blocks at one spot: after a few the NPC gives up there.
        public int Tries;
        public Vector3 TriesOrigin;
        public float TriesUntil = float.MinValue;

        // Gave up: the NPC stands here while the same kind of walk still wants to go this way (until StopUntil).
        public float StopUntil = float.MinValue;
        public Vector3 StopPosition;
        public Vector3 StopDirection;
        public NpcGoToHint StopHint;

        // Blocked with nothing in front (another NPC, deep water): logged again only after this.
        public float NextUnknownBlockLogTime = float.MinValue;

        // A door ahead (the last door probe, a few times a second) and where its leaf was hit.
        public float NextDoorProbeTime = float.MinValue;
        [CanBeNull] public VobContainer DoorAhead;
        public Vector3 DoorAheadPoint;
        // The closed door the NPC stopped at: it walks again once the door is open. The door's PERC_MOVEMOB is sent
        // again only after DoorEventUntil.
        [CanBeNull] public VobContainer StopDoor;
        public float DoorEventUntil = float.MinValue;

        public bool IsSliding(float now) => now < SlideUntil;
    }
}

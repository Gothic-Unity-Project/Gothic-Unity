using Gothic.Core.Models.Container;
using Gothic.Core.Extensions;
using UnityEngine;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class TurnToNpc : AbstractRotateAnimationAction
    {
        private int OtherId => Action.Int0;
        private int OtherIndex => Action.Int1;

        public TurnToNpc(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
            PlayAnimation = true;
        }

        // A fight turn (Float0 = tolerance, NpcAiService.ExtAiTurnToNpcInFight): done once the target is in focus, and
        // never longer than _fightTurnMaxSeconds - a scavenger circling Ratford kept him turning forever, he never hit.
        private const float _fightTurnMaxSeconds = 2f;

        protected override float FinishAngle => Action.Float0 > 0f ? Action.Float0 : base.FinishAngle;

        protected override float MaxSeconds => Action.Float0 > 0f ? _fightTurnMaxSeconds : base.MaxSeconds;

        /// <summary>
        /// Whom the NPC looks at from now on if he is in a dialog.
        /// </summary>
        protected virtual Transform DialogLookAt => Action.Instance0?.GetUserData()?.PrefabProps?.Head;

        public override void Start()
        {
            if (PrefabProps.AnimationHeadHandler != null)
                PrefabProps.AnimationHeadHandler.ChangeDialogLookAt(DialogLookAt);
            base.Start();
        }

        protected override Quaternion GetRotationDirection()
        {
            var destinationTransform = Action.Instance0.GetUserData().Go.transform;
            // var temp = destinationTransform.position - NpcGo.transform.position;
            // return Quaternion.LookRotation(temp, Vector3.up);
            // }
            var direction = destinationTransform.position - NpcGo.transform.position;

            // Ensure the direction only affects horizontal rotation (Y-axis)
            direction.y = 0;

            // Check if the direction vector is not zero, to prevent zero-length rotation issues
            if (direction.sqrMagnitude > 0.0001f)
            {
                // Return the rotation required to face the player, constrained to the Y-axis
                return Quaternion.LookRotation(direction, Vector3.up);
            }
            else
            {
                // If the player is directly at the same position, maintain the current rotation
                return NpcGo.transform.rotation;
            }
        }

        protected override void AnimationEnd()
        {
            base.AnimationEnd();

            IsFinishedFlag = false;
        }
    }
}

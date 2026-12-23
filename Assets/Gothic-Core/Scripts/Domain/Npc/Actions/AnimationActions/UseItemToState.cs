using Gothic.Core.Logging;
using Gothic.Core.Models.Container;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class UseItemToState : AbstractAnimationAction
    {
        private const string _animationScheme = "T_{0}_{1}_2_{2}";

        private int ItemToUse => Action.Int0;
        private int DesiredState => Action.Int1;


        public UseItemToState(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        /// <summary>
        /// The step from one item state to the next (-1 = standing): T_POTION_STAND_2_S0, T_POTION_S0_2_S1, ...
        /// </summary>
        public static string GetTransitionAnimation(string schemeName, int current, int next)
        {
            var oldState = current == -1 ? "STAND" : $"S{current}";
            var newState = next == -1 ? "STAND" : $"S{next}";
            return string.Format(_animationScheme, schemeName, oldState, newState);
        }

        public override void Start()
        {
            PlayTransitionAnimation();
        }

        private void PlayTransitionAnimation()
        {
            int current = Props.ItemAnimationState;
            int target = DesiredState;
            int step = (target > current) ? 1 : -1;
            
            var item = VmCacheService.TryGetItemData(ItemToUse);

            // Nothing to play (already there, or not an item): done - it waited
            // for an animation end that never came and the NPC froze for good (Lukis after a fight, ZS_HealSelf).
            if (current == target || item == null)
            {
                if (item == null)
                    Logger.LogWarning($"[UseItemToState] {NpcInstance.GetName(ZenKit.Daedalus.NpcNameSlot.Slot0)}: " +
                                      $"item {ItemToUse} unknown - skipped", LogCat.Animation);
                IsFinishedFlag = true;
                return;
            }

            while (current != target)
            {
                int next = current + step;

                var animationName = GetTransitionAnimation(item.SchemeName, current, next);

                bool animationFound = PrefabProps.AnimationSystem.PlayAnimation(animationName);

                if (animationFound)
                {
                    Props.ItemAnimationState = next;
                    if (step > 0)
                    {
                        Props.HasItemEquipped = true;
                        Props.CurrentItem = ItemToUse;
                    }
                    else
                    {
                        Props.HasItemEquipped = false;
                        Props.CurrentItem = -1;
                    }
                    ActionEndEventTime = PrefabProps.AnimationSystem.GetAnimationDuration(animationName);
                    return; // Let animation end event continue the transition
                }

                // If we can't play the transition animation, try jumping to the next possible state
                current = next;
            }

            // If we exited the while loop, we couldn't find any animation along the path
            // Just set to target state and log a warning
            Props.ItemAnimationState = target;
            if (step > 0)
            {
                Props.HasItemEquipped = true;
                Props.CurrentItem = ItemToUse;
            }
            else
            {
                Props.HasItemEquipped = false;
                Props.CurrentItem = -1;
            }
            Logger.LogWarningEditor($"No animation found for transition from {Props.ItemAnimationState} to {DesiredState} for item {ItemToUse}. Forced state update.",LogCat.Animation);
            IsFinishedFlag = true;
        }

        protected override void AnimationEnd()
        {
            base.AnimationEnd();

            if (Props.ItemAnimationState == DesiredState)
            {
                return;
            }

            PlayTransitionAnimation();

            IsFinishedFlag = false;
        }
    }
}

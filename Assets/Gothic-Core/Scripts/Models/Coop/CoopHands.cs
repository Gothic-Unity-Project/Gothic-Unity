namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// What a player has in his hands: the item instance name and the spell effect name per hand (null: none).
    /// </summary>
    public class CoopHands
    {
        public string LeftItem;
        public string LeftSpell;
        public string RightItem;
        public string RightSpell;

        public void Clear()
        {
            LeftItem = null;
            LeftSpell = null;
            RightItem = null;
            RightSpell = null;
        }

        public bool IsSameAs(CoopHands other)
        {
            return LeftItem == other.LeftItem && LeftSpell == other.LeftSpell && RightItem == other.RightItem &&
                   RightSpell == other.RightSpell;
        }

        public void CopyFrom(CoopHands other)
        {
            LeftItem = other.LeftItem;
            LeftSpell = other.LeftSpell;
            RightItem = other.RightItem;
            RightSpell = other.RightSpell;
        }
    }
}

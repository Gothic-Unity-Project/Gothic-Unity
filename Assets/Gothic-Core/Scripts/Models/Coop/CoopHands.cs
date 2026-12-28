namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// What a player has in his hands: the item instance name and the spell effect name per hand (null: none),
    /// whether a torch burns there, and whether his Light spell is on.
    /// </summary>
    public class CoopHands
    {
        public string LeftItem;
        public string LeftSpell;
        public bool IsLeftTorchBurning;
        public string RightItem;
        public string RightSpell;
        public bool IsRightTorchBurning;
        public bool IsLightSpellOn;

        public void Clear()
        {
            LeftItem = null;
            LeftSpell = null;
            RightItem = null;
            RightSpell = null;
            IsLeftTorchBurning = false;
            IsRightTorchBurning = false;
            IsLightSpellOn = false;
        }

        public bool IsSameAs(CoopHands other)
        {
            return LeftItem == other.LeftItem && LeftSpell == other.LeftSpell && RightItem == other.RightItem &&
                   RightSpell == other.RightSpell && IsLeftTorchBurning == other.IsLeftTorchBurning &&
                   IsRightTorchBurning == other.IsRightTorchBurning && IsLightSpellOn == other.IsLightSpellOn;
        }

        public void CopyFrom(CoopHands other)
        {
            LeftItem = other.LeftItem;
            LeftSpell = other.LeftSpell;
            RightItem = other.RightItem;
            RightSpell = other.RightSpell;
            IsLeftTorchBurning = other.IsLeftTorchBurning;
            IsRightTorchBurning = other.IsRightTorchBurning;
            IsLightSpellOn = other.IsLightSpellOn;
        }
    }
}

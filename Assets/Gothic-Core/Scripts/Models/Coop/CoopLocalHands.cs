namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// The local player's held world items as last sent (net ids, -1: none) and the item names.
    /// </summary>
    public class CoopLocalHands
    {
        public int LeftId = -1;
        public int RightId = -1;
        public string LeftItem;
        public string RightItem;
    }
}

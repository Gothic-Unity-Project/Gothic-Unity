namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// What a script tells an NPC to draw: AI_DrawWeapon (Any), AI_ReadyMeleeWeapon, AI_ReadyRangedWeapon, AI_ReadySpell.
    /// </summary>
    public enum WeaponDrawRequest
    {
        Any,
        Melee,
        Ranged,
        Magic
    }
}

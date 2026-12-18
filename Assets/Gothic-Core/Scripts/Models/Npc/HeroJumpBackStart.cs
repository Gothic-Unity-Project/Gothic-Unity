namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// What became of the hero's jump back press (FightService.TryStartHeroJumpBack).
    /// </summary>
    public enum HeroJumpBackStart
    {
        Started,
        // A jump back or its cooldown runs: the press is the jump back's - no jump either.
        OnCooldown,
        // Out of a fight or down: the press is a normal jump.
        NotPossible
    }
}

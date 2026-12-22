namespace Gothic.Core.Models.Npc
{
    /// <summary>
    /// What an NPC walks to - the engine's goto hint (OpenGothic Npc::GoToHint). It decides what the NPC does when it
    /// runs head-on into an obstacle (OpenGothic MoveAlgo::onMoveFailed): only Way and Enemy climb it. The engine's
    /// GT_Point (AI_UseMob's walk) climbs too - ours ignores obstacles, it walks into the mob on purpose.
    /// </summary>
    public enum NpcGoToHint
    {
        // AI_GotoWP, AI_GotoFP, AI_GotoNpc (GT_Way).
        Way,
        // AI_GotoNextFP (GT_NextFp): blocked head-on, the walk ends.
        NextFp,
        // AI_GotoItem (GT_Item).
        Item,
        // The fight's run after the target (GT_Enemy).
        Enemy,
        // AI_Flee (GT_Flee).
        Flee
    }
}

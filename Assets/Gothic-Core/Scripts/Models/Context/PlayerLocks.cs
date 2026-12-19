using System;

namespace Gothic.Core.Models.Context
{
    /// <summary>
    /// Who keeps the player from moving right now. The player moves freely again once every owner unlocked.
    /// </summary>
    [Flags]
    public enum PlayerLocks
    {
        None = 0,
        Loading = 1 << 0,
        Dialog = 1 << 1,
        Seat = 1 << 2,
        Cinema = 1 << 3,
        Knockout = 1 << 4,
        Death = 1 << 5,
        // A spell's state on the hero (sleep, freeze) - HeroSpellStateDomain.
        SpellState = 1 << 6,
        // Lying and getting up after a fall flat (a lying landing) - HeroFallService.
        FallLanding = 1 << 7,
        // The view is at a cutscene camera - CutsceneCameraService.
        Cutscene = 1 << 8,
        // The hero's body plays a script's animation.
        ScriptAnimation = 1 << 9
    }
}

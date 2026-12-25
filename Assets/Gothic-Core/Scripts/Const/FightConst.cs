using Gothic.Core.Services;

namespace Gothic.Core.Const
{
    public static class FightConst
    {
        // The engine's damage types (DAM_INDEX_BARRIER .. DAM_INDEX_FALL) - the index is ZenKit's DamageType.
        public const int DamageTypeCount = 8;

        // NPC_FLAG_IMMORTAL (bit 1 = 2): the NPC takes no damage, but the fight still plays out normally.
        public const int NpcFlagImmortal = 2;

        // Hits right after the knockout don't finish the NPC off: a VR weapon can enter several hitboxes in one swing.
        public const float KnockoutGraceSeconds = 1f;

        // The knocked out hero stands up again after this time.
        public const float HeroKnockoutRecoverySeconds = 10f;

        // Meters above an NPC's feet where a hit or a weapon clash happens: OpenGothic's Npc::centerPosition (feet
        // plus the pose's root height, about 1 m for a human) is the point of both addWeaponHitEffect and the
        // block effect.
        public const float NpcCenterHeight = 1f;

        // An NPC's melee hit lands on a target within this angle (degrees) to each side of its forward
        // (FightService.GetMeleeHitZone).
        public const float NpcMeleeHitMaxAngle = 60f;

        // TODO - G1 only. G2 has different attack actions!
        public static class AttackActions
        {
            // Enemy is doing stuff - (e.g., hero (enemy) is doing something to a Lurker)
            public static string EnemyPrehit = "FA_ENEMY_PREHIT_{0}"; // Enemy attacks me
            public static string EnemyStormPrehit = "FA_ENEMY_STORMPREHIT_{0}"; // Enemy makes a storm attack
            public static string EnemyTurnToHitFocus = "FA_ENEMY_TURNTOHIT_FOCUS_{0}"; // Enemy turns to hit (?). Only visible for Orcs and OrcUndead. But not sure if it's being used in G1.

            // W
            public static string MyWCombo = "FA_MY_W_COMBO_{0}"; // I'm in the combo window
            public static string MyWRunto = "FA_MY_W_RUNTO_{0}"; // I run towards the opponent
            public static string MyWStrafe = "FA_MY_W_STRAFE_{0}"; // I take a hit
            public static string MyWFocus = "FA_MY_W_FOCUS_{0}"; // I have opponent in focus (can hit)
            public static string MyWNoFocus = "FA_MY_W_NOFOCUS_{0}"; // I don't have opponent in focus
            
            // G - Goto range. weaponRange < G-range < weaponRange*3
            // From Daedalus: Gehen-Reichweite (3 * W). Puffer für Fernkämpfer in dem sie zur NK-Waffe wechseln sollten
            public static string MyGCombo = "FA_MY_G_COMBO_{0}"; // I'm in the combo window
            public static string MyGRunto = "FA_MY_G_RUNTO_{0}"; // I run towards the opponent
            public static string MyGStrafe = "FA_MY_G_STRAFE_{0}"; // I take a hit
            public static string MyGFocus = "FA_MY_G_FOCUS_{0}"; // I have opponent in focus (can hit)
            
            // FK - ranged attack
            // Ranged attack distance (FK > weaponRange *3)
            // From Daedalus: FK - Fernkampf-Reichweite (30m)
            public static string MyGFkNoFocus = "FA_MY_G_FK_NOFOCUS_{0}"; // I have opponent NOT in focus (also applies to G-distance!)
            public static string MyFkFocus = "FA_MY_FK_FOCUS_{0}"; // I have opponent in focus

            // FK Far - ranged attack far (difference to FK: Ranged weapon equipped)
            // Only:
            // 1. Ranged attack distance (FK far > weaponRange *3 < 30m) and
            // 2. NPC/Monster is in ranged attack mode (bow etc.)
            public static string MyFkFocusFar = "FA_MY_FK_FOCUS_FAR_{0}"; // I have opponent in focus
            public static string MyFkNoFocusFar = "FA_MY_FK_NOFOCUS_FAR_{0}"; // I have opponent NOT in focus
        }

        // OpenGothic constants.h:137 MaxMagRange (3500 cm, "from Focus_Ranged"): a spell's weapon range
        // (FightAlgo::weaponRange, fightalgo.cpp:359-360) and how far it flies before it can't hit any more
        // (DamageCalculator::rangeDamage, damagecalculator.cpp:62). A mage farther away gives up (Attack.cs).
        public const float MaxMagRangeMeters = 35f;
        // OpenGothic constants.h:136 MaxBowRange (4500 cm): an arrow's hit chance falls to 0 here
        // (damagecalculator.cpp:74-78). The bow's weapon range is the game's reference range instead
        // (ReferenceBowRangeG1/G2, IContextRangedCombatService.HitChanceReferenceRange).
        public const float MaxBowRangeMeters = 45f;

        // A VR swing counts as the hero's "prehit" this long - an attack
        // animation's time before its hit frame (DEF_OPT_FRAME).
        public const float HeroPrehitSeconds = 0.4f;
        // The hero's reach for the prehit check (the engine: the attacker's weapon range) - a swung sword plus a step.
        public const float HeroPrehitRangeMeters = 3f;
        // OpenGothic FightAlgo: isInFocusAngle 30 degrees, isInJumpBackAngle 90 degrees.
        public const float FocusAngle = 30f;
        public const float JumpBackAngle = 90f;
        // The hero's jump back when its animation has no root motion (m, s) - about T_1HPARADEJUMPB's.
        public const float HeroJumpBackFallbackMeters = 1f;
        public const float HeroJumpBackFallbackSeconds = 0.4f;
        // Pause after a jump back before the next one: jump backs can't be chained into a run backwards.
        public const float HeroJumpBackCooldownSeconds = 0.5f;
        // A hit from within this angle comes from the front (OpenGothic takeDamage: lastHitType) - the stumble steps back.
        public const float FrontHitAngle = 90f;
        // The hero's facing in VR is his head, which turns more than a body - a bit more room than the engine's 30.
        public const float HeroFocusAngle = 45f;

        // Friendly fire of the hero's melee (FriendlyFireDomain,
        // Docs/adr/2026-12-22-vr-friendly-fire-companions-only.md). In a fight a hit on his companion or summon is a
        // bump of this much damage (never the last hit point).
        public const int FriendlyFireBumpDamage = 1;
        // A bump's hit sound, quieter than a hit.
        public const float FriendlyFireBumpVolume = 0.4f;
        // The third hit on the same companion within this time is deliberate: it hits fully from then on.
        public const int FriendlyFireDeliberateHits = 3;
        public const float FriendlyFireDeliberateSeconds = 5f;
        // A fight goes on while the hero's side traded a hit with an NPC not on it this long ago...
        public const float FriendlyFireFightMemorySeconds = 10f;
        // ...or an NPC in its attack state this close to the hero fights the hero's side.
        public const float FriendlyFireFightRadiusMeters = 15f;

        // A VR crossbow is shot with one hand by a trained crossbowman only: talent skill "master" (G1/mods) or this
        // crossbow percentage (G2 hitchance). Two hands otherwise.
        public const int CrossbowMasterSkill = 2;
        public const int OneHandedCrossbowPercent = 60;
    }
}

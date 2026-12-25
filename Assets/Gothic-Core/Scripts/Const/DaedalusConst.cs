namespace Gothic.Core.Const
{
    public class DaedalusConst
    {
        public static string SoundDrawMetal = "DRAWSOUND_ME.WAV";
        public static string SoundDrawWood =  "DRAWSOUND_WO.WAV";
        public static string SoundUndrawMetal = "UNDRAWSOUND_ME.WAV";
        public static string SoundUndrawWood =  "UNDRAWSOUND_WO.WAV";
        
        // Guilds
        public static string GuildValuesInstance = "GIL_Values";
        public static string GuildMaxValue = "GIL_MAX";
        public static string GuildHumanAttitudesSize = "TAB_ANZAHL";
        public static string GuildHumanAttitudesArray = "GIL_ATTITUDES";

        // AI states the engine treats specially - Docs/adr/2026-10-31-npc-perceptions.md
        // Guide/follow states sense a lagging hero (G1 ZS_GuidePC/ZS_FollowPC, G2 ZS_Guide_Player/ZS_Follow_Player).
        public static readonly string[] EscortStatePrefixes = { "ZS_GUIDE", "ZS_FOLLOW" };
        // States in which the NPC looks away from the hero on purpose (decision 5: forgets the temp attitude).
        public static readonly string[] LookingAwayStates = { "ZS_TURNAWAY" };

        // AI states of a downed NPC (knockout, magic sleep, death) - and a frozen one, which isn't down.
        public const string ZsUnconscious = "ZS_UNCONSCIOUS";
        public const string ZsMagicSleep = "ZS_MAGICSLEEP";
        public const string ZsMagicFreeze = "ZS_MAGICFREEZE";
        public const string ZsDead = "ZS_Dead";
        public const string ZsDeadLoop = "ZS_Dead_Loop";

        // Animations of a downed NPC: falling unconscious, lying there, getting up, lying dead.
        // Dialog gestures of an NPC while he talks: T_DIALOGGESTURE_01, 02, ... (the count differs per game).
        public const string DialogGesturePrefix = "T_DIALOGGESTURE_";
        public const string AniStandToWounded = "T_Stand_2_Wounded";
        public const string AniWounded = "S_Wounded";
        public const string AniWoundedToStand = "T_Wounded_2_Stand";
        public const string AniDeadB = "S_DEADB";
        // G1 crawler queen, harpy and meatbug have no S_DEADB, only S_DEAD.
        public const string AniDead = "S_DEAD";

        // Swimming (idle, forward, backward) - only models with these can swim.
        public const string AniSwim = "S_SWIM";
        public const string AniSwimForward = "S_SWIMF";
        public const string AniSwimBack = "S_SWIMB";

        // Sliding down a slope, facing downhill and backwards (SlopeSlideDomain.GetAnimation).
        public const string AniSlide = "S_SLIDE";
        public const string AniSlideBack = "S_SLIDEB";

        // Ammunition an NPC shoots when its inventory names none of the bow's/crossbow's munition (G1, G2).
        public static readonly string[] FallbackArrowInstances = { "ItAmArrow", "ItRw_Arrow" };
        public static readonly string[] FallbackBoltInstances = { "ItAmBolt", "ItRw_Bolt" };

        // Daedalus symbols the C# side reads (constants, instances, script functions), by their script name.
        public const string SpellFxInstanceNames = "spellFXInstanceNames";
        public const string SpellBad = "SPELL_BAD";
        // C_Spell.targetCollectType bit of a spell aimed at doors and chests - The Chronicles Of Myrtana's (128: the
        // pick-lock spell), vanilla Gothic has none.
        public const string TargetTypeMob = "TARGET_TYPE_MOB";
        public const string AivEnemyOverride = "AIV_ENEMYOVERRIDE";
        public const string AivLastHitByRangedWeapon = "AIV_LASTHITBYRANGEDWEAPON";
        public const string AivPartyMember = "AIV_PARTYMEMBER";
        public const string AivMmPartyMember = "AIV_MM_PARTYMEMBER";
        public const string NpcTalentMage = "NPC_TALENT_MAGE";
        public const string NpcAttackFinishDistance = "NPC_ATTACK_FINISH_DISTANCE";
        public const string DamCriticalMultiplier = "DAM_CRITICAL_MULTIPLIER";
        public const string GuildMinecrawler = "GIL_MINECRAWLER";
        public const string FaiMinecrawler = "FAI_MINECRAWLER";
        public const string GuildSeparatorHuman = "GIL_SEPERATOR_HUM";
        public const string GuildSeparatorOrc = "GIL_SEPERATOR_ORC";
        public const string ZsAttackLoop = "ZS_ATTACK_LOOP";
        public const string ZsAttack = "ZS_ATTACK";
        public const string ZsMmAttack = "ZS_MM_ATTACK";
        public const string BMmReactToOthersDamage = "B_MM_REACTTOOTHERSDAMAGE";
        public const string BAddFightSkill = "B_AddFightSkill";
        public const string GCanNotCast = "G_CanNotCast";
        public const string GCanNotUse = "G_CanNotUse";
        public const string PlayerPlunderIsEmpty = "player_plunder_is_empty";
        // The Chronicles Of Myrtana 2.0 (Gothic 2 mod): traders and the hero's party members can't be robbed.
        public const string CIsUnlootable = "C_ISUNLOOTABLE";

        // "12 Items received!" message of B_GiveInvItems (PrintItemsTaken): text, Y position and display time.
        // G1 name first, G2 name second.
        public const string StrMessageItemTakenG1 = "_STR_MESSAGE_ITEM_TAKEN";
        public const string StrMessageItemTakenG2 = "PRINT_ItemErhalten";
        public const string StrMessageItemsTakenG1 = "_STR_MESSAGE_ITEMS_TAKEN";
        public const string StrMessageItemsTakenG2 = "PRINT_ItemsErhalten";
        public const string YPosMessageTakenG1 = "_YPOS_MESSAGE_TAKEN";
        public const string YPosMessageTakenG2 = "YPOS_ItemTaken";
        public const string TimeMessageTakenG1 = "_TIME_MESSAGE_TAKEN";
        // Font of the on-screen message.
        public const string FontMessage = "FONT_OLD_10_WHITE.TGA";

        // The Chronicles Of Myrtana (a Gothic 2 mod): people jump off the burning ship with it.
        public const string AniCutsceneJumpStart = "T_CUTSCENEJUMP_START";

        // Vanilla G1/G2 END entries of a dialog: nr = 999, description = DIALOG_ENDE.
        public const int DialogExitInfoNr = 999;
        public const string DialogExitDescription = "DIALOG_ENDE";

        // The Chronicles Of Myrtana (a Gothic 2 mod): starts a scene that is a chain of events (people walk and talk,
        // the next cutscene camera starts).
        public const string CutsceneStartFunc = "CUTSCENE_START";

        // Spell_ProcessMana / Spell_ProcessMana_Release return values (spells_params.d SPL_*).
        public const int SplSendCast = 2;
        public const int SplSendStop = 3;
        public const int SplNextLevel = 4;

        // C_NPC.attribute[ATR_INDEX_MAX]: hit points, their max, mana, its max, strength, dexterity, regeneration.
        public const int AttributeCount = 8;

        public static class Svm
        {
            // SVM keys the engine's oCMobLockable::CanOpen uses (output via DialogService.HeroSaySvm / OutputSvm).
            public const string PickLockOrKeyMissing = "$PICKLOCKORKEYMISSING";
            public const string KeyMissing = "$KEYMISSING";
            public const string PickLockMissing = "$PICKLOCKMISSING";
            public const string NeverOpen = "$NEVEROPEN";
            public const string NeedKey = "$NEEDKEY";
            public const string NoMorePicks = "$NOMOREPICKS";
            public const string DoesntWork = "$DOESNTWORK";
        }
    }
}

using System;
using System.Collections.Generic;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Models.Achievements;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Context;
using Gothic.Core.Models.Dialog;
using Gothic.Core.Models.Doc;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Models.Movement;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Trade;
using Gothic.Core.Models.UI;
using Gothic.Core.Models.Vm;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Vobs;

namespace Gothic.Core
{
    /// <summary>
    /// Loading/Unloading order of scenes:
    /// https://github.com/Gothic-Unity-Project/Gothic-Unity/blob/main/Docs/development/diagrams/SceneLoading.drawio.png
    /// </summary>
    public static class GlobalEventDispatcher
    {
        // We need to ensure, that other modules will register themselves based on current Control+GameMode setting.
        // Since we can't call them (e.g. Flat/VR) directly, we need to leverage this IoC pattern.
        public static readonly UnityEvent<Controls> RegisterControlsService = new();
        public static readonly UnityEvent<GameVersion> RegisterGameVersionService = new();

        // Events are named in order of execution during a normal game play.
        public static readonly UnityEvent PlayerSceneLoaded = new();
        public static readonly UnityEvent ZenKitBootstrapped = new();
        public static readonly UnityEvent MainMenuSceneLoaded = new();
        public static readonly UnityEvent LoadingSceneLoaded = new();
        public static readonly UnityEvent WorldSceneLoaded = new();

        // AI_Teleport moves the hero (a teleport spell) - VR: the held items go into the backpack first.
        public static readonly UnityEvent HeroScriptTeleporting = new();

        public static readonly UnityEvent<DateTime> GameTimeSecondChangeCallback = new();
        public static readonly UnityEvent<DateTime> GameTimeMinuteChangeCallback = new();
        public static readonly UnityEvent<DateTime> GameTimeHourChangeCallback = new();

        /// <summary>
        /// The game time jumped while a world runs (Wld_SetTime: the hero slept, a night with Nadja; Marvin's
        /// "set time"). Not raised while a world loads (its STARTUP_* scripts set the time).
        /// </summary>
        public static readonly UnityEvent GameTimeSkipped = new();

        public static readonly UnityEvent<GameObject> MusicZoneEntered = new();
        public static readonly UnityEvent<GameObject> MusicZoneExited = new();

        /// <summary>
        /// Another music zone plays (MusicDomain): its VOB name (e.g. "SILBACH_VIL"), the world's default zone's when
        /// the hero is in none. Raised at a world's start too. The Chronicles Of Myrtana's scripts hook the engine's
        /// theme change (VmEngineCallDomain).
        /// </summary>
        public static readonly UnityEvent<string> MusicZoneChanged = new();
        public static readonly UnityEvent<string, string> LevelChangeTriggered = new();
        
        public static readonly UnityEvent GothicInisInitialized = new();
        public static readonly UnityEvent<string, object> PlayerPrefUpdated = new();
        
        // The running game is replaced (new game or loaded save). VM, hero and world still exist. Called before
        // LoadGameStart, which creates the new VM.
        public static readonly UnityEvent UnloadGameStart = new();
        public static readonly UnityEvent LoadGameStart = new();

        // The current world's runtime state is stored into its world data: before a save game is written (true) and
        // before we leave the world (false). E.g. VR decides which items are part of the world or inventory.
        public static readonly UnityEvent<bool> StoreWorldStateStart = new();
        
        
        public static readonly UnityEvent<NpcContainer, NpcLoader, bool, bool> NpcMeshCullingChanged = new();
        public static readonly UnityEvent<GameObject> VobMeshCullingChanged = new();

        /// <summary>
        /// A plain mob with a focus name (VmCacheService.IsNamedPlainMob: signposts, shop signs, graves) got its mesh,
        /// once per world load when it's first seen. VobContainer - the mob's own, GameObject - its mesh root.
        /// Raised by VobInitializerDomain. VR makes it hoverable to show the name.
        /// </summary>
        public static readonly UnityEvent<VobContainer, GameObject> NamedMobBuilt = new();

        public static readonly UnityEvent<INpc> CreateNpc = new();

        /// <summary>
        /// An item was put into the loaded world (Wld_InsertItem) - it lies there like the world's own items.
        /// Raised by VobService.ExtWldInsertItem.
        /// </summary>
        public static readonly UnityEvent<IVirtualObject> WorldItemInserted = new();

        /// <summary>
        /// Plays a Bink video in the platform's cinema (VR: VRCinema). Several calls in a row are queued.
        /// Sources: PlayVideo/PlayVideoEx from Daedalus (chapter videos, G1 ending "Extro.bik") and the logo videos.
        /// string = video file name or path.
        /// </summary>
        public static readonly UnityEvent<string> PlayVideo = new();

        /// <summary>
        /// The cinema opened for the first of the queued videos - the world is paused until VideoPlaybackFinished.
        /// </summary>
        public static readonly UnityEvent VideoPlaybackStarted = new();

        /// <summary>
        /// All queued videos are played (or skipped) and the cinema is closed again.
        /// </summary>
        public static readonly UnityEvent VideoPlaybackFinished = new();

        /// <summary>
        /// One of the world's cutscene cameras (zCCSCamera) starts / ends (CutsceneCameraService). string = its name.
        /// </summary>
        public static readonly UnityEvent<string> CutsceneCameraStarted = new();
        public static readonly UnityEvent<string> CutsceneCameraEnded = new();
        // After CutsceneCameraEnded: the player skipped it.
        public static readonly UnityEvent<string> CutsceneCameraSkipped = new();

        /// <summary>
        /// A script wants the hero to play an animation (AI_PlayAni on him). string = its name. The VR hero has no
        /// AnimationSystem: VRHeroBody routes it - whole-body ones to VrHeroDownPose, else VrHeroScenePose while a
        /// cutscene camera shows him.
        /// </summary>
        public static readonly UnityEvent<string> HeroAnimationRequested = new();
        // AI_Wait on the hero (seconds) - between his animations above.
        public static readonly UnityEvent<float> HeroWaitRequested = new();

        /// <summary>
        /// A script draws the hero's weapon (AI_DrawWeapon, AI_ReadyMeleeWeapon, AI_ReadyRangedWeapon, AI_ReadySpell),
        /// raised when it's its turn among the dialog lines (HeroScriptActionDomain). ItemInstance: the equipped weapon
        /// to draw, null for fists and magic. WeaponState: the fight mode he ends in. VR: into the VR hand, or his
        /// body draws it while a cutscene camera shows him.
        /// </summary>
        public static readonly UnityEvent<ItemInstance, VmGothicEnums.WeaponState> HeroWeaponDrawRequested = new();
        // AI_RemoveWeapon / AI_UnreadySpell on the hero, at its turn like the draw above.
        public static readonly UnityEvent HeroWeaponRemoveRequested = new();
        /// <summary>
        /// VR: a draw or remove above went to the hero's body, as a cutscene camera shows him (raised by
        /// VrHeroScriptWeaponService, the one listener deciding hand or body). ItemInstance: the weapon drawn (null:
        /// fists, magic, sheathed). WeaponStates: the fight mode of the body's draw before and now (NoWeapon: none).
        /// </summary>
        public static readonly UnityEvent<ItemInstance, VmGothicEnums.WeaponState, VmGothicEnums.WeaponState>
            HeroSceneWeaponChanged = new();
        // The hero says a line (float = its seconds) / it ended or was cut off. One said on the side (AI_OutputSVM)
        // only has its seconds.
        public static readonly UnityEvent<float> HeroLineStarted = new();
        public static readonly UnityEvent HeroLineEnded = new();

        /// <summary>
        /// The subtitles of a speaker (NPC or hero) show a line / show it no more. Raised by the subtitles themselves,
        /// not while the player turned them off. string = the line.
        /// </summary>
        public static readonly UnityEvent<NpcContainer, string> SubtitlesShown = new();
        public static readonly UnityEvent<NpcContainer> SubtitlesHidden = new();

        
        // Fight events

        /// <summary>
        /// HINT: Left/Right have other values than Gothic.VR.Interaction.Models.VrHandSide (Left=0, Right=1).
        /// Map them with VrHandSideExtensions, never cast.
        /// </summary>
        public enum HandSide
        {
            None  = 0,
            Left  = 1,
            Right = 2,
            Both  = 3
        }

        /// <summary>
        /// The hero's weapon attack (VR: a swing, VrWeaponAttackDomain) starts / ends because the weapon recovered.
        /// NpcContainer - the attacker, VobContainer - the weapon (one per hand in VR).
        /// </summary>
        public static readonly UnityEvent<NpcContainer, VobContainer> HeroWeaponAttackStarted = new();
        public static readonly UnityEvent<NpcContainer, VobContainer> HeroWeaponRecovered = new();

        public static readonly UnityEvent<NpcContainer, NpcContainer> SetHeroAsTarget = new();

        /// <summary>
        /// An attribute was written via NpcService.SetAttribute or synced from the instance (SyncHeroInstanceToVob).
        /// </summary>
        public static readonly UnityEvent<NpcContainer, NpcAttribute> NpcAttributeChanged = new();

        /// <summary>
        /// The same write via NpcService.SetAttribute, with the amount it changed by (not 0) and why - hit numbers.
        /// </summary>
        public static readonly UnityEvent<NpcContainer, NpcAttribute, int, AttributeChangeCause>
            NpcAttributeAmountChanged = new();

        /// <summary>
        /// The hero's mana bar fades in (true) or out (false) - VR: while a rune or scroll is readied (VRRuneCaster).
        /// </summary>
        public static readonly UnityEvent<bool> HeroManaBarRequested = new();

        /// <summary>
        /// NpcContainer - who attacks
        /// NpcContainer - who got hit
        /// Vector3      - at which position
        /// MeleeStrike  - what it hits with: the hero's weapon (null: fists, and NPCs' own weapon) and whether it is
        ///                Gothic's weak hit whatever the roll (VR: a swing while the weapon recovered)
        /// </summary>
        public static readonly UnityEvent<NpcContainer, NpcContainer, Vector3, MeleeStrike> FightHit = new();

        /// <summary>
        /// The hero starts a melee swing with this weapon (VR: the held weapon got faster than its attack threshold) -
        /// the engine's "prehit" of an attack animation. NPCs fighting him can parry or jump back (FightService).
        /// </summary>
        public static readonly UnityEvent<ItemInstance> HeroMeleeSwing = new();

        /// <summary>
        /// The blocking hero parried a hit.
        /// NpcContainer - the attacker
        /// </summary>
        public static readonly UnityEvent<NpcContainer> HeroBlockedHit = new();

        /// <summary>
        /// The hero started blocking (VR: both hands on the same melee weapon, both triggers held).
        /// </summary>
        public static readonly UnityEvent HeroBlockStarted = new();

        /// <summary>
        /// A melee hit that landed (not parried, blocked, in a dialog, ...) - blood.
        /// NpcContainer - who attacks
        /// NpcContainer - who got hit
        /// MeleeHit     - with what, where, and whether it was a full hit
        /// </summary>
        public static readonly UnityEvent<NpcContainer, NpcContainer, MeleeHit> MeleeHitLanded = new();

        /// <summary>
        /// The hero's melee hit on his companion or summon in a fight was spared: a bump of 1 damage,
        /// no stumble, nobody reacts (FightService, FriendlyFireDomain) - VR: a light vibration.
        /// NpcContainer - the hero
        /// NpcContainer - who got bumped
        /// MeleeHit     - with what and where (never a full hit)
        /// </summary>
        public static readonly UnityEvent<NpcContainer, NpcContainer, MeleeHit> MeleeHitSpared = new();

        /// <summary>
        /// NpcContainer - caster
        /// NpcContainer - target
        /// Vector3      - hit position
        /// int          - total spell damage (SPL_DAMAGE_* * level, already calculated)
        /// </summary>
        public static readonly UnityEvent<NpcContainer, NpcContainer, Vector3, int> SpellHit = new();

        /// <summary>
        /// A spread spell (SpellConst.SpreadEffectNames, fire storm) landed on the ground/a wall - its burning area
        /// damages the NPCs around.
        /// NpcContainer - caster
        /// Vector3      - impact position
        /// int          - total spell damage
        /// </summary>
        public static readonly UnityEvent<NpcContainer, Vector3, int> SpellSpreadHit = new();

        // A fire hit set the NPC on fire (or keeps it burning longer) - NpcBurnService plays it.
        public static readonly UnityEvent<NpcContainer> NpcIgnited = new();
        // NPC or hero landed after a fall higher than FALLDOWN_HEIGHT (damage already minus PROT_FALL). Raised only
        // when it applies (NpcJumpFall: EnableCombatSystem, HeroFallService: always), FightService applies it.
        public static readonly UnityEvent<NpcContainer, int> FallDamage = new();

        /// <summary>
        /// The hero landed after a jump or fall (HeroFallService), raised before his FallDamage. A lying landing
        /// (IsLying, on his face or back): the VR hero body lies down and gets up, the controllers vibrate, movement is
        /// locked meanwhile. Height is the drop from the highest point; the damage depends on it alone.
        /// </summary>
        public static readonly UnityEvent<HeroLanding> HeroLanded = new();
        // Marvin's "kill": the NPC dies at once, no killer (no experience).
        public static readonly UnityEvent<NpcContainer> CheatKill = new();

        /// <summary>
        /// Arrow/bolt hit (VR crossbow/bow projectiles).
        /// NpcContainer - shooter
        /// NpcContainer - target
        /// Vector3      - hit position
        /// (weapon, damageScale) - the ranged weapon (damage, damage type) + scale (VR bow: partly drawn string),
        ///                         1 = engine damage. A tuple: UnityEvent takes at most 4 arguments.
        /// </summary>
        public static readonly
            UnityEvent<NpcContainer, NpcContainer, Vector3, (ZenKit.Daedalus.ItemInstance weapon, float damageScale)>
            RangedHit = new();

        /// <summary>
        /// NpcContainer - who performs the finishing move (attacker)
        /// NpcContainer - who is executed (unconscious target)
        /// </summary>
        public static readonly UnityEvent<NpcContainer, NpcContainer> FightFinishingMove = new();

        /// <summary>
        /// NpcContainer - lost its last hit points outside of a melee hit (NpcService.ReduceHitPoints: a script's
        /// Npc_ChangeAttribute, drowning, a damage zone). FightService decides how it goes down.
        /// </summary>
        public static readonly UnityEvent<NpcContainer> HitPointsDepleted = new();

        /// <summary>
        /// A script darkens the screen (LeGo mods' own fades between scenes): 0 = clear, 1 = black. Every change.
        /// </summary>
        public static readonly UnityEvent<float> ScriptFadeChanged = new();

        /// <summary>
        /// NpcContainer - the hero, who just got knocked out (BodyState is already BsUnconscious). He lies for
        /// FightConst.HeroKnockoutRecoverySeconds. The VR knockout view (veil, heartbeat) listens to it.
        /// </summary>
        public static readonly UnityEvent<NpcContainer> HeroKnockedOut = new();

        /// <summary>
        /// The knocked out hero got up again (FightService). Not raised when a game is loaded meanwhile
        /// (LoadGameStart ends the knockout).
        /// </summary>
        public static readonly UnityEvent HeroRecovered = new();

        /// <summary>
        /// The hero died (FightService), after his death state started. He stays dead until a game is loaded.
        /// NpcContainer - who killed him (the hero himself for a script)
        /// </summary>
        public static readonly UnityEvent<NpcContainer> HeroDied = new();

        /// <summary>
        /// A sleep spell put the hero to sleep (HeroSpellStateDomain, ZS_MagicSleep): he lies until HeroWokeUp. The VR
        /// hero body lies down like knocked out (T_STAND_2_VICTIM_SLE, S_VICTIM_SLE).
        /// NpcContainer - the hero
        /// </summary>
        public static readonly UnityEvent<NpcContainer> HeroFellAsleep = new();

        /// <summary>
        /// The sleeping hero woke up (time over, damage, another spell state, the hero gone). Not raised when a game
        /// is loaded meanwhile (LoadGameStart ends the sleep).
        /// </summary>
        public static readonly UnityEvent HeroWokeUp = new();

        /// <summary>
        /// Daedalus Npc_RemoveInvItem(s), and a mob taking its useWithItem (a pan takes one raw mutton) - not our own
        /// VR inventory syncs.
        /// NpcContainer - whose inventory lost the item
        /// int - item instance index
        /// int - amount
        /// </summary>
        public static readonly UnityEvent<NpcContainer, int, int> ScriptRemovedInvItems = new();

        /// <summary>
        /// An inventory view (NPC loot sockets, NPC backpack, trade counter) changed an NPC's items - the other views
        /// showing the same NPC refresh.
        /// NpcContainer - whose inventory changed
        /// </summary>
        public static readonly UnityEvent<NpcContainer> NpcInventoryChanged = new();

        // ExitGame (G1 ending) / ExitSession (G2 ending): the game ends after the queued videos (credits).
        public static readonly UnityEvent ScriptExitGame = new();
        // Mdl_ApplyOverlayMDSTimed on the hero (overlay name, seconds) - e.g. speed potions (HUMANS_SPRINT.MDS).
        public static readonly UnityEvent<string, float> ScriptHeroOverlayTimed = new();

        /// <summary>
        /// The NPC's body visual (Mdl_SetVisualBody: body, textures, armor) was set (NpcService.ExtSetVisualBody).
        /// The VR hero body rebuilds itself on it.
        /// </summary>
        public static readonly UnityEvent<NpcContainer> NpcVisualBodyChanged = new();

        /// <summary>
        /// What the NPC (or the hero) has equipped changed: an item was equipped or unequipped (EquipDomain), the
        /// AI equipped its best weapon or took its weapons off (NpcInventoryService), it dropped its weapon
        /// (FightService) or its equipment was loaded (SaveGameNpcDomain). The VR hero body shows his weapons on it.
        /// NpcContainer - whose equipment changed
        /// </summary>
        public static readonly UnityEvent<NpcContainer> NpcEquipmentChanged = new();


        // LockPicking events
        // 1. VobContainer -> LockPick
        // 2. VobContainer -> Door/Chest
        // 3. HandSide (for VR) -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right),
        //    not GlobalEventDispatcher.HandSide.
        public static readonly UnityEvent<VobContainer, VobContainer, int> LockPickComboCorrect = new();
        public static readonly UnityEvent<VobContainer, VobContainer, int> LockPickComboWrong = new();
        public static readonly UnityEvent<VobContainer, VobContainer, int> LockPickComboFinished = new();

        // FIXME - If LockPick in hand is Amount=0, then destroy as Mesh.
        public static readonly UnityEvent<VobContainer, VobContainer, int> LockPickComboBroken = new();

        // DocModel — document to show; GameObject — item GO to attach the viewer to (may be null in flat mode).
        public static readonly UnityEvent<DocModel, GameObject> DocShow = new();
        // The scripts took this shown document away again (DocService.HideDoc: The Chronicles Of Myrtana's map, its
        // "Back" choice or the dialog's end). A page shown next to a mob closes; one held in the hand stays.
        public static readonly UnityEvent<DocModel> DocHide = new();

        // Physical hands (VR): a hand or the item it holds hit something. Once per impact (cooldown and sliding are
        // filtered by VrPhysicsHand).
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        // 2. Impact speed in m/s along the contact normal
        public static readonly UnityEvent<int, float> PhysicalHandContact = new();

        // Body slots (VR): a hand reached a slot on the body it can use - with something the slot takes, or empty at
        // the slot's content (backpack on the shoulder, holstered item). Raised by VrBodySlot.
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> BodySlotReached = new();

        // Ledge climbing (VR): a hand came into touch range of a climbable lip (VrLedgeReach, hints not Off).
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> LedgeTouched = new();

        // Ledge climbing (VR): a comfort climb found no place on top to put the player (VrLedgeClimb).
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> LedgeClimbRefused = new();

        /// <summary>
        /// FX_EarthQuake played (summoning, fire rain): position, radius (m), seconds. Gothic shakes the camera - VR
        /// rumbles the controllers instead. Raised by ParticleService.
        /// </summary>
        public static readonly UnityEvent<Vector3, float, float> VisualFxEarthquake = new();

        // Fists (VR): a fist got faster than a punch needs - once per swing (VrFistDomain).
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> FistSwung = new();


        // VR: the hero took a weapon into his hand he lacks the requirements for (FightService prints what's missing).
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> HeroGrabbedUnusableWeapon = new();

        // VR magic: the rune hand locked an NPC as the target of thrown spells (VrSpellLockDomain).
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> HeroSpellTargetLocked = new();

        // VR magic: the lock broke by itself - target down, out of range or out of sight (VrSpellLockDomain). Not
        // raised when the player lets go of the trigger.
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> HeroSpellTargetLockLost = new();

        // Stab finish (VR): the blade got thrust into an unconscious NPC and sticks now (VrStabFinishDomain).
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> StabStuck = new();

        // Stab finish (VR): the blade is still in the body - once per StabHoldPulseSeconds until the finish.
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> StabHeld = new();

        // Stab finish (VR): the blade was held in long enough - raised right before its FightFinishingMove.
        // 1. HandSide -> int of Gothic.VR.Interaction.Models.VrHandSide (0 = Left, 1 = Right)
        public static readonly UnityEvent<int> StabFinished = new();

        // Backpack (VR): the backpack is in a hand now (true) or in none any more (false). Raised by VRBackpack.
        public static readonly UnityEvent<bool> BackpackInHandChanged = new();

        // VR hero body: the crouch camera's target changed to a kneel pose's eye height (true, kneeling at a chest)
        // or back from it (false) - the camera goes down or up from now on. Raised by VrHeroCrouchHeight when it
        // applies or releases the measured kneel height (IVrRig.CrouchHeightOverride), not when the kneel starts.
        public static readonly UnityEvent<bool> VrHeroKneelChanged = new();

        // Text on screen for some seconds (Daedalus PrintScreen()/AI_PrintScreen()/Print() or engine messages like
        // Marvin's "testmode on").
        public static readonly UnityEvent<PrintScreenMessage> PrintScreen = new();

        /// <summary>
        /// What Ikarus/LeGo scripts draw on the screen changed (ScriptScreenService: a view, text or item render was
        /// added, opened, moved to the front or removed). A script builds a panel with many calls in one frame.
        /// </summary>
        public static readonly UnityEvent ScriptScreenChanged = new();

        /// <summary>
        /// The player pushed the stick sideways while the script screen is shown (VR: VRScriptScreen).
        /// int = -1 left, 1 right. The Chronicles Of Myrtana switch the crafting panel's tab (KmCraftingViewDomain) -
        /// in the game the strafe keys do it.
        /// </summary>
        public static readonly UnityEvent<int> ScriptScreenNavigated = new();

        /// <summary>
        /// The player clicked a view of the script screen (VR: pointer or poke). int = the view's pointer
        /// (ScriptScreenElement.Id).
        /// </summary>
        public static readonly UnityEvent<int> ScriptScreenElementClicked = new();

        // Game menu (MenuHandler): a (sub)menu got opened - also when switching between submenus. GameObject is the
        // opened submenu.
        public static readonly UnityEvent<GameObject> MenuOpened = new();

        // An NPC moves a door into a state (AI_UseMob: 1 open, 0 shut; MobAnimationService.OnStateChanged). It has no
        // animation of its own here: the platform swings its hinge (VR: VRVobDoor).
        public static readonly UnityEvent<VobContainer, int> DoorMovedByNpc = new();

        // The hero's mob dialog (a MOBSI's choices at the anvil, a shrine, a bookstand) closed, or the mob's
        // [onStateFunc]_S1 opened none (DialogService). The mob he used rests again (MobAnimationService).
        public static readonly UnityEvent MobDialogEnded = new();

        // Trading (TradeService) started with this NPC: the VR trade counter opens, the dialog goes on.
        public static readonly UnityEvent<NpcContainer> TradeStarted = new();
        // Trading with this NPC ended (closed, the dialog ended, the world left) - the offers went back.
        public static readonly UnityEvent<NpcContainer> TradeEnded = new();
        // The counter's offers changed (TradeService.Current).
        public static readonly UnityEvent<TradeSession> TradeOfferChanged = new();
        // The counter's offers changed hands (TryCommit), the offers are empty again.
        public static readonly UnityEvent<TradeSession> TradeCommitted = new();
        // Game menu (MenuHandler) got closed completely.
        public static readonly UnityEvent MenuClosed = new();
        // The options menu (a SettingsMenu, not a new game's menu) was left - to another menu or out of the menus
        // (MenuHandler). The engine's CGameManager::ApplySomeSettings point: LeGo mods read their options again there.
        public static readonly UnityEvent SettingsMenuClosed = new();

        // Facts other areas can react to (achievements first). Raised once, where they happen.

        /// <summary>
        /// Log_SetTopicStatus (StoryService): topic text (as the scripts produce it), new status.
        /// </summary>
        public static readonly UnityEvent<string, SaveTopicStatus> LogTopicStatusChanged = new();

        /// <summary>
        /// Npc_SetTrueGuild on the hero (NpcAiService.ExtSetTrueGuild, also Marvin's guild cheat): the guild.
        /// </summary>
        public static readonly UnityEvent<int> HeroTrueGuildChanged = new();

        /// <summary>
        /// The hero's dialog with an NPC is open (DialogService.StartDialog - also each time it goes on after an
        /// info). KmLibEmulationDomain sets the mod's information manager flag.
        /// </summary>
        public static readonly UnityEvent DialogOpened = new();

        /// <summary>
        /// An NPC started its dialog (AI_ProcessInfos) but the hero was too far to read it (DialogService.StartDialog).
        /// In the engine the dialog would have opened and closed. KmLibEmulationDomain sets the mod's information
        /// manager flag, so the NPC's ZS_Talk ends and it asks again once the hero is near.
        /// </summary>
        public static readonly UnityEvent DialogStartRefused = new();

        /// <summary>
        /// The player points at another line of the open dialog box (DialogService, from the platform's dialog box),
        /// like Gothic's highlighted choice. null = no line any more (the box closed or a line was chosen).
        /// The Chronicles Of Myrtana show the crafting panel for the highlighted recipe (KmCraftingViewDomain).
        /// </summary>
        public static readonly UnityEvent<DialogHighlight> DialogOptionHighlighted = new();

        /// <summary>
        /// A dialog info was told (DialogService), before its info function runs (DialogInfoFinished comes after).
        /// int = info symbol index.
        /// </summary>
        public static readonly UnityEvent<int> DialogInfoTold = new();

        /// <summary>
        /// An NPC died (FightService.Kill, once - not for corpses restored from a save).
        /// NpcContainer - victim
        /// NpcContainer - killer (the victim itself for falls, drowning, Marvin's kill). A kill by the hero's summon
        ///                counts as the hero's: killer.GetCreditedAttacker(hero) (NpcContainerExtension).
        /// </summary>
        public static readonly UnityEvent<NpcContainer, NpcContainer> NpcKilled = new();

        /// <summary>
        /// The hero's packed inventory changed (NpcInventoryService: CreateInvItems, RemoveInvItems).
        /// int = item instance symbol index.
        /// </summary>
        public static readonly UnityEvent<int> HeroItemsChanged = new();

        /// <summary>
        /// Items came into the hero's packed inventory - from scripts, pickups or the VR backpack
        /// (NpcInventoryService.ExtCreateInvItems), after they are in. Like the engine's oCNpcInventory::Insert.
        /// int = item instance symbol index, int = amount.
        /// </summary>
        public static readonly UnityEvent<int, int> HeroItemsReceived = new();

        // The world's global scripts (NpcInitializerDomain), synchronous: a listener runs before the next script.

        /// <summary>
        /// STARTUP_GLOBAL returned (a world's first visit), before STARTUP_{WORLD} inserts the world's NPCs.
        /// The Chronicles Of Myrtana: our option for its variables (KmLibEmulationDomain).
        /// </summary>
        public static readonly UnityEvent StartupGlobalCalled = new();

        /// <summary>
        /// INIT_GLOBAL runs next (every world load - a loaded game has the saved script variables now).
        /// The Chronicles Of Myrtana: our option for its variables again (KmLibEmulationDomain).
        /// </summary>
        public static readonly UnityEvent InitGlobalCalling = new();

        // Script moments that may change story variables (Kapitel, MIS_*): raised after the script returned.

        /// <summary>
        /// A dialog info's or choice's function returned (DialogService.CallInformation). int = function symbol index.
        /// </summary>
        public static readonly UnityEvent<int> DialogInfoFinished = new();

        /// <summary>
        /// ZS_Dead and ZS_Dead_Loop of a dead NPC returned (NpcDeathDomain.RunZsDead), also for an NPC dead on spawn.
        /// G2 counts dragons there (MIS_AllDragonsDead, UndeadDragonIsDead, RavenIsDead).
        /// </summary>
        public static readonly UnityEvent<NpcInstance> NpcDeathScriptsFinished = new();

        /// <summary>
        /// An item function (on_state[0], on_equip, on_unequip) returned (ItemUseService.CallItemFunction).
        /// </summary>
        public static readonly UnityEvent<ItemInstance> ItemFunctionFinished = new();

        /// <summary>
        /// A mob's "[onStateFunc]_S1" returned (MobInteractionService, VR dig spots). string = function name.
        /// </summary>
        public static readonly UnityEvent<string> MobStateFunctionFinished = new();

        /// <summary>
        /// An oCTriggerScript's function returned (TriggerScriptHandler). string = function name.
        /// </summary>
        public static readonly UnityEvent<string> TriggerScriptFinished = new();

        /// <summary>
        /// The scripts called IntroduceChapter (StoryService) - the chapter screen shows a moment later.
        /// string = chapter title.
        /// </summary>
        public static readonly UnityEvent<string> ChapterIntroduced = new();

        /// <summary>
        /// An achievement was earned or upgraded to a better tier. Raised only by AchievementService - the toast and
        /// the menu page read AchievementService.GetEntries() then.
        /// </summary>
        public static readonly UnityEvent<AchievementDefinition, AchievementTier> AchievementUnlocked = new();

        /// <summary>
        /// The player opened the newest Changelog release, or the Changelog was loaded (ChangelogService). The seals
        /// read ChangelogService.HasUnseen then.
        /// </summary>
        public static readonly UnityEvent ChangelogSeenChanged = new();

        /// <summary>
        /// An item's picture was drawn (ItemIconService, one per frame on request). string = item instance name;
        /// ItemIconService.TryGetIcon() has it now (or null if the item has nothing to draw).
        /// </summary>
        public static readonly UnityEvent<string> ItemIconReady = new();

        // Marvin: the list of recently executed commands changed.
        public static readonly UnityEvent MarvinRecentCommandsChanged = new();
        // Marvin mode got activated (true) or deactivated (false).
        public static readonly UnityEvent<bool> MarvinModeChanged = new();
        // A Marvin debug view (e.g. the hitboxes) got switched on (true) or off (false) - MarvinService.SetView.
        public static readonly UnityEvent<MarvinView, bool> MarvinViewChanged = new();
        // The Gothic-Unity logo in the menu got clicked. VR uses the event data to vibrate the clicking hand.
        public static readonly UnityEvent<PointerEventData> MarvinLogoPoked = new();
        // The Gothic logo in the menu got clicked (not the click completing the Marvin pokes). GameObject is the
        // logo - the VR help panels switch on their own logo only.
        public static readonly UnityEvent<GameObject> GothicLogoClicked = new();

        // Co-op (Docs/coop.md)

        /// <summary>
        /// An NPC's animation started (AnimationSystem.PlayAnimation). The co-op host sends it to the spectators.
        /// </summary>
        public static readonly UnityEvent<NpcContainer, string> NpcAnimationPlayed = new();

        /// <summary>
        /// An NPC's animation was stopped from outside (AnimationSystem.StopAnimation).
        /// </summary>
        public static readonly UnityEvent<NpcContainer, string> NpcAnimationStopped = new();

        /// <summary>
        /// An NPC (or the hero: isHero) starts a dialog line (Output.Start, also for OutputSvm: it calls
        /// base.Output.Start). string = line name (voice file and subtitle block).
        /// </summary>
        public static readonly UnityEvent<NpcContainer, string, bool> NpcLineStarted = new();

        /// <summary>
        /// The player skipped the dialog line that plays (DialogService.SkipCurrentDialogLine).
        /// </summary>
        public static readonly UnityEvent NpcLineSkipped = new();

        /// <summary>
        /// A trigger message from outside the trigger chain (a lever, a trigger zone, Wld_SendTrigger) - VobService,
        /// not the triggers it passes on. string = target, string = sender, bool = untrigger.
        /// </summary>
        public static readonly UnityEvent<string, string, bool> VobTriggerSent = new();

        /// <summary>
        /// The hero's spell effect in a hand appeared or went away (VR). int = hand (0 left, 1 right), string = the
        /// effect's name, null: gone.
        /// </summary>
        public static readonly UnityEvent<int, string> HeroHandSpellChanged = new();

        /// <summary>
        /// A torch in the hero's hand was lit (true) or put out (VR). int = hand (0 left, 1 right).
        /// </summary>
        public static readonly UnityEvent<int, bool> HeroTorchChanged = new();

        /// <summary>
        /// The hero's Light spell went on (true) or off.
        /// </summary>
        public static readonly UnityEvent<bool> HeroLightSpellChanged = new();

        /// <summary>
        /// A co-op player connected (int = peer id) or left.
        /// </summary>
        public static readonly UnityEvent<int> CoopPeerConnected = new();
        public static readonly UnityEvent<int> CoopPeerDisconnected = new();
    }
}

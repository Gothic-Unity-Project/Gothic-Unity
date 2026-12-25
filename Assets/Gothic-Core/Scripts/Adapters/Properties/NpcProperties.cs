using System;
using System.Collections.Generic;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Animations;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Models.Vob.WayNet;
using UnityEngine;
using ZenKit.Daedalus;

namespace Gothic.Core.Adapters.Properties
{
    public class NpcProperties
    {
        public ZenKit.Vobs.Npc NpcVob = new ();
        
        // Misc
        public List<InfoInstance> Dialogs = new();

        // Routines
        public List<RoutineData> Routines = new();
        public RoutineData RoutinePrevious;
        public RoutineData RoutineCurrent;
        // The entry a routine next state (Vob.NextStateIsRoutine, G2 ZS_GotoBed -> ZS_Sleep) was queued under. Has it
        // ended before the state starts, the new entry starts instead (AiHandler.StartNextRoutine).
        public RoutineData NextStateRoutine;

        // WayNet
        public WayPoint CurrentWayPoint;
        public FreePoint CurrentFreePoint;
        // The loop of the pose a loaded NPC was saved in (S_LEAN, NpcPosesSaveSection). AiHandler plays it once when the
        // NPC is built, then clears it.
        public string SavedPoseAnimation;

        // NPC items/talents/...
        // Changed only by NpcContainerExtension (AddEquippedItem, RemoveEquippedItem(s), SetEquippedItems): each change
        // tells the listeners (NpcEquipmentChanged, e.g. the weapons on the VR hero body).
        public IReadOnlyList<ItemInstance> EquippedItems => WritableEquippedItems;
        internal readonly List<ItemInstance> WritableEquippedItems = new();
        // The armor the instance constructor put on - its on_equip didn't run, its on_unequip won't (EquipDomain).
        public int CreationArmor = -1;
        // The mesh of the used item in its slot (DEF_INSERT_ITEM: the food, the mob's item). Only this object goes when
        // the item is put away - never the rest of the slot, a drawn weapon in the same hand stays.
        public GameObject UsedItemGo;
        // Items a model script created (DEF_CREATE_ITEM/DEF_EXCHANGE_ITEM, e.g. the smith's hammer at the anvil, both
        // drumsticks of T_PAUKE): the mesh and the item added to the NPC's inventory for it (-1: none was added).
        // DEF_DESTROY_ITEM or putting them away removes both, DEF_REMOVE_ITEM only the mesh. Not saved: an item added
        // mid-animation stays in the saved inventory and the hand is empty after loading, like the original.
        public List<(GameObject Go, int ItemIndex)> CreatedItems = new();
        public bool HasItemEquipped;
        public int CurrentItem = -1;
        // We need to start with an "invalid" value as >0< is an allowed state value like in >t_Potion_Stand_2_S0<
        public int ItemAnimationState = -1;

        public int CurrentInteractableStateId = -1;
        // The mob the NPC ran into on its way (PERC_MOVEMOB: a closed door) and where it stood then - the engine's
        // detectedMob, read by Npc_GetDetectedMob while the NPC is still there (NpcHelperService.GetDetectedMob). The
        // hero's: the mob he used last (HeroPerceptionService).
        public VobContainer DetectedMob;
        public Vector3 DetectedMobPosition;

        // Visual
        public string MdmName;
        public string MdsNameBase;
        // The overlays, newest last: the scripts' (Mdl_ApplyOverlayMds) and the fight talents' (Npc_SetTalentSkill).
        // The newest one with an animation plays it (AnimationService.GetTrack).
        public readonly MdsOverlayStack MdsOverlays = new();

        // An MDS file has always an MDH file named identically
        public string MdhNameBase => MdsNameBase;
        // The newest overlay of the scripts builds the body (e.g. a skeleton's HUMANS_SKELETON.MDS).
        public string MdhNameOverlay => MdsOverlays.NewestScriptOverlay;

        public ExtSetVisualBodyData BodyData;

        // Perceptions
        public Dictionary<VmGothicEnums.PerceptionType, int> Perceptions = new();
        public float PerceptionTime = 5f; // Default in seconds
        public float CurrentPerceptionTime;

        // AI topics

        public NpcInstance EnemyNpc;
        public NpcInstance TargetNpc;
        // Until when (Time.time) this NPC - the hero - counts as starting a
        // melee hit (the engine's isPrehit(): an attack animation before its hit frame).
        public float MeleePrehitUntil = float.MinValue;
        // The VR hero has no animated body: the attack animation his swing or hit stands for (S_FISTATTACK,
        // S_1HATTACK, S_2HATTACK) and until when (Time.time) it plays - scripts ask for it (AniIsActive).
        public string HeroAttackAnimation;
        public float HeroAttackAnimationUntil = float.MinValue;

        public bool IsHeroAttackAnimationPlaying(string animationName)
        {
            return HeroAttackAnimation != null && UnityEngine.Time.time <= HeroAttackAnimationUntil &&
                   HeroAttackAnimation.EqualsIgnoreCase(animationName);
        }
        // Until when (Time.time) the hero's hit keeps this NPC stumbling (the engine's stumble) - no new fight move
        // starts before (AttackPlayAni).
        public float HitStumbleUntil = float.MinValue;
        public bool IsStumbling => HitStumbleUntil > UnityEngine.Time.time;
        // The NPC took a hit since its last fight move: the next one comes from FA_MY_W_STRAFE first (the engine's
        // FightAlgo hitFlg, Attack). Not saved - after a load the NPC decides like before the hit.
        public bool HasTakenFightHit;
        // The hero parries (VR: both hands on a melee weapon, both triggers held) -
        // the held weapon's material and the direction he faces (head) while he does.
        public bool IsBlocking;
        public int BlockWeaponMaterial = -1;
        public UnityEngine.Vector3 BlockForward;
        // The hero jumps back (VR: thumbstick back + jump in a fight) until then (Time.time), away from where he
        // faced - melee hits from there miss (HeroBlockDomain).
        public float JumpBackUntil = float.MinValue;
        public UnityEngine.Vector3 JumpBackForward;
        // AI_LookAtNpc target until AI_StopLookAt (Npc_GetLookAtTarget).
        public NpcInstance LookAtTarget;
        // Talked to the hero (Npc_SetKnowsPlayer in G1's ZS_Talk). Not saved: gone with the NPC on load/new game.
        public bool IsKnowingHero;

        public readonly Queue<AbstractAnimationAction> AnimationQueue = new();

        /// <summary>
        /// Whether an action of this type waits in the AnimationQueue. A foreach over the Queue, unlike LINQ, allocates
        /// nothing - the AI externals ask this many times per fight.
        /// </summary>
        public bool HasQueued<T>() where T : AbstractAnimationAction
        {
            foreach (var action in AnimationQueue)
            {
                if (action is T)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a queued action matches. Pass a lambda that captures nothing, or it allocates per call.
        /// </summary>
        public bool HasQueued(Func<AbstractAnimationAction, bool> match)
        {
            foreach (var action in AnimationQueue)
            {
                if (match(action))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Whether every queued action matches (true for an empty queue). Same rule for the lambda as HasQueued.
        /// </summary>
        public bool AreAllQueued(Func<AbstractAnimationAction, bool> match)
        {
            foreach (var action in AnimationQueue)
            {
                if (!match(action))
                    return false;
            }
            return true;
        }

        // Mdl_ApplyRandomAni: a state animation -> the animations played now and then while it runs
        // (S_EAT -> R_ROAM1, R_ROAM2). Mdl_ApplyRandomAniFreq: the average seconds between them.
        public readonly Dictionary<string, List<string>> RandomAnis = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, float> RandomAniFrequencies = new(StringComparer.OrdinalIgnoreCase);
        public float NextRandomAniTime;

        // HINT: This information isn't set within Daedalus. We need to define it manually.
        // HINT: i.e. every animation might have a BS. E.g. when AI_TakeItem() is called, we set BS.BS_TAKEITEM
        // Starts as BS_STAND, not 0: BS_STAND carries flags (interruptable, free hands), so 0 is no body state and
        // C_BodyStateContains(npc, BS_STAND) was false for every NPC (and the hero) until a walk action ran.
        public VmGothicEnums.BodyState BodyState = VmGothicEnums.BodyState.BsStand;

        /// <summary>
        /// Time.time when his jump from the ship is over (DaedalusConst.AniCutsceneJumpStart), see
        /// NpcAiService.ExtGetBodyState.
        /// </summary>
        public float CutsceneJumpEndTime = float.MinValue;

        /// <summary>
        /// The loop of somebody leaning on a wall or sitting on the ground (AI_PlayAniBS with BS_SIT, e.g. S_LEAN): as
        /// long as BodyState is BsSit, it is his idle animation.
        /// </summary>
        public string SeatedPoseAnimation;

        /// <summary>
        /// Npc_IsDead(). Like Gothic, it's the death transition (FightService, loading a dead NPC), not HP <= 0:
        /// scripts set HP directly and prepare NPCs with HP 0.
        /// </summary>
        public bool IsDead => BodyState == VmGothicEnums.BodyState.BsDead;

        // StateStart is fetched from ZenKit.Vobs.Npc.CurrentStateIndex
        public int StateLoop;
        public int StateEnd;

        // State time is activated within AI_StartState()
        // e.g. used to handle random wait loops for idle eating animations (eat a cheese only every n-m seconds)
        public bool IsStateTimeActive;
        public float StateTime;

        // Time.time since the enemy is out of this NPC's melee reach in height, -1: in reach
        public float MeleeUnreachableSince = -1f;
        // Time.time of the last threat before a chase.
        public float LastPursuitWarnTime = float.MinValue;
        // Walk progress against obstacles - shared by the walks and the fight's run steps (NpcWalkObstacleDomain).
        public readonly NpcWalkBlock WalkBlock = new();
        public LoopState CurrentLoopState = LoopState.None;

        // Attacks chained at combo windows since the last one that played to its end.
        public int AttackComboLength;
        // AI_Attack turns in a row without a free line of shot.
        public int BlockedShotCount;
        // The attack animation that keeps playing for the next attack to continue,
        // and the combo part it continues with.
        public string ComboContinueAnimation;
        public int ComboContinueIndex;
        public AbstractAnimationAction CurrentAction;

        // "other" and "victim" saved when a state is started via AI_StartState with a specific enemy.
        // Used by AiHandler.Update() so state functions (ZS_*_Start/Loop) receive the correct NPC,
        // not the hero default. Cleared when returning to daily routine.
        public NpcInstance StateOther;
        public NpcInstance StateVictim;

        // Wld_DetectItem's world item - the script's 'item' is only the instance data (AI_GotoItem, Npc_GetDistToItem).
        public Gothic.Core.Models.Container.VobContainer DetectedItem;

        // Marvin's freeze (MarvinDevService): no perceptions, no states, no reactions to hits - it stands where it is.
        // Runtime only, not saved.
        public bool IsDevFrozen;

        // The current state's _End function is running (AI_StartState from inside it must not run it again).
        public bool IsInStateEnd;

        // The start or loop function of a routine state is running: a state it starts with AI_StartState belongs to the
        // routine too (G2's ZS_GotoBed starts ZS_Sleep) and ends when the routine changes (NpcRoutineService). False
        // while a perception runs inside it (NpcAiService.ExecutePerception): a reaction never belongs to the routine.
        public bool IsInRoutineStateFunction;

        // Time.time of the last knockout - the swing that knocked him out doesn't finish him off (FightService).
        public float KnockedOutTime = float.MinValue;

        public VmGothicEnums.Guild TrueGuild;
        public float RefuseTalkTimer;
    }
}

using System.Linq;
using Gothic.Core.Const;
using UnityEngine;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Extensions;
using Gothic.Core.Manager;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using JetBrains.Annotations;
using Reflex.Attributes;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class DrawWeapon : AbstractAnimationAction
    {
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly DialogService _dialogService;
        [Inject] private readonly MeshService _meshService;
        [Inject] private readonly NpcService _npcService;

        private bool _isRangedRequested => Action.Int0 == 1;
        private bool _isMagicRequested => Action.Int0 == 2;

        // Public so UndrawWeapon can check the queue for a follow-up spell re-draw (spell switching)
        // before deciding whether to clear NpcContainer.ActiveSpell — see UndrawWeapon.ApplyStateSheath.
        public bool IsMagicRequest => _isMagicRequested;

        public DrawWeapon(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        /// <summary>
        /// Like the engine, the dialog lasts until its
        /// AI_StopProcessInfos - an info drawing the weapon before its last lines (G1 Lukis/Zollo, Rust: "you'll regret
        /// this") closed the dialog at once: the remaining 10 s were talked without the dialog bubble, and grabbing him
        /// couldn't skip them. Choices the hero still has to make keep it open too (Chronicles: the captain draws his
        /// sword and asks).
        /// </summary>
        private bool IsDialogContinuing()
        {
            return GameStateService.Dialogs.CurrentOptions.Count > 0 ||
                   Props.HasQueued(action => action is Output or OutputSvm or StopProcessInfos);
        }

        public override void Start()
        {
            // An item still in the hand from an interrupted routine (Cavalorn's apple) would end up on his back with
            // the weapon's undraw - like the engine, drawing a weapon puts it away.
            _npcService.RemoveUsedItemFromHand(NpcContainer);

            // An NPC that draws its weapon doesn't keep the dialog box open.
            if (GameStateService.Dialogs.IsInDialog && GameStateService.Dialogs.CurrentDialogNpc == NpcContainer &&
                !IsDialogContinuing())
            {
                Logger.Log($"[DrawWeapon] {NpcInstance.GetName(NpcNameSlot.Slot0)} drew a weapon during the dialog " +
                           "- closing the dialog", LogCat.Dialog);
                _dialogService.StopDialog(NpcContainer);
            }

            var weapon = GetEquippedWeapon();
            var weaponState = GetWeaponState(weapon);

            // The fight mode must be set before the animation plays: all follow-up animations
            // (s_1hRunL, t_2hRunTurnL, s_FistAttack, ...) compose their names from it.
            Logger.Log($"[DrawWeapon] {NpcGo.transform.parent?.name} weapon={(weapon == null ? "null" : $"idx={weapon.Index}")} equippedCount={Props.EquippedItems.Count} → fightMode={weaponState}", LogCat.Animation);
            Vob.FightMode = (int)weaponState;

            // Track which item is in hand so Attack.cs can use item.Range for attack range.
            Props.CurrentItem = weapon?.Index ?? -1;

            // Swap to the talent-level combat overlay (HUMANS_1HST1.MDS etc.) so attack/run animations
            // reflect the NPC's actual weapon skill. Routine overlay (Humans_Relaxed.mds) is restored on undraw.
            var combatOverlay = GetCombatOverlayName(weaponState);
            if (combatOverlay != null)
                Props.MdsNameOverlay = combatOverlay;

            MoveWeaponToHand(weapon, weaponState);
            PlayWeaponDrawSound(weaponState);
            if (weaponState == VmGothicEnums.WeaponState.Mage)
                SpawnSpellVfx();

            var prefix = AnimationService.GetWeaponAnimationPrefix(weaponState);
            var walkMode = (VmGothicEnums.WalkMode)Vob.AiHuman.WalkMode;

            // Run mode: use the layer-1 animation (t_1h_2_1hRun) which naturally replaces the running
            // animation on the same layer. Walk mode: use the layer-2 walking draw (t_Move_2_1hMove).
            var animationName = walkMode == VmGothicEnums.WalkMode.Run
                ? $"t_{prefix}_2_{prefix}Run"
                : $"t_Move_2_{prefix}Move";

            Logger.Log($"[DrawWeapon] walkMode={walkMode} → playing '{animationName}'", LogCat.Animation);

            if (!PrefabProps.AnimationSystem.PlayAnimation(animationName))
            {
                IsFinishedFlag = true;
                return;
            }

            ActionEndEventTime = PrefabProps.AnimationSystem.GetAnimationDuration(animationName);
        }

        protected override void AnimationEnd()
        {
            base.AnimationEnd();

            // The walking draw plays above the idle loop: he held the sword with hanging arms until he moved.
            if ((VmGothicEnums.WalkMode)Vob.AiHuman.WalkMode != VmGothicEnums.WalkMode.Run)
                PrefabProps.AnimationSystem.PlayIdleAnimation();
        }

        private void SpawnSpellVfx()
        {
            if (!VmCacheService.TryGetSpellMfxName(NpcContainer.ActiveSpell, out var mfxName))
                return;
            var handGo = NpcGo.FindChildRecursively(Constants.SlotRightHand);
            if (handGo == null)
                return;
            if (NpcContainer.ActiveSpellVfxGo != null)
                Object.Destroy(NpcContainer.ActiveSpellVfxGo);
            var pfxName = $"MFX_{mfxName.ToUpper()}_INIT";
            // The glow stays in the hand (follows the emitter) - in the world it streaked behind the mage's arm.
            NpcContainer.ActiveSpellVfxGo = _meshService.CreateVobPfx(pfxName, parent: handGo,
                isFollowingEmitter: true);
            if (NpcContainer.ActiveSpellVfxGo == null)
            {
                pfxName = "MFX_FIREBALL_INIT"; // G2 fire fallback
                NpcContainer.ActiveSpellVfxGo = _meshService.CreateVobPfx(pfxName, parent: handGo,
                    isFollowingEmitter: true);
            }
            if (NpcContainer.ActiveSpellVfxGo == null)
            {
                pfxName = "MFX_FIREBOLT_INIT"; // G1 fire fallback
                NpcContainer.ActiveSpellVfxGo = _meshService.CreateVobPfx(pfxName, parent: handGo,
                    isFollowingEmitter: true);
            }

            // Force looping so the glow stays on hand until undraw/attack
            if (NpcContainer.ActiveSpellVfxGo != null)
            {
                var ps = NpcContainer.ActiveSpellVfxGo.GetComponent<ParticleSystem>();
                if (ps != null)
                {
                    var main = ps.main;
                    main.loop = true;
                    // Gothic INIT spell PFX use ppsValue=500 but our builder divides by 100 → only 5/s.
                    // With 0.15s lifetime that's <1 particle visible — boost emission for VR/NPC visibility.
                    var emission = ps.emission;
                    emission.rateOverTime = 50f;
                    ps.Play();
                }
            }
            Logger.Log($"[DrawWeapon] spell VFX '{pfxName}' on {NpcInstance.GetName(NpcNameSlot.Slot0)}", LogCat.Animation);
        }

        [CanBeNull]
        private ItemInstance GetEquippedWeapon()
        {
            if (_isMagicRequested) return null; // magic uses no weapon mesh

            var mainFlag = _isRangedRequested ? VmGothicEnums.ItemFlags.ItemKatFf : VmGothicEnums.ItemFlags.ItemKatNf;

            return Props.EquippedItems.FirstOrDefault(i => i.MainFlag == (int)mainFlag);
        }

        private VmGothicEnums.WeaponState GetWeaponState([CanBeNull] ItemInstance weapon)
        {
            if (_isMagicRequested)
                return VmGothicEnums.WeaponState.Mage;

            // No weapon equipped: fight with fists (the default for monsters and brawling humans).
            if (weapon == null)
                return VmGothicEnums.WeaponState.Fist;

            // GetEquippedWeapon() only returns an ITEM_KAT_FF item for a ranged draw, so this is Bow or CBow.
            if (_isRangedRequested)
                return weapon.GetRangedWeaponState();

            var flags = (VmGothicEnums.ItemFlags)weapon.Flags;

            return flags.HasFlag(VmGothicEnums.ItemFlags.Item2HdAxe) || flags.HasFlag(VmGothicEnums.ItemFlags.Item2HdSwd)
                ? VmGothicEnums.WeaponState.W2H
                : VmGothicEnums.WeaponState.W1H;
        }

        private void PlayWeaponDrawSound(VmGothicEnums.WeaponState weaponState)
        {
            if (weaponState == VmGothicEnums.WeaponState.Fist || weaponState == VmGothicEnums.WeaponState.NoWeapon ||
                weaponState == VmGothicEnums.WeaponState.Mage)
                return;

            var soundName = (weaponState == VmGothicEnums.WeaponState.Bow || weaponState == VmGothicEnums.WeaponState.CBow)
                ? DaedalusConst.SoundDrawWood
                : DaedalusConst.SoundDrawMetal;

            var clip = _audioService.GetRandomSoundClip(soundName);
            if (clip != null)
                PrefabProps.NpcSound.PlayOneShot(clip);
        }

        private void MoveWeaponToHand([CanBeNull] ItemInstance weapon, VmGothicEnums.WeaponState weaponState)
        {
            if (weapon == null)
                return;

            var slotGo = NpcGo.FindChildRecursively(GetStowSlotName(weaponState));
            var handGo = NpcGo.FindChildRecursively(GetHandSlotName(weaponState));

            if (slotGo == null || handGo == null || slotGo.transform.childCount == 0)
                return;

            // Record the slot GOs so UndrawWeapon can return the weapon to the exact source,
            // even if FightMode is already reset or the weapon ends up in an unexpected slot.
            NpcContainer.WeaponStowSlotGo = slotGo;
            NpcContainer.WeaponHandSlotGo = handGo;

            slotGo.transform.GetChild(0).gameObject.SetParent(handGo, true, true);
        }

        public static string GetStowSlotName(VmGothicEnums.WeaponState weaponState)
        {
            return weaponState switch
            {
                VmGothicEnums.WeaponState.W2H => Constants.SlotLongsword,
                VmGothicEnums.WeaponState.Bow => Constants.SlotBow,
                VmGothicEnums.WeaponState.CBow => Constants.SlotCrossbow,
                _ => Constants.SlotSword
            };
        }

        public static string GetHandSlotName(VmGothicEnums.WeaponState weaponState)
        {
            // Both bows and crossbows are held in the left (bow) hand in Gothic — the right hand draws the arrow/bolt.
            return (weaponState == VmGothicEnums.WeaponState.Bow || weaponState == VmGothicEnums.WeaponState.CBow)
                ? Constants.SlotLeftHand
                : Constants.SlotRightHand;
        }

        [CanBeNull]
        private string GetCombatOverlayName(VmGothicEnums.WeaponState weaponState)
        {
            int talentIndex;
            string prefix;
            switch (weaponState)
            {
                case VmGothicEnums.WeaponState.W1H:   talentIndex = (int)VmGothicEnums.Talent._1H;        prefix = "HUMANS_1HS"; break;
                case VmGothicEnums.WeaponState.W2H:   talentIndex = (int)VmGothicEnums.Talent._2H;        prefix = "HUMANS_2HS"; break;
                case VmGothicEnums.WeaponState.Bow:   talentIndex = (int)VmGothicEnums.Talent.Bow;        prefix = "HUMANS_BOW"; break;
                case VmGothicEnums.WeaponState.CBow:  talentIndex = (int)VmGothicEnums.Talent.Crossbow;   prefix = "HUMANS_CBOW"; break;
                default: return null;
            }

            var skill = Vob.GetTalent(talentIndex)?.Skill ?? 0;
            return skill > 0 ? $"{prefix}T{skill}.MDS" : null;
        }
    }
}

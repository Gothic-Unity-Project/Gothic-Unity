using System;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services;
using Gothic.Core.Services.Config;
using Reflex.Attributes;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// What scripts queue on the VR hero (AI_DrawWeapon, AI_RemoveWeapon, AI_PlayAni, AI_Wait, AI_UseItemToState, ...).
    /// Nobody runs his own queue (DialogService only in mob dialogs), so in Gothic's order:
    /// - In a dialog each one goes into the queue that carries his lines (DialogModel.HeroLineQueueNpc, else the dialog
    ///   NPC's) and happens when the dialog gets there: Rod's bet (G2) draws the sword after "Show me" and Rod's
    ///   answer, not when the info starts. Outside a dialog, and in mob dialogs (he talks to himself), right away.
    /// - Then it's an event for the VR (GlobalEventDispatcher): the weapon goes into the VR hand, or his body plays it
    ///   while a cutscene camera shows him.
    /// - The weapon is chosen when the script says it (after its AI_EquipBestMeleeWeapon, which equips right away):
    ///   the equipped one (WeaponDrawRules.ChooseDrawnState).
    /// Owned by NpcAiService.
    /// </summary>
    public class HeroScriptActionDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly ConfigService _configService;

        // The hero's item state for AI_UseItemToState: -1 standing, 0.. the item's states (T_POTION_STAND_2_S0).
        // Back to standing when a game is unloaded.
        private int _itemState = -1;

        public HeroScriptActionDomain()
        {
            GlobalEventDispatcher.UnloadGameStart.AddListener(() => _itemState = -1);
        }

        /// <summary>
        /// The one gate of the hero's script actions (AI_PlayAni, AI_PlayAniBS, AI_Wait, AI_UseItemToState,
        /// AI_DrawWeapon, AI_ReadyMeleeWeapon, AI_ReadyRangedWeapon, AI_ReadySpell, AI_RemoveWeapon): true if npc is
        /// the hero and this domain takes the action. AI_PlayAni, AI_PlayAniBS and AI_Wait always: the VR body decides
        /// (VRHeroBody: whole-body ones play without a camera, the others while a camera shows him). Item states only
        /// with EnableCutsceneCameras (needsCutsceneCamera); weapon draws always (decided: also in dialogs).
        /// </summary>
        public bool IsHandled(NpcInstance npc, bool needsCutsceneCamera)
        {
            return npc.IsHero(_gameStateService.GothicVm) &&
                   (!needsCutsceneCamera || _configService.Dev.EnableCutsceneCameras);
        }

        /// <summary>
        /// The step at its turn among the hero's lines in a dialog, else now.
        /// </summary>
        public void RunInScriptOrder(NpcContainer hero, string what, Action step)
        {
            var dialogs = _gameStateService.Dialogs;
            var lineQueueNpc = dialogs.IsInDialog ? dialogs.HeroLineQueueNpc ?? dialogs.CurrentDialogNpc : null;
            if (lineQueueNpc?.Props == null || lineQueueNpc == hero)
            {
                step();
                return;
            }

            lineQueueNpc.Props.AnimationQueue.Enqueue(new RunCallback(lineQueueNpc, step));
            if (what != null)
                Logger.Log($"[HeroScript] {what} queued after the lines of " +
                           $"{lineQueueNpc.Instance.GetName(NpcNameSlot.Slot0)}", LogCat.Ai);
        }

        /// <summary>
        /// AI_DrawWeapon / AI_ReadyMeleeWeapon / AI_ReadyRangedWeapon / AI_ReadySpell on the hero.
        /// </summary>
        public void Draw(NpcContainer hero, WeaponDrawRequest request)
        {
            if (hero?.Props == null)
                return;

            var melee = hero.Props.EquippedItems.GetEquippedMeleeWeapon();
            var ranged = hero.Props.EquippedItems.GetEquippedRangedWeapon();
            var meleeState = melee == null
                ? VmGothicEnums.WeaponState.NoWeapon
                : melee.IsTwoHanded() ? VmGothicEnums.WeaponState.W2H : VmGothicEnums.WeaponState.W1H;
            var rangedState = ranged?.GetRangedWeaponState() ?? VmGothicEnums.WeaponState.NoWeapon;
            var state = WeaponDrawRules.ChooseDrawnState(request, meleeState, rangedState);
            var item = state is VmGothicEnums.WeaponState.W1H or VmGothicEnums.WeaponState.W2H ? melee
                : WeaponDrawRules.IsRanged(state) ? ranged : null;

            if (state == VmGothicEnums.WeaponState.NoWeapon)
            {
                Logger.Log($"[HeroScript] {request} draw: no such weapon equipped - nothing drawn", LogCat.Ai);
                return;
            }

            var what = $"{request} draw -> {state} ({item?.Name ?? "no item"})";
            Logger.Log($"[HeroScript] {what}", LogCat.Ai);
            RunInScriptOrder(hero, what, () => GlobalEventDispatcher.HeroWeaponDrawRequested.Invoke(item, state));
        }

        /// <summary>
        /// AI_RemoveWeapon / AI_UnreadySpell on the hero.
        /// </summary>
        public void Remove(NpcContainer hero)
        {
            if (hero?.Vob == null)
                return;

            Logger.Log($"[HeroScript] Remove weapon (fight mode now {(VmGothicEnums.WeaponState)hero.Vob.FightMode})",
                LogCat.Ai);
            RunInScriptOrder(hero, "remove weapon", GlobalEventDispatcher.HeroWeaponRemoveRequested.Invoke);
        }

        /// <summary>
        /// AI_PlayAni / AI_PlayAniBS on the hero: his body plays it (in a cutscene).
        /// </summary>
        public void PlayAnimation(NpcContainer hero, string animationName)
        {
            RunInScriptOrder(hero, null, () => GlobalEventDispatcher.HeroAnimationRequested.Invoke(animationName));
        }

        public void Wait(NpcContainer hero, float seconds)
        {
            RunInScriptOrder(hero, null, () => GlobalEventDispatcher.HeroWaitRequested.Invoke(seconds));
        }

        /// <summary>
        /// AI_UseItemToState / AI_UseItem on the hero: the item's transitions on his body (T_POTION_STAND_2_S0, ... -
        /// the item itself isn't shown, the effect isn't this).
        /// </summary>
        public void ChangeItemState(NpcContainer hero, int itemIndex, int state)
        {
            var item = _vmCacheService.TryGetItemData(itemIndex);
            if (item == null || string.IsNullOrEmpty(item.SchemeName) || state == _itemState)
                return;

            var step = state > _itemState ? 1 : -1;
            for (var current = _itemState; current != state; current += step)
                PlayAnimation(hero, UseItemToState.GetTransitionAnimation(item.SchemeName, current, current + step));
            Logger.Log($"[HeroScript] {item.Name}: item state {_itemState} -> {state}", LogCat.Ai);
            _itemState = state;
        }
    }
}

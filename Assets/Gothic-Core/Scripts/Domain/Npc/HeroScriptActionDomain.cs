using System;
using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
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
    /// - Outside a dialog his AI_Wait and AI_WaitTillEnd hold back the script calls queued behind them (AI_Function,
    ///   AI_Snd_Play, AI_SetNpcsToState: RunInHeroOrder), like his queue in Gothic. The Chronicles of Myrtana's
    ///   reflecting amulet: the hero waits for the traveller's shot and 2 s more, then his AI_Function ends the scene
    ///   (TRAP90_TESTSHOOT_END). It ran at once - the scene ended before the shot, the shot's camera stayed on.
    /// Owned by NpcAiService.
    /// </summary>
    public class HeroScriptActionDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        // The hero's item state for AI_UseItemToState: -1 standing, 0.. the item's states (T_POTION_STAND_2_S0).
        // Back to standing when a game is unloaded.
        private int _itemState = -1;

        // The hero's queue outside dialogs as far as it holds back what follows: a wait (seconds or an AI_WaitTillEnd)
        // or a call. Played by one coroutine while it isn't empty; a new run (Clear) stops the old one.
        private readonly Queue<(float Seconds, WaitTillEnd WaitTillEnd, Action Call, string What)> _heroSteps = new();
        private bool _isPlayingHeroSteps;
        private int _heroStepsRun;

        public HeroScriptActionDomain()
        {
            GlobalEventDispatcher.UnloadGameStart.AddListener(() =>
            {
                _itemState = -1;
                ClearHeroSteps();
            });
        }

        /// <summary>
        /// AI_WaitTillEnd(hero, other) outside a dialog: the calls queued on him behind it wait until other did what
        /// he had been given up to now (the WaitTillEnd's own rule).
        /// </summary>
        public void AddWaitTillEnd(WaitTillEnd wait)
        {
            if (wait != null && !_gameStateService.Dialogs.IsInDialog)
                AddHeroStep((0f, wait, null, null));
        }

        /// <summary>
        /// A script call queued on the hero (AI_Function, AI_Snd_Play, AI_SetNpcsToState): at once, or behind his
        /// waits that still run.
        /// </summary>
        public void RunInHeroOrder(string what, Action call)
        {
            if (!_isPlayingHeroSteps)
            {
                call();
                return;
            }

            Logger.Log($"[HeroScript] {what ?? "A call"} waits behind the hero's {_heroSteps.Count} queued wait(s)",
                LogCat.Ai);
            _heroSteps.Enqueue((0f, null, call, what));
        }

        /// <summary>
        /// Npc_ClearAIQueue(hero), a game unloaded: his waits and the calls behind them are dropped, like the engine.
        /// </summary>
        public void ClearHeroSteps()
        {
            if (_heroSteps.Count > 0)
                Logger.Log($"[HeroScript] {_heroSteps.Count} queued wait(s)/call(s) of the hero dropped", LogCat.Ai);
            _heroSteps.Clear();
            _heroStepsRun++;
            _isPlayingHeroSteps = false;
        }

        private void AddHeroStep((float Seconds, WaitTillEnd WaitTillEnd, Action Call, string What) step)
        {
            _heroSteps.Enqueue(step);
            if (_isPlayingHeroSteps)
                return;

            _isPlayingHeroSteps = true;
            _unityMonoService.StartCoroutine(PlayHeroSteps(++_heroStepsRun));
        }

        private IEnumerator PlayHeroSteps(int run)
        {
            while (run == _heroStepsRun && _heroSteps.Count > 0)
            {
                var step = _heroSteps.Peek();
                if (step.Call != null)
                {
                    // Dequeued first: the call may clear the queue or queue more.
                    _heroSteps.Dequeue();
                    Logger.Log($"[HeroScript] {step.What ?? "A call"} runs at its turn in the hero's queue", LogCat.Ai);
                    try
                    {
                        step.Call();
                    }
                    catch (Exception e)
                    {
                        Logger.LogError($"[HeroScript] {step.What ?? "A call"} of the hero failed: {e}", LogCat.Ai);
                    }
                    continue;
                }

                var waited = 0f;
                while (run == _heroStepsRun &&
                       (step.WaitTillEnd != null ? !step.WaitTillEnd.IsFinished() : waited < step.Seconds))
                {
                    yield return null;
                    waited += UnityEngine.Time.deltaTime;
                }

                if (run == _heroStepsRun)
                    _heroSteps.Dequeue();
            }

            if (run == _heroStepsRun)
                _isPlayingHeroSteps = false;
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

        /// <summary>
        /// AI_Wait on the hero: his body waits (VRHeroBody), and outside a dialog the calls queued behind it too.
        /// </summary>
        public void Wait(NpcContainer hero, float seconds)
        {
            RunInScriptOrder(hero, null, () => GlobalEventDispatcher.HeroWaitRequested.Invoke(seconds));
            if (seconds > 0f && !_gameStateService.Dialogs.IsInDialog)
                AddHeroStep((seconds, null, null, null));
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

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Adapters.Properties;
using Gothic.Core.Domain.Dialog;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Domain.Npc.Actions;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Dialog;
using Gothic.Core.Services;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Coop;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.Vm;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;
using Object = UnityEngine.Object;

namespace Gothic.Core.Manager
{
    public class DialogService
    {
        [Inject] private readonly CoopService _coopService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ContextDialogService _contextDialogService;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly VmService _vmService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly UnityMonoService _unityMonoService;
        [Inject] private readonly TradeService _tradeService;

        /// <summary>
        /// Set while a mob dialog (MOBSI, e.g. G2 shrine: [onStateFunc]_S1 -> AI_ProcessInfos(hero)) is open.
        /// The dialog box is shown at this anchor next to the mob instead of at an NPC.
        /// </summary>
        public GameObject MobDialogAnchor { get; private set; }

        private const float _heroQueueActionTimeout = 30f;
        // The ambient lines NPCs say to each other (ZS_Smalltalk: $SMALLTALK01...).
        private const string _smalltalkSvmPrefix = "SMALLTALK";
        private bool _isHeroQueueRunning;
        // Counts the hero queue's runs: a run that isn't the last one stops (a new mob dialog started meanwhile).
        private int _heroQueueRun;

        /// <summary>
        /// A dialog is open or the hero's queue is about to open one (a mob's _S1 queued AI_ProcessInfos). Like the
        /// engine, no mob is used then: a second grab at a bed started a new mob dialog that destroyed the open one's
        /// anchor - with the dialog box on it - and every dialog after failed (Bartok turned to the hero, said nothing).
        /// </summary>
        public bool IsBusy => _gameStateService.Dialogs.IsInDialog || _isHeroQueueRunning;

        /// <summary>
        /// The hero's AI queue is played right now (RunHeroQueue). Else nothing plays it - the player moves the VR hero.
        /// </summary>
        public bool IsHeroQueueRunning => _isHeroQueueRunning;

        private readonly DialogHeroHoldDomain _heroHoldDomain = new DialogHeroHoldDomain().Inject();
        private readonly HeroMonologueDomain _heroMonologueDomain = new HeroMonologueDomain().Inject();
        private readonly DialogHighlightDomain _highlightDomain = new();
        private readonly SceneLinesDomain _sceneLines = new SceneLinesDomain().Inject();

        // Set by its events: CutsceneCameraService -> DialogService is a DI cycle.
        private bool _isCutsceneCameraPlaying;
        private bool _hasLoggedTalkRefused;
        private bool _hasLoggedSmalltalkSubtitleHidden;

        /// <summary>
        /// A dialog with more than one NPC (LeGo).
        /// </summary>
        public TrialogueDomain Trialogue { get; } = new TrialogueDomain().Inject();

        /// <summary>
        /// The hero is in a scene: a dialog, a trialogue, a cutscene camera or a script's lines said around him
        /// outside a dialog (SceneLinesDomain).
        /// </summary>
        public bool IsSceneRunning => _gameStateService.Dialogs.IsInDialog || Trialogue.IsPlaying ||
                                      _isCutsceneCameraPlaying || _sceneLines.IsRunning;

        /// <summary>
        /// This NPC is part of the scene that runs: the dialog partner, in the trialogue or one who says its lines.
        /// </summary>
        public bool IsInScene(NpcContainer npc)
        {
            return npc != null && (npc == _gameStateService.Dialogs.CurrentDialogNpc || Trialogue.IsMember(npc) ||
                                   _sceneLines.IsSpeaker(npc));
        }

        /// <summary>
        /// An NPC's ambient smalltalk ($SMALLTALKxx) is still heard but shows no subtitle while the hero is in a scene
        /// the NPC isn't part of: its subtitle covered the scene's lines (The Chronicles Of Myrtana, a Gothic 2 mod,
        /// Silbach Q108: a farmer's wife over Kurt and Jorn). Warnings, alarms and fight shouts keep theirs. Logged
        /// once per scene.
        /// </summary>
        public bool IsSmalltalkSubtitleHidden(NpcContainer speaker, string svmKey)
        {
            if (string.IsNullOrEmpty(svmKey) || !svmKey.TrimStart('$').StartsWithIgnoreCase(_smalltalkSvmPrefix))
                return false;
            if (!IsSceneRunning)
            {
                _hasLoggedSmalltalkSubtitleHidden = false;
                return false;
            }
            if (IsInScene(speaker))
                return false;

            if (!_hasLoggedSmalltalkSubtitleHidden)
            {
                _hasLoggedSmalltalkSubtitleHidden = true;
                Logger.Log($"[Dialog] {speaker?.Instance.GetName(NpcNameSlot.Slot0)}'s smalltalk ({svmKey}) is " +
                           "heard without a subtitle - the hero is in a scene. Logged once per scene.", LogCat.Dialog);
            }
            return true;
        }

        /// <summary>
        /// The player wants to talk to an NPC (his hand) - not while the hero is in a scene: a dialog started in it
        /// broke it. The Chronicles Of Myrtana (a Gothic 2 mod), Silbach (Q108): a click at Jorn while he and Kurt
        /// talked to the hero, the scene never ended and the player stayed held. Logged once per scene.
        /// </summary>
        public bool IsTalkRefused(NpcContainer npc)
        {
            if (!IsSceneRunning)
            {
                _hasLoggedTalkRefused = false;
                return false;
            }

            if (!_hasLoggedTalkRefused)
            {
                _hasLoggedTalkRefused = true;
                Logger.Log($"[Dialog] No talk with {npc?.Instance.GetName(NpcNameSlot.Slot0)} - a scene runs " +
                           $"(dialog: {_gameStateService.Dialogs.IsInDialog}, trialogue: {Trialogue.IsPlaying}, " +
                           $"camera: {_isCutsceneCameraPlaying}, lines: {_sceneLines.IsRunning}). " +
                           "Logged once per scene.", LogCat.Dialog);
            }
            return true;
        }

        /// <summary>
        /// TextToSpeech toggle. So that the hero isn't repeating what we said already.
        /// </summary>
        public bool SkipNextOutput;
        
        public void Init()
        {
            GlobalEventDispatcher.UnloadGameStart.AddListener(StopDialogOnUnloadGame);
            GlobalEventDispatcher.LoadGameStart.AddListener(_heroMonologueDomain.Stop);
            GlobalEventDispatcher.CutsceneCameraStarted.AddListener(_ => _isCutsceneCameraPlaying = true);
            GlobalEventDispatcher.CutsceneCameraEnded.AddListener(_ => _isCutsceneCameraPlaying = false);
        }

        /// <summary>
        /// Loading a game (or starting a new one) while talking: the dialog partner is destroyed with the world.
        /// The dialog needs to end before, otherwise its coroutines access the destroyed NPC.
        /// </summary>
        private void StopDialogOnUnloadGame()
        {
            // The hero queue's coroutine stops with the scene without its finally - the flag would block mobs (IsBusy).
            _isHeroQueueRunning = false;
            _heroQueueRun++;
            _sceneLines.Clear();
            var dialogNpc = _gameStateService.Dialogs.CurrentDialogNpc;
            if (!_gameStateService.Dialogs.IsInDialog || dialogNpc == null)
                return;

            Logger.Log("[Dialog] A game is loaded - closing the active dialog.", LogCat.Dialog);
            StopDialog(dialogNpc);
        }

        /// <summary>
        /// Whether the NPC has an info of the asked kind (important TRUE: one it starts itself, FALSE: a normal one)
        /// for the hero. Like the engine (OpenGothic npc_checkinfo): not told yet or permanent, and its condition true.
        /// G2's undead dragon asks for a non-important one after his first talk (found on BoroBongo's branch).
        /// </summary>
        public bool ExtCheckInfo(NpcInstance npc, bool important)
        {
            _npcService.SetDialogs(npc.GetUserData());

            return TryGetInfo(npc.GetUserData(), important ? 1 : 0, out _);
        }

        /// <summary>
        /// initialDialogStarting - We only stop current AI routine if this is the first time the dialog box opens/NPC
        ///     talks important things. Otherwise, the ZS_*_End will get called every time we re-open a dialog in between.
        /// </summary>
        public void StartDialog(NpcContainer npcContainer, bool initialDialogStarting)
        {
            // Co-op spectator: only watches the host's dialogs (Docs/coop.md).
            if (!_coopService.IsScriptAuthority)
                return;

            var isFreeMovement = _heroHoldDomain.IsFreeMovementOn();

            // A dialog closed in between (e.g. the NPC drew its weapon) isn't reopened by the NPC's queued
            // StartProcessInfos after its info function.
            if (!initialDialogStarting && !_gameStateService.Dialogs.IsInDialog)
                return;

            // ...and it doesn't start at all when the hero is too far away. Pinned (default): 8 m.
            // Free movement: the hero has to be inside the bubble to read the dialog box - come closer.
            if (initialDialogStarting && !_heroHoldDomain.IsHeroCloseEnoughToStart(npcContainer, isFreeMovement))
            {
                Logger.Log($"[Dialog] {npcContainer.Instance.GetName(NpcNameSlot.Slot0)}: hero farther than " +
                           $"{_heroHoldDomain.GetStartMaxDistance(isFreeMovement)} m - dialog not started",
                    LogCat.Dialog);
                GlobalEventDispatcher.DialogStartRefused.Invoke();
                // Not the cleanup of a dialog with someone else that is going on.
                if (!_gameStateService.Dialogs.IsInDialog || _gameStateService.Dialogs.CurrentDialogNpc == npcContainer)
                    StopDialog(npcContainer);
                return;
            }

            if (initialDialogStarting)
            {
                // Optimization: We expect, that AmbientInfos are assigned before Ai_ProcessInfos() is called.
                _npcService.SetDialogs(npcContainer);

                _contextDialogService.StartDialogInitially();
            }

            _gameStateService.Dialogs.IsInDialog = true;
            GlobalEventDispatcher.DialogOpened.Invoke();
            if (initialDialogStarting)
                _gameStateService.Dialogs.HeroLineQueueNpc = null;
            _gameStateService.Dialogs.CurrentDialogNpc = npcContainer;

            // Mob dialogs have the hero as dialog partner - no head to follow and (free movement) no bubble around
            // itself.
            var isMobDialog = IsMobDialog(npcContainer);

            // The NPC follows the hero with its head (hero's Head is the camera). Daedalus' own AI_LookAtNpc wins.
            if (initialDialogStarting && !isMobDialog && npcContainer.PrefabProps?.AnimationHeadHandler != null)
                npcContainer.PrefabProps.AnimationHeadHandler.StartDialogLookAt(
                    _npcService.GetHeroContainer().PrefabProps.Head);

            _heroHoldDomain.Hold(npcContainer, isFreeMovement, initialDialogStarting, isMobDialog,
                MainSelectionClicked, StopDialog);

            // We are already inside a sub-dialog
            if (_gameStateService.Dialogs.CurrentOptions.Any())
            {
                _contextDialogService.FillDialog(npcContainer.Instance, _gameStateService.Dialogs.CurrentOptions);
                _contextDialogService.ShowDialog(GetDialogGo(npcContainer));
                _gameStateService.Dialogs.IsChoosing = true;
                _gameStateService.Dialogs.ExitInfo = null;
            }
            // There is at least one important entry, the NPC wants to talk to the hero about. Like the engine, after
            // one important info the next one starts by itself (G2 Hanna: her greeting, then the thieves' cellar one),
            // not only when the dialog starts. A permanent important info only at the start - it would repeat forever.
            else if (TryGetImportant(npcContainer, out var infoInstance) &&
                     (initialDialogStarting || infoInstance.Permanent != 1))
            {
                if (!initialDialogStarting)
                    Logger.Log($"[Dialog] {npcContainer.Instance.GetName(NpcNameSlot.Slot0)}: next important info " +
                               $"{infoInstance.Index} (nr {infoInstance.Nr}) starts by itself", LogCat.Dialog);

                _gameStateService.Dialogs.CurrentInstance = infoInstance;
                CallMainInformation(npcContainer, infoInstance);
            }
            else
            {
                var selectableDialogs = new List<InfoInstance>();

                foreach (var dialog in npcContainer.Props.Dialogs)
                {
                    // Dialog is non-permanent and already been told
                    if (dialog.Permanent == 0 && GetInfoState(dialog.Index).Told)
                    {
                        continue;
                    }

                    var conditionResult = CallDialogCondition(npcContainer, dialog.Condition);

                    // Dialog condition is false
                    if (conditionResult == 0)
                    {
                        continue;
                    }

                    // Important infos are the NPC's to start, never a choice for the hero: they have no description
                    // and showed up as an empty option (G2 Hanna's cellar info).
                    if (dialog.Important == 1)
                    {
                        Logger.Log($"[Dialog] {npcContainer.Instance.GetName(NpcNameSlot.Slot0)}: important info " +
                                   $"{dialog.Index} (nr {dialog.Nr}) is not a choice", LogCat.Dialog);
                        continue;
                    }

                    // We can now add the dialog
                    selectableDialogs.Add(dialog);
                }

                selectableDialogs = selectableDialogs.OrderBy(d => d.Nr).ToList();

                if (!selectableDialogs.Any())
                {
                    StopDialog(npcContainer);
                    return;
                }

                _contextDialogService.FillDialog(npcContainer.Instance, selectableDialogs);
                _contextDialogService.ShowDialog(GetDialogGo(npcContainer));
                _gameStateService.Dialogs.IsChoosing = true;
                _gameStateService.Dialogs.ExitInfo = _heroHoldDomain.FindExitInfo(selectableDialogs);
            }
        }

        /// <summary>
        /// A dialog's condition function with self = the NPC, other = the hero.
        /// </summary>
        private int CallDialogCondition(NpcContainer npcContainer, int condition)
        {
            var vm = _gameStateService.GothicVm;
            using (new VmGlobalsScope(vm, npcContainer.Instance, vm.GlobalHero, null))
                return vm.Call<int>(condition);
        }

        /// <summary>
        /// If something is important, then call it automatically.
        /// </summary>
        private bool TryGetImportant(NpcContainer npcContainer, out InfoInstance item)
        {
            return TryGetInfo(npcContainer, 1, out item);
        }

        /// <summary>
        /// The first info (lowest nr) with this "important" value that is available: not told yet (or permanent), its
        /// condition true.
        /// </summary>
        private bool TryGetInfo(NpcContainer npcContainer, int important, out InfoInstance item)
        {
            // Like the engine: lowest nr first.
            foreach (var dialog in npcContainer.Props.Dialogs.OrderBy(d => d.Nr))
            {
                // Not the kind asked for (important or not).
                if (dialog.Important != important)
                {
                    continue;
                }

                // Dialog has already been told.
                if (dialog.Permanent != 1 && GetInfoState(dialog.Index).Told)
                {
                    continue;
                }

                // No dialog condition exists or dialog condition() is false.
                if (dialog.Condition == 0)
                {
                    continue;
                }

                var conditionResult = CallDialogCondition(npcContainer, dialog.Condition);

                if (conditionResult == 0)
                {
                    continue;
                }

                // Dialog is usable.
                item = dialog;
                return true;
            }

            item = null;
            return false;
        }

        public void ExtAiOutput(NpcInstance self, NpcInstance target, string outputName)
        {
            var isHero = IsHero(self);
            if (isHero && IsHeroTalkingToHimself(target))
            {
                _heroMonologueDomain.Say(new Output(
                    new AnimationAction(int0: 0, string0: outputName), self.GetUserData()));
                return;
            }

            // Always the NPC we're talking to!
            var speakerId = GetSpeakerId(self, isHero);

            var npcTalkingTo = isHero ? target : self;

            npcTalkingTo.GetUserData().Props.AnimationQueue.Enqueue(new Output(
                new AnimationAction(int0: speakerId, string0: outputName),
                npcTalkingTo.GetUserData()));
            _sceneLines.OnLineQueued(npcTalkingTo.GetUserData());
            if (isHero)
                _gameStateService.Dialogs.HeroLineQueueNpc = npcTalkingTo.GetUserData();
        }

        /// <summary>
        /// The hero comments on something outside a dialog (e.g. $KEYMISSING at a locked door): voice and subtitle,
        /// fire-and-forget. Takes the first SVM the game has a line for (G1 lacks some of G2's).
        /// </summary>
        public void HeroSaySvm(params string[] svmNames)
        {
            if (_gameStateService.GothicVm.GlobalHero is not NpcInstance hero)
                return;

            var blocks = _gameStateService.Dialogs.CutsceneLibrary?.Blocks;
            foreach (var svmName in svmNames)
            {
                var lineName = $"SVM_{hero.Voice}_{svmName.TrimStart('$')}";
                if (blocks != null &&
                    !blocks.Exists(block => block.Name.Equals(lineName, StringComparison.OrdinalIgnoreCase)))
                    continue;

                Logger.Log($"[Dialog] Hero says {svmName} ({lineName}).", LogCat.Dialog);
                new OutputSvm(new AnimationAction(int0: 0, string0: svmName), GetNpcContainer(hero)).Start();
                return;
            }

            Logger.LogWarning($"[Dialog] Hero has no line for {string.Join(", ", svmNames)}.", LogCat.Dialog);
        }

        /// <summary>
        /// The hero by instance, not by C_NPC.id == 0 - any script can set that. Speaker id 0 marks the hero
        /// in Output/OutputSvm, others get a non-zero one.
        /// </summary>
        public void ExtAiOutputSvmOverlay(NpcInstance npc, NpcInstance target, string svmName)
        {
            var npcContainer = GetNpcContainer(npc);
            var queue = npcContainer.Props.AnimationQueue;
            var svmAction = new OutputSvm(
                new AnimationAction(int0: GetSpeakerId(npcContainer.Instance, IsHero(npc)), string0: svmName,
                    bool0: true),
                npcContainer);

            // Daedalus queues GoToNpc before AI_OutputSVM_Overlay in the same script execution.
            // Reorder so the SVM fires first (fire-and-forget), then the NPC runs.
            if (queue.Count > 0 && queue.Last() is GoToNpc)
            {
                var items = queue.ToArray();
                queue.Clear();
                for (var i = 0; i < items.Length - 1; i++)
                    queue.Enqueue(items[i]);
                queue.Enqueue(svmAction);
                queue.Enqueue(items[items.Length - 1]);
            }
            else
            {
                queue.Enqueue(svmAction);
            }
        }

        public void ExtAiOutputSvm(NpcInstance npc, NpcInstance target, string svmName)
        {
            var isHero = IsHero(npc);

            // He says it to himself, like ExtAiOutput: The Chronicles Of Myrtana's notice board before the first night
            // (NEWSBOARD_SILBACH_S1: B_Say(hero, hero, "$MARVIN_QuestRefused2") - "Mam ważniejsze sprawy na głowie").
            // Not in an NPC's queue, and the hero's own queue only runs in mob dialogs: the line was dropped.
            if (isHero && IsHeroTalkingToHimself(target))
            {
                Logger.Log($"[Dialog] Hero says {svmName} to himself.", LogCat.Dialog);
                _heroMonologueDomain.Say(new OutputSvm(
                    new AnimationAction(int0: 0, string0: svmName), npc.GetUserData()));
                return;
            }

            // Hero SVM: enqueue on target's queue (hero's queue is never processed); hero container provides voice ID.
            if (isHero && target != null)
            {
                // NPC walked to player (e.g. important dialog) — hero's "hey" reactive lines make no sense.
                if (!_gameStateService.Dialogs.WasPlayerInitiated)
                    return;

                var heroContainer = GetNpcContainer(npc);
                target.GetUserData().Props.AnimationQueue.Enqueue(new OutputSvm(
                    new AnimationAction(int0: 0, string0: svmName),
                    heroContainer));
                _gameStateService.Dialogs.HeroLineQueueNpc = target.GetUserData();
                return;
            }

            var npcContainer = GetNpcContainer(npc);
            npcContainer.Props.AnimationQueue.Enqueue(new OutputSvm(
                new AnimationAction(int0: GetSpeakerId(npcContainer.Instance, false), string0: svmName),
                npcContainer));
        }

        /// <summary>
        /// The hero by his instance, not by C_NPC.id 0: when monsters had it too, G2's undead dragon "was the hero" and
        /// his lines went to the hero's queue, which never runs (found on BoroBongo's branch).
        /// </summary>
        private bool IsHero(NpcInstance npc)
        {
            return _gameStateService.GothicVm.GlobalHero is NpcInstance hero && hero.Index == npc.Index;
        }

        /// <summary>
        /// Output and OutputSvm take speaker id 0 for the hero - anybody else without an id gets -1.
        /// </summary>
        private static int GetSpeakerId(NpcInstance npc, bool isHero)
        {
            if (isHero)
                return 0;

            return npc.Id != 0 ? npc.Id : -1;
        }

        public bool ExtInfoManagerHasFinished()
        {
            return !_gameStateService.Dialogs.IsInDialog;
        }

        /// <summary>
        /// We update the Unity cached/created elements only.
        /// </summary>
        public void ExtInfoClearChoices(int info)
        {
            var dialogs = _gameStateService.Dialogs;
            if (IsOtherInfo(info))
                dialogs.OtherInfoOptions.Remove(info);
            else
                dialogs.CurrentOptions.Clear();
        }

        public void ExtInfoAddChoice(int info, string text, int function)
        {
            var dialogs = _gameStateService.Dialogs;
            var option = new DialogOption
            {
                Text = text,
                Function = function
            };

            // Like the engine, the choices belong to the info named: one of another info (The Chronicles Of Myrtana:
            // DIA_Folkard_SQ109_StartQuest fills DIA_Folkard_SQ109_TakeQuest's too) waits there until it is picked.
            // It threw before - and the Info_ClearChoices of that other info had wiped the running one's choices.
            if (IsOtherInfo(info))
            {
                if (!dialogs.OtherInfoOptions.TryGetValue(info, out var options))
                    dialogs.OtherInfoOptions[info] = options = new List<DialogOption>();
                options.Add(option);
                Logger.Log($"[Dialog] Choice '{text}' kept for info {info} (another info than the running " +
                           $"{dialogs.CurrentInstance.Index}).", LogCat.Dialog);
                return;
            }

            // First entry of current dialog to add
            if (dialogs.CurrentInstance == null)
            {
                dialogs.CurrentInstance = dialogs.Instances.FirstOrDefault(i => i.Index == info);
                dialogs.CurrentOptions.Clear();
            }

            dialogs.CurrentOptions.Add(option);
        }

        /// <summary>
        /// The info isn't the one whose choices are shown now.
        /// </summary>
        private bool IsOtherInfo(int info)
        {
            var current = _gameStateService.Dialogs.CurrentInstance;
            return current != null && current.Index != info;
        }

        /// <summary>
        /// Choices another info's function gave this info come up with it (before its own function runs: that one may
        /// clear them).
        /// </summary>
        private void TakeOverKeptChoices(InfoInstance info)
        {
            var dialogs = _gameStateService.Dialogs;
            if (!dialogs.OtherInfoOptions.Remove(info.Index, out var options))
                return;

            dialogs.CurrentOptions.Clear();
            dialogs.CurrentOptions.AddRange(options);
            Logger.Log($"[Dialog] Info {info.Index} comes with {options.Count} choice(s) another info gave it.",
                LogCat.Dialog);
        }

        /// <summary>
        /// Marks a dialog info as told or not, like the engine's oCInfo.told: The Chronicles Of Myrtana's
        /// SetDialogueToldProperty (Q108: Kurt's DIA_Kurt_Q108_AfterPlants comes again). A told non-permanent info
        /// isn't offered any more, Npc_KnowsInfo answers it. Saved with the savegame's info states.
        /// </summary>
        public void SetInfoTold(int informationIndex, bool isTold)
        {
            var symbol = _gameStateService.GothicVm.GetSymbolByIndex(informationIndex);
            if (symbol == null)
            {
                Logger.LogWarning($"[Dialog] SetInfoTold: no symbol {informationIndex} - nothing changed.",
                    LogCat.Dialog);
                return;
            }

            if (isTold)
            {
                AddNpcInfoTold(informationIndex);
            }
            else
            {
                var state = _saveGameService.Save.State;
                for (var i = 0; i < state.InfoStateCount; i++)
                {
                    if (state.GetInfoState(i).Name != symbol.Name)
                        continue;
                    state.SetInfoState(i, new SaveInfoState { Name = symbol.Name, Told = false });
                    break;
                }
            }

            Logger.Log($"[Dialog] Info {symbol.Name} is {(isTold ? "told" : "not told")} now (script).",
                LogCat.Dialog);
        }

        public void ExtAiProcessInfos(NpcInstance npc)
        {
            var props = GetProperties(npc);

            props.AnimationQueue.Enqueue(new StartProcessInfos(new AnimationAction(bool0: true), npc.GetUserData()));
            RunHeroQueueIfMobDialog(npc.GetUserData());
        }

        public void ExtAiStopProcessInfos(NpcInstance npc)
        {
            var props = GetProperties(npc);

            props.AnimationQueue.Enqueue(new StopProcessInfos(new AnimationAction(), npc.GetUserData()));
            RunHeroQueueIfMobDialog(npc.GetUserData());
        }

        /// <summary>
        /// Called right before the mob's [onStateFunc]_S1, which opens the dialog via AI_ProcessInfos(hero).
        /// Choices are C_INFO instances with npc = PC_Hero.
        /// The hero's leftover AI queue is cleared - in VR nothing processes it, it's only run during mob dialogs.
        /// </summary>
        public void PrepareMobDialog(GameObject anchor)
        {
            // The open dialog's box hangs on the old anchor - end it first (moves the box away), or it's destroyed
            // with the anchor and every later dialog fails. MobInteractionService doesn't get here while busy.
            var openDialogNpc = _gameStateService.Dialogs.CurrentDialogNpc;
            if (_gameStateService.Dialogs.IsInDialog && openDialogNpc != null)
            {
                Logger.LogWarning("[MobDialog] A new mob dialog while one is open - closing the open one.",
                    LogCat.Dialog);
                StopDialog(openDialogNpc);
            }

            if (MobDialogAnchor != null)
                DestroyMobDialogAnchor();

            MobDialogAnchor = anchor;
            _isHeroQueueRunning = false;
            _heroQueueRun++;
            _npcService.GetHeroContainer()?.Props.AnimationQueue.Clear();
        }

        /// <summary>
        /// Called after the mob's [onStateFunc]_S1: if it didn't open a dialog, the anchor goes again. What _S1 queued
        /// on the hero without one runs first: The Chronicles Of Myrtana's notice board before the first night
        /// (NEWSBOARD_SILBACH_S1) refuses with AI_UseMob(hero, -1). Nothing ran it - the anchor stayed and the board
        /// stayed in use.
        /// </summary>
        public void ReleaseUnusedMobDialogAnchor()
        {
            if (MobDialogAnchor == null || _gameStateService.Dialogs.IsInDialog || _isHeroQueueRunning)
                return;

            var hero = _npcService.GetHeroContainer();
            if (hero != null && hero.Props.AnimationQueue.Count > 0)
            {
                Logger.Log("[MobDialog] The mob's _S1 opened no dialog - running its " +
                           $"{hero.Props.AnimationQueue.Count} hero action(s) before the mob rests.", LogCat.Dialog);
                _unityMonoService.StartCoroutine(RunHeroQueueAndReleaseAnchor(hero));
                return;
            }

            DestroyMobDialogAnchor();
        }

        private IEnumerator RunHeroQueueAndReleaseAnchor(NpcContainer hero)
        {
            var anchor = MobDialogAnchor;
            yield return RunHeroQueue(hero);

            // A queued AI_ProcessInfos opened the dialog after all, or the hero went on to another mob.
            if (MobDialogAnchor == anchor && !_gameStateService.Dialogs.IsInDialog)
                DestroyMobDialogAnchor();
        }

        /// <summary>
        /// The mob dialog is over (or never opened): its anchor goes, the mob the hero used rests again.
        /// </summary>
        private void DestroyMobDialogAnchor()
        {
            Object.Destroy(MobDialogAnchor);
            MobDialogAnchor = null;
            GlobalEventDispatcher.MobDialogEnded.Invoke();
        }

        /// <summary>
        /// Calls a script function with self = hero and runs what it queued on him - in VR nothing else runs the
        /// hero's queue. E.g. PLAYER_MOB_MISSING_ITEM (B_Say_Overlay "$MISSINGITEM"), G2's dig spot B_SCGetTreasure_S1
        /// (B_Say_Overlay "$FOUNDTREASURE" - "I think I found something"). False if the function is missing or failed.
        /// What scenes queued on him before and nobody played (a cutscene's turns and waits) is dropped first, like
        /// PrepareMobDialog does: it ran in front of this function's lines.
        /// </summary>
        public bool CallAsHeroAndRunQueue(string functionName, LogCat cat)
        {
            var heroQueue = _npcService.GetHeroContainer()?.Props.AnimationQueue;
            if (!_isHeroQueueRunning && heroQueue is { Count: > 0 })
            {
                Logger.Log($"[Dialog] {heroQueue.Count} action(s) nobody played are dropped from the hero's queue " +
                           $"before {functionName}.", LogCat.Dialog);
                heroQueue.Clear();
            }

            var isCalled = _vmService.CallAsHero(functionName, cat);
            RunHeroQueue();
            return isCalled;
        }

        /// <summary>
        /// Executes what scripts queued on the hero (e.g. PLAYER_MOB_MISSING_ITEM: B_Say_Overlay "$MISSINGITEM").
        /// </summary>
        public void RunHeroQueue()
        {
            var hero = _npcService.GetHeroContainer();
            if (hero == null || _isHeroQueueRunning)
                return;

            _unityMonoService.StartCoroutine(RunHeroQueue(hero));
        }

        private GameObject GetDialogGo(NpcContainer npcContainer)
        {
            return IsMobDialog(npcContainer) ? MobDialogAnchor : npcContainer.Go;
        }

        private bool IsMobDialog(NpcContainer npcContainer)
        {
            return MobDialogAnchor != null && IsHero(npcContainer);
        }

        private bool IsHero(NpcContainer npcContainer)
        {
            return npcContainer != null && npcContainer == _npcService.GetHeroContainer();
        }

        /// <summary>
        /// The VR hero has no AiHandler. During a mob dialog, its AI queue (StartProcessInfos after a choice,
        /// AI_Output lines, AI_StopProcessInfos) is executed here like AiHandler does for NPCs.
        /// </summary>
        private void RunHeroQueueIfMobDialog(NpcContainer npcContainer)
        {
            if (!IsMobDialog(npcContainer))
                return;

            RunHeroQueue();
        }

        private IEnumerator RunHeroQueue(NpcContainer hero)
        {
            var run = ++_heroQueueRun;
            _isHeroQueueRunning = true;

            // StartCoroutine runs synchronously until the first yield. Wait a frame, so AI_ProcessInfos(hero) called
            // from inside "[onStateFunc]_S1" (GlobalSelf still swapped to the hero) doesn't re-enter here.
            yield return null;

            try
            {
                var queue = hero.Props.AnimationQueue;
                while (run == _heroQueueRun && queue.Count > 0)
                {
                    var action = queue.Dequeue();
                    var startTime = Time.time;
                    var isRunning = TryRunHeroAction(action, isStart: true);

                    while (run == _heroQueueRun && isRunning && !action.IsFinished() &&
                           Time.time - startTime < _heroQueueActionTimeout)
                    {
                        yield return null;
                        isRunning = TryRunHeroAction(action, isStart: false);
                    }
                }
            }
            finally
            {
                // Unity does not dispose stopped coroutines (scene change) - PrepareMobDialog resets the flag again.
                // A newer run keeps it.
                if (run == _heroQueueRun)
                    _isHeroQueueRunning = false;
            }
        }

        /// <summary>
        /// The hero says a line to himself right now (no dialog, nobody else in it), or one waits for its turn.
        /// </summary>
        public bool IsHeroInMonologue => _heroMonologueDomain.IsTalking;

        /// <summary>
        /// Nobody to talk to: he says it to himself (Dolina Zombie: AI_Output(hero, nobody, ...) at places he gets to),
        /// HeroMonologueDomain plays it. In a dialog, a mob's dialog or while the hero's queue runs, a line to himself
        /// (a mob: AI_Output(hero, hero)) stays in the hero's queue, in the dialog's order (RunHeroQueue).
        /// </summary>
        private bool IsHeroTalkingToHimself(NpcInstance target)
        {
            return target?.GetUserData() == null || (IsHero(target) && !IsBusy && MobDialogAnchor == null);
        }

        private bool TryRunHeroAction(AbstractAnimationAction action, bool isStart)
        {
            try
            {
                if (isStart)
                    action.Start();
                else
                    action.Tick();
                return true;
            }
            catch (Exception e)
            {
                Logger.LogWarning($"[MobDialog] Hero action {action.GetType().Name} failed: {e.Message}",
                    LogCat.Dialog);
                return false;
            }
        }

        public void MainSelectionClicked(NpcContainer npcContainer, InfoInstance infoInstance)
        {
            CallMainInformation(npcContainer, infoInstance);
        }

        public void SubSelectionClicked(NpcContainer npcContainer, int dialogId)
        {
            CallInformation(npcContainer, dialogId);
        }

        /// <summary>
        /// The player points at a C_Info line of the dialog box (Gothic's highlighted choice).
        /// </summary>
        public void HighlightInfo(InfoInstance infoInstance)
        {
            _highlightDomain.HighlightInfo(_gameStateService.Dialogs, infoInstance);
        }

        /// <summary>
        /// The player points at a line added with Info_AddChoice.
        /// </summary>
        public void HighlightChoice(DialogOption option)
        {
            _highlightDomain.HighlightChoice(_gameStateService.Dialogs, option);
        }

        /// <summary>
        /// Who says a line of the dialog or of the scene right now (the hero's lines play on the NPC he talks to), null
        /// if nobody does. Not only the dialog partner: The Chronicles Of Myrtana's (a Gothic 2 mod) scenes talk with no
        /// dialog open (Silbach, Q108: Kurt and Jorn), or the other NPC talks in the partner's dialog - their lines
        /// couldn't be skipped.
        /// </summary>
        public NpcContainer GetTalking()
        {
            if (!_gameStateService.Dialogs.IsInDialog)
                return _sceneLines.GetTalking();

            var talking = Trialogue.GetTalking();
            if (talking != null)
                return talking;

            var partner = _gameStateService.Dialogs.CurrentDialogNpc;
            if (partner != null && SceneLinesDomain.IsSaying(partner))
                return partner;
            return _sceneLines.GetTalking() ?? (partner?.Props.CurrentAction is Output ? partner : null);
        }

        /// <summary>
        /// The name of who says the line this NPC plays: the hero's lines play on the NPC he talks to.
        /// </summary>
        public static string GetSpeakerName(NpcContainer talking)
        {
            return talking?.Props.CurrentAction is Output { IsHeroSpeaking: true }
                ? "the hero"
                : talking?.Instance?.GetName(NpcNameSlot.Slot0);
        }

        /// <summary>
        /// Skip/Stop current Dialog's .wav entry now.
        /// </summary>
        public void SkipCurrentDialogLine(NpcProperties props)
        {
            props = Trialogue.GetTalking()?.Props ?? props;
            GlobalEventDispatcher.NpcLineSkipped.Invoke();

            if (props.CurrentAction.GetType() == typeof(Output))
            {
                props.CurrentAction.StopImmediately();
            }
        }

        public void StopDialog(NpcContainer npc)
        {
            Trialogue.Abort();
            // The dialog is over: its choices must not come back with the trade's end.
            _tradeService.End(isResumingDialog: false);
            _gameStateService.Dialogs.CurrentInstance = null;
            _gameStateService.Dialogs.CurrentOptions.Clear();
            _gameStateService.Dialogs.IsInDialog = false;
            _gameStateService.Dialogs.WasPlayerInitiated = false;
            _gameStateService.Dialogs.CurrentDialogNpc = null;
            _gameStateService.Dialogs.HeroLineQueueNpc = null;
            _gameStateService.Dialogs.IsChoosing = false;
            _gameStateService.Dialogs.ExitInfo = null;
            _heroHoldDomain.Release();

            // Only ends the dialog's look-at. One started by Daedalus (e.g. sitting NPCs) stays.
            if (npc.PrefabProps?.AnimationHeadHandler != null)
                npc.PrefabProps.AnimationHeadHandler.StopDialogLookAt();

            _highlightDomain.Clear();
            _contextDialogService.HideDialog();
            _contextDialogService.EndDialog();

            // EndDialog moved the dialog box away from the anchor - it can go now.
            if (IsMobDialog(npc))
                DestroyMobDialogAnchor();

            // Hide subtitles from both dialog partners. A destroyed NPC took its subtitles with it.
            _npcService.GetHeroContainer().PrefabProps.NpcSubtitles.HideSubtitles();
            if (npc.Go != null)
                npc.PrefabProps.NpcSubtitles.HideSubtitles();
        }

        /// <summary>
        /// A C_Info is clicked (main dialog entry)
        /// </summary>
        private void CallMainInformation(NpcContainer npcContainer, InfoInstance infoInstance)
        {
            // Set a new CurrentInstance for potential sub-dialog choices to fetch later.
            _gameStateService.Dialogs.CurrentInstance = npcContainer.Props.Dialogs
                .First(d => d.Information == infoInstance.Information);
            TakeOverKeptChoices(_gameStateService.Dialogs.CurrentInstance);

            // Add entry to list of "told" information if it is main element only. (Sub-dialogs will never be reached again as main one (entry point) is already told)
            AddNpcInfoTold(infoInstance.Index);


            // Delegate remaining tasks to general implementation of CallInformation
            CallInformation(npcContainer, infoInstance.Information, infoInstance.Trade != 0);
        }

        /// <param name="isTrade">The entry is a trade (C_Info.trade): trading starts after its lines instead of the
        /// choices, they come back once trading ends.</param>
        private void CallInformation(NpcContainer npcContainer, int information, bool isTrade = false)
        {
            _contextDialogService.HideDialog();
            _highlightDomain.Clear();
            _gameStateService.Dialogs.IsChoosing = false;
            _gameStateService.Dialogs.ExitInfo = null;

            // Like the engine (OpenGothic GameScript::exec), the chosen choice leaves the list before its function
            // runs: a teacher's "+5"/"+1" function clears the choices and adds both again - removing the chosen one
            // afterwards took the new "+5" away (found on BoroBongo's branch).
            var chosen = _gameStateService.Dialogs.CurrentOptions
                .FirstOrDefault(option => option.Function == information);
            if (chosen != null)
                _gameStateService.Dialogs.CurrentOptions.Remove(chosen);

            // We always need to set "self" before executing any Daedalus function.
            _gameStateService.GothicVm.GlobalSelf = npcContainer.Instance;
            _gameStateService.GothicVm.GlobalOther = _gameStateService.GothicVm.GlobalHero;
            Trialogue.ReturnToLastSpeaker();

            // A failing dialog function (e.g. a mod's external called with an uninitialized NPC) must not skip the
            // queue handling below. Otherwise the choice box never comes back and the dialog soft-locks.
            try
            {
                _gameStateService.GothicVm.Call(information);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Dialog function threw an exception - dialog may be incomplete: {ex}",
                    LogCat.Dialog);
            }

            Trialogue.ReturnToPartner();

            // After the function: the variables it set (Kapitel, MIS_*) are seen now (DialogInfoTold came before).
            GlobalEventDispatcher.DialogInfoFinished.Invoke(information);

            var animationQueue = npcContainer.Props.AnimationQueue;

            // If Daedalus tells us, that the dialog is stopped after this chat (AI_StopProcessInfos), then we're done.
            if (animationQueue.Any(i => i.GetType() == typeof(StopProcessInfos)))
            {
                return;
            }
            // Else we want to have the dialog menu back once all dialog lines are talked.
            else if (isTrade)
            {
                animationQueue.Enqueue(new StartTrade(new AnimationAction(int0: information), npcContainer));
            }
            else
            {
                animationQueue.Enqueue(new StartProcessInfos(
                    new AnimationAction(int0: information), npcContainer));
            }

            RunHeroQueueIfMobDialog(npcContainer);
        }

        public bool ExtNpcKnowsInfo(NpcInstance npc, int informationIndex)
        {
            var infoInstanceName = _gameStateService.GothicVm.GetSymbolByIndex(informationIndex)!.Name;
            var state = _saveGameService.Save.State;
            SaveInfoState foundInfo = default;
            
            for (var i = 0; i < state.InfoStateCount; i++)
            {
                if (state.GetInfoState(i).Name == infoInstanceName)
                {
                    foundInfo = state.GetInfoState(i);
                    break;
                }
            }
            
            // New entry - Add it now
            if (foundInfo.Name == null)
            {
                foundInfo = new()
                {
                    Name = infoInstanceName,
                    Told = false
                };
                _saveGameService.Save.State.AddInfoState(foundInfo);
            }

            return foundInfo.Told;
        }

        private SaveInfoState GetInfoState(int informationIndex)
        {
            var infoInstanceName = _gameStateService.GothicVm.GetSymbolByIndex(informationIndex)!.Name;
            var state = _saveGameService.Save.State;

            for (var i = 0; i < state.InfoStateCount; i++)
            {
                if (state.GetInfoState(i).Name == infoInstanceName)
                {
                    return state.GetInfoState(i);
                }
            }

            // We safely assume, that if an entry doesn't exist in list, it's simply not yet told.
            return default;
        }

        private void AddNpcInfoTold(int informationIndex)
        {
            var infoInstanceName = _gameStateService.GothicVm.GetSymbolByIndex(informationIndex)!.Name;
            var allStates = _saveGameService.Save.State;

            var infoState = new SaveInfoState
            {
                Name = infoInstanceName,
                Told = true
            };
            
            var isStored = false;
            for (var i = 0; i < allStates.InfoStateCount; i++)
            {
                if (allStates.GetInfoState(i).Name == infoInstanceName)
                {
                    allStates.SetInfoState(i, infoState);
                    isStored = true;
                    break;
                }
            }

            // If not yet existing, then create it.
            if (!isStored)
                allStates.AddInfoState(infoState);

            // Before the info function runs: variables it sets are seen at DialogInfoFinished.
            GlobalEventDispatcher.DialogInfoTold.Invoke(informationIndex);
        }

        public bool IsInfoTold(int informationIndex)
        {
            return GetInfoState(informationIndex).Told;
        }

        private GameObject GetGo(NpcInstance npc)
        {
            return npc.GetUserData().Go;
        }

        private NpcContainer GetNpcContainer(NpcInstance npc)
        {
            return npc.GetUserData();
        }

        private NpcProperties GetProperties(NpcInstance npc)
        {
            return npc.GetUserData().Props;
        }
    }
}

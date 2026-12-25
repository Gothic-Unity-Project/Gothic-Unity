using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Models.SaveGames;
using Gothic.Core.Services;
using Gothic.Core.Services.World;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// Global game state stored inside SAVEDAT.SAV: Daedalus globals, game time, guild attitudes and the info list.
    /// Info states (told dialogs) and log topics are written into SaveGame.State directly at runtime
    /// (SaveGameService.SetInfoTold(), StoryService).
    ///
    /// Info list: like Gothic, it holds every C_INFO instance of the scripts (told or not). It's filled once per
    /// SaveGame (PrepareInfoStates()) and never grows while playing: Npc_KnowsInfo of a non-info symbol (e.g. a
    /// script passing INTTOSTRING) is false and adds nothing.
    /// </summary>
    public class SaveGameDaedalusDomain
    {
        private const string _infoClassName = "C_Info";

        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly GameTimeService _gameTimeService;

        // Positions inside the info list of the current SaveGame. Rebuilt whenever the SaveGame is replaced.
        private readonly InfoStateIndex _infoIndex = new();


        public void Flush(SaveGame save)
        {
            var vm = _gameStateService.GothicVm;
            if (vm == null)
            {
                Logger.LogWarning("[SaveGame] GothicVm not available. Daedalus state isn't saved.", LogCat.Loading);
                return;
            }

            var symbolStates = new List<SaveSymbolState>();
            for (var i = 0; i < vm.SymbolCount; i++)
            {
                var symbol = vm.GetSymbolByIndex(i);
                if (!IsSavedSymbol(symbol))
                    continue;

                var values = new List<int>(symbol.Size);
                for (var j = 0; j < symbol.Size; j++)
                    values.Add(symbol.GetInt((ushort)j));

                symbolStates.Add(new SaveSymbolState { Name = symbol.Name, Values = values });
            }
            save.State.SymbolStates = symbolStates;

            var day = _gameTimeService.GetElapsedDays();
            var time = _gameTimeService.GetCurrentTime();
            save.State.Day = day;
            save.State.Hour = time.Hours;
            save.State.Minute = time.Minutes;
            save.Metadata.TimeDay = day;
            save.Metadata.TimeHour = time.Hours;
            save.Metadata.TimeMinute = time.Minutes;

            FlushGuildAttitudes(save);

            Logger.Log($"[SaveGame] Daedalus state: {symbolStates.Count} symbols, {save.State.InfoStateCount} " +
                       $"infos, {save.State.LogTopicCount} log topics, day {day} {time.Hours}:{time.Minutes:D2}.",
                LogCat.Loading);
        }

        /// <summary>
        /// Needs to be called after the VM and guild data is (re)initialized and before NPCs are created.
        /// </summary>
        public void Restore(SaveGame save)
        {
            var vm = _gameStateService.GothicVm;
            if (vm == null)
            {
                Logger.LogError("[SaveGame] GothicVm not available. Daedalus state isn't restored.", LogCat.Loading);
                return;
            }

            var restored = 0;
            var skipped = 0;
            foreach (var state in save.State.SymbolStates)
            {
                var symbol = vm.GetSymbolByName(state.Name);

                // Mods or script updates can remove/rename symbols.
                if (!IsSavedSymbol(symbol))
                {
                    skipped++;
                    continue;
                }

                for (var j = 0; j < state.Values.Count && j < symbol.Size; j++)
                    symbol.SetInt(state.Values[j], (ushort)j);
                restored++;
            }

            _gameTimeService.SetDayAndTime(save.State.Day, save.State.Hour, save.State.Minute);
            RestoreGuildAttitudes(save);

            Logger.Log($"[SaveGame] Daedalus state restored: {restored} symbols ({skipped} skipped), " +
                       $"day {save.State.Day} {save.State.Hour}:{save.State.Minute:D2}.", LogCat.Loading);
        }

        /// <summary>
        /// Call whenever the runtime SaveGame is replaced (new game, loaded, re-opened after saving), after the VM
        /// exists: every C_INFO of the scripts missing in the save's info list is added as not told (a new game,
        /// a script update or a mod adds infos), and the name index is rebuilt. Infos of the save which the scripts
        /// don't know anymore are kept (Gothic keeps them as well).
        /// </summary>
        public void PrepareInfoStates(SaveGame save)
        {
            _infoIndex.Clear();
            var state = save.State;
            var count = state.InfoStateCount;
            for (var i = 0; i < count; i++)
                _infoIndex.Add(state.GetInfoState(i).Name, i);

            var vm = _gameStateService.GothicVm;
            if (vm == null)
            {
                Logger.LogWarning("[SaveGame] GothicVm not available. Info list isn't completed.", LogCat.Loading);
                return;
            }

            var added = 0;
            foreach (var symbol in vm.GetInstanceSymbols(_infoClassName))
            {
                if (_infoIndex.Contains(symbol.Name))
                    continue;

                state.AddInfoState(new SaveInfoState { Name = symbol.Name, Told = false });
                _infoIndex.Add(symbol.Name, count++);
                added++;
            }

            Logger.Log($"[SaveGame] Info list: {count} infos ({added} added from the scripts).", LogCat.Loading);
        }

        /// <summary>
        /// Npc_KnowsInfo: the info was told. Unknown names (no C_INFO) are false.
        /// </summary>
        public bool IsInfoKnown(SaveGame save, string infoName)
        {
            return _infoIndex.TryGetIndex(infoName, out var index) && save.State.GetInfoState(index).Told;
        }

        public void SetInfoTold(SaveGame save, string infoName)
        {
            var infoState = new SaveInfoState { Name = infoName, Told = true };
            if (_infoIndex.TryGetIndex(infoName, out var index))
            {
                save.State.SetInfoState(index, infoState);
                return;
            }

            // Every C_INFO is listed by PrepareInfoStates(). Kept anyway, so a told dialog is never lost.
            Logger.LogWarning($"[SaveGame] Info {infoName} isn't part of the info list. Adding it.", LogCat.Loading);
            _infoIndex.Add(infoName, save.State.InfoStateCount);
            save.State.AddInfoState(infoState);
        }

        /// <summary>
        /// Like original Gothic: global, non-const integer variables. Members (C_NPC.attribute), externals and
        /// function parameters/locals (FUNC.VAR) aren't game state.
        /// </summary>
        public static bool IsSavedSymbol(DaedalusSymbol symbol)
        {
            if (symbol == null || symbol.IsConst || symbol.IsMember || symbol.IsExternal || symbol.IsGenerated)
                return false;
            if (symbol.Type != DaedalusDataType.Int || symbol.Size == 0)
                return false;

            return !symbol.Name.Contains('.');
        }

        private void FlushGuildAttitudes(SaveGame save)
        {
            var attitudes = _gameStateService.GuildAttitudes;
            var guildCount = _gameStateService.GuildCount;
            if (attitudes == null || guildCount == 0)
                return;

            // The table size comes from native ZenKit (G1 42x42, G2 66x66). Cells outside the scripts' guilds keep
            // the native default.
            var table = save.State.GuildAttitudes;
            var size = System.Math.Min(guildCount, table.GetLength(0));
            for (var i = 0; i < size; i++)
            for (var j = 0; j < size; j++)
                table[i, j] = (byte)attitudes[i * guildCount + j];

            save.State.GuildAttitudes = table;
        }

        private void RestoreGuildAttitudes(SaveGame save)
        {
            var attitudes = _gameStateService.GuildAttitudes;
            var guildCount = _gameStateService.GuildCount;
            if (attitudes == null || guildCount == 0)
                return;

            // Older G2 saves can hold a smaller table (42x42): only its cells are overwritten, the other guilds keep
            // their script start values.
            var table = save.State.GuildAttitudes;
            var size = System.Math.Min(guildCount, table.GetLength(0));
            for (var i = 0; i < size; i++)
            for (var j = 0; j < size; j++)
                attitudes[i * guildCount + j] = table[i, j];
        }
    }
}

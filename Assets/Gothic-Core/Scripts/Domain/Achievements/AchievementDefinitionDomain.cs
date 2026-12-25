using System.Collections.Generic;
using System.IO;
using Gothic.Core.Const;
using Gothic.Core.Domain.Files;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Achievements;
using Gothic.Core.Models.Localization;
using Gothic.Core.Services.Config;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Achievements
{
    /// <summary>
    /// Loads the definitions: StreamingAssets/Achievements/g1.json|g2.json, or with a mod (base lists off) the mod's
    /// own &lt;modFolder&gt;/Achievements.json or system/&lt;ini&gt;.achievements.json, else the list Gothic-Unity
    /// ships for it, StreamingAssets/Achievements/Mods/&lt;ini name&gt;/Achievements.json (parsed by
    /// AchievementDefinitionParser). Icon images are resolved against the file's folder. Resolves the script symbols
    /// (a missing one makes the definition unavailable, one warning) and builds the trigger index.
    /// </summary>
    public class AchievementDefinitionDomain
    {
        [Inject] private readonly ConfigService _configService;

        /// <summary>
        /// The definitions of the running game or mod (Load()), empty if it has none.
        /// </summary>
        public List<AchievementDefinition> Definitions { get; private set; } = new();

        /// <summary>
        /// The file's credit (who made its titles, texts, icons), null if it has none.
        /// </summary>
        public LocalizedText Credit { get; private set; }

        /// <summary>
        /// The scripts' own achievement functions the file names, null if none.
        /// </summary>
        public AchievementScriptCalls ScriptCalls { get; private set; }

        /// <summary>
        /// Which facts can complete which definition. Empty until EnsureResolved() found a VM.
        /// </summary>
        public AchievementTriggerIndex Index { get; private set; } = new();

        private bool _isResolved;


        /// <summary>
        /// Reads the definitions of the running game or mod anew. Their symbols are resolved by EnsureResolved().
        /// Throws on IO errors.
        /// </summary>
        public void Load(GameVersion version)
        {
            var file = ReadDefinitions(version);
            Definitions = file.Definitions;
            Credit = file.Credit;
            ScriptCalls = file.ScriptCalls;
            Index = new AchievementTriggerIndex();
            _isResolved = false;
        }

        /// <summary>
        /// Resolves the script symbols and builds the index once a VM exists. True if it happened now.
        /// </summary>
        public bool EnsureResolved(DaedalusVm vm)
        {
            if (_isResolved || vm == null)
                return false;

            Resolve(Definitions, vm);
            Index = BuildIndex(Definitions);
            _isResolved = true;
            return true;
        }

        /// <summary>
        /// One that doesn't parse is skipped with a warning.
        /// </summary>
        private AchievementDefinitionFile ReadDefinitions(GameVersion version)
        {
            var text = ReadDefinitionFile(version, out var folder);
            if (text == null)
                return new AchievementDefinitionFile();

            var errors = new List<string>();
            var file = AchievementDefinitionParser.ParseFile(text, errors);
            foreach (var error in errors)
                Logger.LogWarning($"[Achievements] Definition skipped: {error}", LogCat.Achievements);

            foreach (var definition in file.Definitions)
            {
                definition.Icon.Image = ResolveImage(folder, definition.Icon.Image);
                definition.Icon.LockedImage = ResolveImage(folder, definition.Icon.LockedImage);
            }

            return file;
        }

        private static string ResolveImage(string folder, string image)
        {
            return string.IsNullOrEmpty(image) ? null : Path.Combine(folder, image);
        }

        /// <summary>
        /// The file's text and folder, or null if there is none (a mod without a list: logged, a missing vanilla list
        /// is a warning). Throws on IO errors.
        /// </summary>
        private string ReadDefinitionFile(GameVersion version, out string folder)
        {
            var listsFolder = Path.Combine(Application.streamingAssetsPath, Constants.Achievements.FolderName);
            folder = listsFolder;
            if (!_configService.IsModActive)
            {
                var fileName = version == GameVersion.Gothic1
                    ? Constants.Achievements.G1FileName
                    : Constants.Achievements.G2FileName;
                var path = Path.Combine(listsFolder, fileName);
                var text = StreamingAssetReader.ReadText(path);
                if (text == null)
                    Logger.LogWarning($"[Achievements] {path} is missing or can't be read: no achievements.",
                        LogCat.Achievements);
                return text;
            }

            var modPath = _configService.EffectiveModPath;
            var modFile = string.IsNullOrEmpty(modPath)
                ? null
                : PathExtension.FindIgnoringCase(modPath, Constants.Achievements.ModFileName);
            if (modFile != null)
            {
                folder = Path.GetDirectoryName(modFile);
                return File.ReadAllText(modFile);
            }

            var iniPath = _configService.GothicMod?.IniFilePath;
            var iniFile = string.IsNullOrEmpty(iniPath)
                ? null
                : PathExtension.FindIgnoringCase(Path.GetDirectoryName(iniPath),
                    Path.GetFileNameWithoutExtension(iniPath) + Constants.Achievements.ModIniFileSuffix);
            if (iniFile != null)
            {
                folder = Path.GetDirectoryName(iniFile);
                return File.ReadAllText(iniFile);
            }

            // StreamingAssets can't be listed on Android (inside the APK): the folder name is the mod's ini name as
            // it is, e.g. Mods/TheChroniclesOfMyrtana.
            var iniName = Path.GetFileNameWithoutExtension(_configService.EffectiveModIniFileName);
            var bundledFolder = Path.Combine(listsFolder, Constants.Achievements.BundledModsFolderName, iniName);
            var bundled = StreamingAssetReader.ReadText(Path.Combine(bundledFolder,
                Constants.Achievements.ModFileName));
            if (bundled != null)
            {
                folder = bundledFolder;
                Logger.Log($"[Achievements] Using the list shipped for the mod ({iniName}).", LogCat.Achievements);
                return bundled;
            }

            Logger.Log($"[Achievements] The mod has no own list ({Constants.Achievements.ModFileName} or " +
                       $"<ini>{Constants.Achievements.ModIniFileSuffix}) and none is shipped for {iniName}: no " +
                       "achievements.", LogCat.Achievements);
            return null;
        }

        /// <summary>
        /// Resolves the script symbols of every definition. A missing symbol makes it unavailable (one warning each).
        /// A missing icon item only drops the item from the icon (texture or placeholder instead, one warning).
        /// </summary>
        public void Resolve(List<AchievementDefinition> definitions, DaedalusVm vm)
        {
            foreach (var definition in definitions)
            {
                ResolveIconItem(definition, vm);

                if (TryResolve(definition.Condition, vm, out var missing))
                    continue;

                definition.IsUnavailable = true;
                Logger.LogWarning($"[Achievements] {definition.Id} is unavailable: the scripts have no {missing}.",
                    LogCat.Achievements);
            }
        }

        private static void ResolveIconItem(AchievementDefinition definition, DaedalusVm vm)
        {
            var items = definition.Icon.Items;
            definition.IconItem = vm.FirstExistingInstance(items);
            if (definition.IconItem == null && items.Count > 0)
                Logger.LogWarning($"[Achievements] {definition.Id}: none of its icon items " +
                                  $"({string.Join(", ", items)}) is in the scripts - showing its texture or the " +
                                  "placeholder.", LogCat.Achievements);
        }

        private static bool TryResolve(AchievementCondition condition, DaedalusVm vm, out string missing)
        {
            missing = null;
            switch (condition.Kind)
            {
                case AchievementConditionKind.All:
                case AchievementConditionKind.Any:
                    foreach (var child in condition.Children)
                    {
                        if (!TryResolve(child, vm, out missing))
                            return false;
                    }
                    return true;
                case AchievementConditionKind.LogTopic:
                    var topic = FindSymbol(vm, condition.Name, DaedalusDataType.String, true);
                    condition.ResolvedText = topic?.GetString(0);
                    missing = topic == null ? $"string constant {condition.Name}" : null;
                    return topic != null;
                case AchievementConditionKind.Variable:
                    var variable = FindSymbol(vm, condition.Name, DaedalusDataType.Int, false);
                    condition.ResolvedIndex = variable?.Index ?? -1;
                    missing = variable == null ? $"int variable {condition.Name}" : null;
                    return variable != null && TryResolveValue(condition, vm, out missing);
                case AchievementConditionKind.TrueGuild:
                    condition.ResolvedIndices.Clear();
                    foreach (var name in condition.Names)
                    {
                        if (!TryResolveConstant(vm, name, out var guild))
                        {
                            missing = $"int constant {name}";
                            return false;
                        }
                        condition.ResolvedIndices.Add(guild);
                    }
                    return true;
                case AchievementConditionKind.InfoTold:
                case AchievementConditionKind.Item:
                    return TryResolveIndex(vm, condition.Name, out condition.ResolvedIndex, out missing);
                case AchievementConditionKind.Killed:
                    condition.ResolvedIndices.Clear();
                    foreach (var name in condition.Names)
                    {
                        if (!TryResolveIndex(vm, name, out var index, out missing))
                            return false;
                        condition.ResolvedIndices.Add(index);
                    }
                    return true;
                case AchievementConditionKind.NpcAivar:
                    if (!TryResolveIndex(vm, condition.Name, out condition.ResolvedIndex, out missing))
                        return false;
                    if (!int.TryParse(condition.AivarName, out condition.ResolvedAivarIndex) &&
                        !TryResolveConstant(vm, condition.AivarName, out condition.ResolvedAivarIndex))
                    {
                        missing = $"int constant {condition.AivarName}";
                        return false;
                    }
                    return TryResolveValue(condition, vm, out missing);
                default:
                    return true;
            }
        }

        private static bool TryResolveValue(AchievementCondition condition, DaedalusVm vm, out string missing)
        {
            missing = null;
            if (condition.ValueName == null)
                return true;

            if (TryResolveConstant(vm, condition.ValueName, out condition.Value))
                return true;

            missing = $"int constant {condition.ValueName}";
            return false;
        }

        private static bool TryResolveIndex(DaedalusVm vm, string name, out int index, out string missing)
        {
            var symbol = vm.GetSymbolByName(name);
            index = symbol?.Index ?? -1;
            missing = symbol == null ? $"symbol {name}" : null;
            return symbol != null;
        }

        private static bool TryResolveConstant(DaedalusVm vm, string name, out int value)
        {
            var symbol = FindSymbol(vm, name, DaedalusDataType.Int, true);
            value = symbol?.GetInt(0) ?? 0;
            return symbol != null;
        }

        private static DaedalusSymbol FindSymbol(DaedalusVm vm, string name, DaedalusDataType type, bool isConst)
        {
            var symbol = vm.GetSymbolByName(name);
            return symbol != null && symbol.Type == type && symbol.IsConst == isConst && !symbol.IsMember
                ? symbol
                : null;
        }

        /// <summary>
        /// Which facts can complete which definition. Unavailable definitions aren't indexed.
        /// </summary>
        public static AchievementTriggerIndex BuildIndex(List<AchievementDefinition> definitions)
        {
            var index = new AchievementTriggerIndex();
            foreach (var definition in definitions)
            {
                if (definition.IsUnavailable)
                    continue;

                if (definition.Condition.IsPureVariable)
                    index.VariableDefinitions.Add(definition);
                else
                    AddTriggers(index, definition.Condition, definition);
            }

            return index;
        }

        private static void AddTriggers(AchievementTriggerIndex index, AchievementCondition condition,
            AchievementDefinition definition)
        {
            switch (condition.Kind)
            {
                case AchievementConditionKind.All:
                case AchievementConditionKind.Any:
                    foreach (var child in condition.Children)
                        AddTriggers(index, child, definition);
                    break;
                case AchievementConditionKind.LogTopic:
                    index.Add(AchievementFactKind.LogTopic, condition.ResolvedText ?? condition.Name, definition);
                    break;
                case AchievementConditionKind.TrueGuild:
                    index.Add(AchievementFactKind.TrueGuild, definition);
                    break;
                case AchievementConditionKind.InfoTold:
                    index.Add(AchievementFactKind.InfoTold, condition.ResolvedIndex, definition);
                    break;
                case AchievementConditionKind.Item:
                    index.Add(AchievementFactKind.HeroItem, condition.ResolvedIndex, definition);
                    break;
                case AchievementConditionKind.Killed:
                    foreach (var victim in condition.ResolvedIndices)
                        index.Add(AchievementFactKind.Kill, victim, definition);
                    break;
                case AchievementConditionKind.Counter:
                case AchievementConditionKind.Distinct:
                    index.Add(AchievementFactKind.Counter, condition.Name, definition);
                    break;
                case AchievementConditionKind.ScriptUnlock:
                    index.Add(AchievementFactKind.ScriptUnlock, condition.Name, definition);
                    break;
            }
        }
    }
}

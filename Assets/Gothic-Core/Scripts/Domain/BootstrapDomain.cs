using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Gothic.Core.Const;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.UI;
using Gothic.Core.Services.Vm;
using Gothic.Services.UI;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain
{
    public class BootstrapDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly LocalizationService _localizationService;
        [Inject] private readonly VmExternalService _vmExternalService;
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly VideoService _videoService;
        [Inject] private readonly FontService _fontService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;

        
        public BootstrapDomain()
        {
            GlobalEventDispatcher.LoadGameStart.AddListener(OnLoadGameStart);
        }
        
        public void Boot()
        {
            LoadGothicVm();
            LoadMiscVMs();
            SetLanguage();
            LoadDialogs();
            LoadSubtitles();
            LoadVideos();
            LoadFonts();
            LoadGuildData();

            GlobalEventDispatcher.ZenKitBootstrapped.Invoke();
        }

        /// <summary>
        /// We set language based on one of the first Daedalus string constants loaded inside DaedalusVm.
        /// We check for expected values with different StringEncoding values. As they're always converted to UTF-8,
        /// we can easily check them for a match.
        /// </summary>
        private void SetLanguage()
        {
            // cs
            if (CheckEncoding(StringEncoding.CentralEurope, "MOBNAME_CRATE", "Bedna"))
                _localizationService.SetLanguage("cs", StringEncoding.CentralEurope);
            // pl - 2x: "Skrzynka" is used by some mods (e.g. G2 Renovation) instead of vanilla "Skrzynia"
            else if (CheckEncoding(StringEncoding.CentralEurope, "MOBNAME_CRATE", "Skrzynia", "Skrzynka"))
                _localizationService.SetLanguage("pl", StringEncoding.CentralEurope);
            // ru - 2x: "Ящик" is used by some mods (e.g. Dolina Zombie) instead of vanilla "Коробка"
            else if (CheckEncoding(StringEncoding.EastEurope, "MOBNAME_CRATE", "Коробка", "Ящик"))
                _localizationService.SetLanguage("ru", StringEncoding.EastEurope);
            // de
            else if (CheckEncoding(StringEncoding.WestEurope, "MOBNAME_CRATE", "Kiste"))
                _localizationService.SetLanguage("de", StringEncoding.WestEurope);
            // en - 2x as G1 vs G2 use a different value for it
            else if (CheckEncoding(StringEncoding.WestEurope, "MOBNAME_CRATE", "Crate", "Box"))
                _localizationService.SetLanguage("en", StringEncoding.WestEurope);
            // es
            else if (CheckEncoding(StringEncoding.WestEurope, "MOBNAME_CRATE", "Caja"))
                _localizationService.SetLanguage("es", StringEncoding.WestEurope);
            // fr
            else if (CheckEncoding(StringEncoding.WestEurope, "MOBNAME_CRATE", "Boite"))
                _localizationService.SetLanguage("fr", StringEncoding.WestEurope);
            // it
            else if (CheckEncoding(StringEncoding.WestEurope, "MOBNAME_CRATE", "Cassa"))
                _localizationService.SetLanguage("it", StringEncoding.WestEurope);
            // Nothing found
            // TODO - Potentially re-enable error label on screen to say: We couldn't identify your language.
            // TODO - Add values for Gothic 2
            else if (!TrySetFallbackLanguage())
                throw new CultureNotFoundException("Language couldn't be identified based on current Gothic " +
                                                   "installation. Set unityFallbackLanguage in the mod's ini " +
                                                   "to boot anyway.");
        }

        /// <summary>
        /// Mods frequently rename MOBNAME_CRATE (the auto-detection probe constant), which would
        /// otherwise hard-fail the boot. The unityFallbackLanguage entry in the mod's ini lets
        /// the mod author/user pick the language manually for such installations.
        /// </summary>
        private bool TrySetFallbackLanguage()
        {
            var fallback = _configService.GothicMod?.UnityFallbackLanguage.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(fallback))
                return false;

            var encoding = fallback switch
            {
                "cs" or "pl" => StringEncoding.CentralEurope,
                "ru" => StringEncoding.EastEurope,
                "de" or "en" or "es" or "fr" or "it" => StringEncoding.WestEurope,
                _ => (StringEncoding)0
            };
            if (encoding == 0)
            {
                Logger.LogError($"unityFallbackLanguage '{fallback}' is not a known language code " +
                                "(cs, pl, ru, de, en, es, fr, it).", LogCat.ZenKit);
                return false;
            }

            var probeValue = _gameStateService.GothicVm.GetSymbolByName("MOBNAME_CRATE")?.GetString(0) ?? "<missing>";
            Logger.LogWarning($"Language auto-detection failed (MOBNAME_CRATE='{probeValue}') — using " +
                              $"mod ini unityFallbackLanguage '{fallback}'.",
                LogCat.ZenKit);

            StringEncodingController.SetEncoding(encoding);
            _localizationService.SetLanguage(fallback, encoding);
            return true;
        }

        private bool CheckEncoding(StringEncoding encoding, string daedalusConstantToCheck,
            params string[] valuesToCheck)
        {
            StringEncodingController.SetEncoding(encoding);

            var l10nSymbol = _gameStateService.GothicVm.GetSymbolByName(daedalusConstantToCheck)!;
            var l10nString = l10nSymbol.GetString(0);

            return valuesToCheck.Contains(l10nString);
        }

        public void LoadGothicVm()
        {
            _vmExternalService.StopIkarusLeGo();

            _gameStateService.GothicVm = _resourceCacheService.TryGetDaedalusVm("GOTHIC",
                _configService.Dev.EnableIkarusMemory ? CompileIkarusLoops : null);

            _vmExternalService.RegisterExternals();
            LoadIkarusLeGo();

            _npcHelperService.Init();
        }

        private static byte[] CompileIkarusLoops(byte[] scripts)
        {
            try
            {
                var result = IkarusLoopCompiler.Compile(scripts);
                if (result.LoopCount > 0)
                    Logger.Log($"[Ikarus] {result.LoopCount} script loops compiled, {result.SkippedAddresses.Count} " +
                               "functions skipped.", LogCat.ZenKit);
                if (result.NpcFieldCount > 0)
                    Logger.Log($"[Ikarus] {result.NpcFieldCount} oCNpc field accesses read the NPC's C_NPC fields.",
                        LogCat.ZenKit);
                if (result.NpcVariableCount > 0)
                    Logger.Log($"[Ikarus] {result.NpcVariableCount} Hlp_GetNpc variables read the engine's oCNpc " +
                               "fields from our memory.", LogCat.ZenKit);
                return result.Data;
            }
            catch (Exception e)
            {
                Logger.LogError($"[Ikarus] Script loops not compiled, they run once: {e}", LogCat.ZenKit);
                return scripts;
            }
        }

        private void LoadIkarusLeGo()
        {
            var ikarusVersionSymbol = _gameStateService.GothicVm.GetSymbolByName("IKARUS_VERSION");

            // No Ikarus in scripts, nothing to do.
            if (ikarusVersionSymbol == null)
                return;

            var version = ikarusVersionSymbol.GetInt(0);

            if (version != 10202)
            {
                Logger.LogWarning("Ikarus handling tested with version 10202 only. Expect anything and nothing.", LogCat.ZenKit);
            }
            
            _vmExternalService.RegisterIkarusLeGo();
        }
        
        private void LoadMiscVMs()
        {
            _gameStateService.FightVm = _resourceCacheService.TryGetDaedalusVm("FIGHT");
            _gameStateService.MenuVm = _resourceCacheService.TryGetDaedalusVm("MENU");
            _gameStateService.SfxVm = _resourceCacheService.TryGetDaedalusVm("SFX");
            _gameStateService.PfxVm = _resourceCacheService.TryGetDaedalusVm("PARTICLEFX");
            _gameStateService.VfxVm = _resourceCacheService.TryGetDaedalusVm("VISUALFX");
        }

        /// <summary>
        /// Every game start gets a fresh Gothic VM, and its own dialogs (C_Info): initialized once on the boot VM, what
        /// the scripts write into them during the game went to the new VM's unbound symbols - G1's Cord kept offering
        /// his training (SLD_709_Cord_TRAIN.permanent = 0), G2's anvil choices stayed empty. Found on BoroBongo's
        /// branch.
        /// </summary>
        private void OnLoadGameStart()
        {
            LoadGothicVm();

            _gameStateService.Dialogs.Instances.Clear();
            LoadDialogs();
        }

        /// <summary>
        /// We load all dialogs once per VM and assign them to the appropriate NPCs once spawned.
        /// </summary>
        private void LoadDialogs()
        {
            var infoInstances = _gameStateService.GothicVm.GetInstanceSymbols("C_Info")
                .Select(symbol => _gameStateService.GothicVm.InitInstance<InfoInstance>(symbol))
                .ToList();

            infoInstances.ForEach(i => _gameStateService.Dialogs.Instances.Add(i));
        }

        private void LoadSubtitles()
        {
            var rootPath = _contextGameVersionService.RootPath;
            var suffixes = new[] { _contextGameVersionService.CutsceneFileSuffix, "BIN", "CSL" };

            // VDFS/ is checked first — it holds the mod's OU.BIN extracted from DM_Speech.mod.
            // ZenKit's CutsceneLibrary has no VFS support, so this is the only way to load mod subtitles.
            // Any case: G2's file is _work/Data/Scripts/CONTENT/CUTSCENE/ou.bin (Linux didn't find it).
            var cutscenePath = new[] { "VDFS/_WORK", "_work" }
                .SelectMany(folder => suffixes.Select(suffix =>
                    PathExtension.FindIgnoringCase(rootPath, folder, "DATA/scripts/content/CUTSCENE", $"OU.{suffix}")))
                // Empty files are placeholders (The Chronicles Of Myrtana: the real ones are in its .mod archives).
                .FirstOrDefault(path => path != null && IsNonEmptyFile(path)) ?? ExtractCutsceneFromVfs(suffixes);

            if (cutscenePath == null)
            {
                Logger.LogWarning("OU.BIN/CSL not found — dialog subtitles disabled.", LogCat.Dialog);
                return;
            }

            // A broken library costs the subtitles, not the whole boot (the menu never came up).
            try
            {
                Logger.Log($"Loading CutsceneLibrary from: {cutscenePath}", LogCat.Dialog);
                _gameStateService.Dialogs.CutsceneLibrary = new(cutscenePath);
            }
            catch (Exception e)
            {
                Logger.LogWarning($"CutsceneLibrary {cutscenePath} couldn't be loaded ({e.Message}) — dialog subtitles " +
                                  "disabled.", LogCat.Dialog);
            }
        }

        private static bool IsNonEmptyFile(string path)
        {
            return File.Exists(path) && new FileInfo(path).Length > 0;
        }

        /// <summary>
        /// The OU library from the mounted archives (mods ship it in their .mod files), written to a temporary file:
        /// CutsceneLibrary only reads files on disk.
        /// </summary>
        private string ExtractCutsceneFromVfs(string[] suffixes)
        {
            foreach (var suffix in suffixes.Distinct())
            {
                var bytes = _resourceCacheService.Vfs.Find($"OU.{suffix}")?.Buffer.Bytes;
                if (bytes == null || bytes.Length == 0)
                    continue;

                var path = Path.Combine(UnityEngine.Application.temporaryCachePath, $"OU{_configService.ModCacheSuffix}.{suffix}");
                File.WriteAllBytes(path, bytes);
                Logger.Log($"OU.{suffix} taken from the mounted archives ({bytes.Length} bytes)", LogCat.Dialog);
                return path;
            }
            return null;
        }

        private void LoadVideos()
        {
            _videoService.InitVideos();
        }

        private void LoadFonts()
        {
            _fontService.Create();
        }

        /// <summary>
        /// Only the human block of the guild table comes from the scripts (GIL_ATTITUDES) - everything else stayed 0 =
        /// ATT_HOSTILE: an orc warrior and an orc scout were enemies, and when one drew its weapon against the hero the
        /// others attacked it. Orcs of all castes are friends, and every monster guild is friendly to itself.
        /// Scripts can still change it (Wld_SetGuildAttitude).
        /// </summary>
        private void InitMonsterGuildAttitudes()
        {
            var count = _gameStateService.GuildCount;
            var friendly = (int)VmGothicEnums.Attitude.Friendly;
            // From the scripts - G1 and G2 number their guilds differently.
            var humanSeparator = _gameStateService.GuildSeparatorHuman;
            var firstOrcGuild = _gameStateService.GuildSeparatorOrc + 1;

            for (var guild = humanSeparator + 1; guild < count; guild++)
                _gameStateService.GuildAttitudes[guild * count + guild] = friendly;

            for (var guild1 = firstOrcGuild; guild1 < count; guild1++)
                for (var guild2 = firstOrcGuild; guild2 < count; guild2++)
                    _gameStateService.GuildAttitudes[guild1 * count + guild2] = friendly;
        }

        private void LoadGuildData()
        {
            var guildMax = _gameStateService.GothicVm.GetSymbolByName(DaedalusConst.GuildMaxValue);

            _gameStateService.GuildCount = guildMax?.GetInt(0) ?? 0;

            var tablesize = _gameStateService.GothicVm.GetSymbolByName(DaedalusConst.GuildHumanAttitudesSize);
            _gameStateService.GuildHumanCount = (int)(tablesize != null ? Math.Sqrt(tablesize.GetInt(0)) : 0);

            var vm = _gameStateService.GothicVm;
            var humanSeparator = vm.GetSymbolByName(DaedalusConst.GuildSeparatorHuman)?.GetInt(0);
            var orcSeparator = vm.GetSymbolByName(DaedalusConst.GuildSeparatorOrc)?.GetInt(0);
            if (humanSeparator.HasValue && orcSeparator.HasValue)
            {
                _gameStateService.GuildSeparatorHuman = humanSeparator.Value;
                _gameStateService.GuildSeparatorOrc = orcSeparator.Value;
            }
            else
                Logger.LogWarning("GIL_SEPERATOR_HUM/ORC not found - using G1's guild separators.", LogCat.Npc);

            _gameStateService.GuildAttitudes = new int[_gameStateService.GuildCount * _gameStateService.GuildCount];
            InitMonsterGuildAttitudes();

            var id = _gameStateService.GothicVm.GetSymbolByName(DaedalusConst.GuildValuesInstance);
            if (id == null)
            {
                return;
            }

            _gameStateService.GuildValues = _gameStateService.GothicVm.InitInstance<GuildValuesInstance>(id);

            if (_contextGameVersionService.IsGothic2())
            {
                // In G2, the Daedalus way of setting Human attitudes between each others is commented out with:
                // >>> func void B_InitGuildAttitudes ()
                // >>> ***NICHT machen!***
                // We therefore set these values now.
                _vmExternalService.ExchangeGuildAttitudes(DaedalusConst.GuildHumanAttitudesArray);
            }
            
            // TODO - Can be removed? -> When Gil_Values is instanciated inside G1 Daedalus, all values are already filled. No need to copy Human values into it.
            // for (var i = 0; i < (int)VmGothicEnums.Guild.GIL_PUBLIC; ++i)
            // {
            //     _gameStateService.GuildValues.SetWaterDepthKnee(i, _gameStateService.GuildValues.GetWaterDepthKnee((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetWaterDepthChest(i, _gameStateService.GuildValues.GetWaterDepthChest((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetJumpUpHeight(i, _gameStateService.GuildValues.GetJumpUpHeight((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetSwimTime(i, _gameStateService.GuildValues.GetSwimTime((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetDiveTime(i, _gameStateService.GuildValues.GetDiveTime((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetStepHeight(i, _gameStateService.GuildValues.GetStepHeight((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetJumpLowHeight(i, _gameStateService.GuildValues.GetJumpLowHeight((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetJumpMidHeight(i, _gameStateService.GuildValues.GetJumpMidHeight((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetSlideAngle(i, _gameStateService.GuildValues.GetSlideAngle((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetSlideAngle2(i, _gameStateService.GuildValues.GetSlideAngle2((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetDisableAutoRoll(i, _gameStateService.GuildValues.GetDisableAutoRoll((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetSurfaceAlign(i, _gameStateService.GuildValues.GetSurfaceAlign((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetClimbHeadingAngle(i, _gameStateService.GuildValues.GetClimbHeadingAngle((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetClimbHorizAngle(i, _gameStateService.GuildValues.GetClimbHorizAngle((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetClimbGroundAngle(i, _gameStateService.GuildValues.GetClimbGroundAngle((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFightRangeBase(i, _gameStateService.GuildValues.GetFightRangeBase((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFightRangeFist(i, _gameStateService.GuildValues.GetFightRangeFist((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFightRangeG(i, _gameStateService.GuildValues.GetFightRangeG((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFightRange1Hs(i, _gameStateService.GuildValues.GetFightRange1Hs((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFightRange1Ha(i, _gameStateService.GuildValues.GetFightRange1Ha((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFightRange2Hs(i, _gameStateService.GuildValues.GetFightRange2Hs((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFightRange2Ha(i, _gameStateService.GuildValues.GetFightRange2Ha((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFallDownHeight(i, _gameStateService.GuildValues.GetFallDownHeight((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetFallDownDamage(i, _gameStateService.GuildValues.GetFallDownDamage((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetBloodDisabled(i, _gameStateService.GuildValues.GetBloodDisabled((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetBloodMaxDistance(i, _gameStateService.GuildValues.GetBloodMaxDistance((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetBloodAmount(i, _gameStateService.GuildValues.GetBloodAmount((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetBloodFlow(i, _gameStateService.GuildValues.GetBloodFlow((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetTurnSpeed(i, _gameStateService.GuildValues.GetTurnSpeed((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetBloodEmitter(i, _gameStateService.GuildValues.GetBloodEmitter((int)VmGothicEnums.Guild.GIL_HUMAN));
            //     _gameStateService.GuildValues.SetBloodTexture(i, _gameStateService.GuildValues.GetBloodTexture((int)VmGothicEnums.Guild.GIL_HUMAN,0)); //TODO: PR FIX to zenkitcs, getter should have only 1 param not 2
            // }
        }
    }
}

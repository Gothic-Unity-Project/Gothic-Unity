using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Doc;
using Gothic.Core.Services;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// The Chronicles Of Myrtana 2.0 (a Gothic 2 mod) shows its maps without Doc_*: SPRITEMAP_INIT draws the texture
    /// as a LeGo sprite on the screen and the hero's arrow on it every frame (SPRITEMAP_LOOP), SPRITEMAP_DESTROY takes
    /// it away. The map items (USE_MAP_SILBACH, ...) call it and the notice boards' "Show the village map" choice
    /// (PC_NEWSBOARD_SILBACH_SHOWMAP_INFO, its "Back" calls SPRITEMAP_DESTROY). LeGo's sprites aren't drawn here -
    /// both are ours: the map is a document map (DocService.ShowMap) on the read item or next to the notice board.
    /// As in the script, a map shown in a dialog goes when the dialog ends (SPRITEMAP_DELETEONINFOMANAGEREND).
    /// One per Gothic VM, owned by VmIkarusLeGoDomain.
    /// </summary>
    public class KmSpriteMapDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly DocService _docService;

        // The Chronicles Of Myrtana's GOTHIC.DAT (2026-12): SPRITEMAP_INIT(minX, maxY, maxX, minY, mapTex, rotate90,
        // currentLevel, mapLevel) - world X/Z edges in cm, the hero's arrow only if mapLevel == currentLevel.
        private const string _initFunction = "SPRITEMAP_INIT";
        private const string _destroyFunction = "SPRITEMAP_DESTROY";

        // The map the scripts showed last, null after SPRITEMAP_DESTROY.
        private DocModel _shownMap;
        private bool _isListening;

        public KmSpriteMapDomain()
        {
            this.Inject();
        }

        public void Init(VmExternalGuard guard)
        {
            var vm = _gameStateService.GothicVm;
            if (!vm.HasSignature(_initFunction, null, typeof(int), typeof(int), typeof(int), typeof(int),
                    typeof(string), typeof(int), typeof(int), typeof(int)))
                return;

            guard.OverrideFunction<int, int, int, int, string, int, int, int>(_initFunction, ShowMap);
            if (vm.HasSignature(_destroyFunction, null))
                guard.OverrideFunction(_destroyFunction, HideMap);
            GlobalEventDispatcher.MobDialogEnded.AddListener(HideMap);
            _isListening = true;
            Logger.Log($"[KmSpriteMap] {_initFunction} and {_destroyFunction} show the scripts' maps as documents.",
                LogCat.Ui);
        }

        /// <summary>
        /// Before another Gothic VM replaces this one.
        /// </summary>
        public void Stop()
        {
            if (_isListening)
                GlobalEventDispatcher.MobDialogEnded.RemoveListener(HideMap);
            _isListening = false;
            _shownMap = null;
        }

        private void ShowMap(int minX, int maxY, int maxX, int minY, string texture, int rotate90, int currentLevel,
            int mapLevel)
        {
            // Like SPRITEMAP_INIT: one map at a time.
            HideMap();

            // SPRITEMAP_INIT: showCursor = mapLevel == currentLevel && minX != 0.
            var isOfCurrentWorld = mapLevel == currentLevel && minX != 0;
            Logger.Log($"[KmSpriteMap] {_initFunction} '{texture}': X {minX}..{maxX}, Z {minY}..{maxY}, " +
                       $"turned 90: {rotate90 != 0}, level {mapLevel} (hero in {currentLevel}) - hero marker: " +
                       $"{isOfCurrentWorld}", LogCat.Ui);
            _shownMap = _docService.ShowMap(texture, minX, maxY, maxX, minY, isOfCurrentWorld, rotate90 != 0);
        }

        private void HideMap()
        {
            if (_shownMap == null)
                return;

            Logger.Log($"[KmSpriteMap] Map '{_shownMap.Pages[0].Texture}' taken away.", LogCat.Ui);
            _docService.HideDoc(_shownMap);
            _shownMap = null;
        }
    }
}

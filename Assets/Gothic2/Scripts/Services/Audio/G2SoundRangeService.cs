using System;
using Gothic.Core.Logging;
using Gothic.Core.Services;
using Gothic.Core.Services.Context;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.G2.Services.Audio
{
    /// <summary>
    /// An improvement beyond the original game, gated by DeveloperConfig.EnableImprovements (G2 without a mod only):
    /// Fellan's hammering carries 24 m instead of Gothic's 10 m. Every other sound keeps Gothic's range.
    /// </summary>
    public class G2SoundRangeService : IContextSoundRangeService
    {
        [Inject] private readonly GameStateService _gameStateService;

        // Alwin asks "Hörst du nicht das Hämmern?" (DIA_Alwin_Fellan_12_02), but Fellan's HAMMER (R:1000 = 10 m) isn't
        // heard at Alwin's sheep pen ~18 m away. Chosen in play: 24 m reaches the pen, 60 m was heard across the
        // whole harbour.
        private const string _fellanInstanceName = "VLK_480_Fellan";
        private const string _hammerSfxName = "HAMMER";
        private const float _hammerRangeMeters = 24f;

        // Not resolved yet: the VM is loaded after the game version module is registered.
        private const int _unresolvedIndex = -2;
        // -1 if Fellan isn't in the scripts: no NPC matches then (mobs pass -1 and are skipped before the compare).
        private int _fellanIndex = _unresolvedIndex;


        public float GetRangeMeters(int npcInstanceIndex, string sfxName, float gothicRangeMeters)
        {
            if (_fellanIndex == _unresolvedIndex)
                ResolveFellanIndex();

            if (npcInstanceIndex < 0 || npcInstanceIndex != _fellanIndex)
                return gothicRangeMeters;

            return string.Equals(sfxName, _hammerSfxName, StringComparison.OrdinalIgnoreCase)
                ? _hammerRangeMeters
                : gothicRangeMeters;
        }

        private void ResolveFellanIndex()
        {
            var vm = _gameStateService.GothicVm;
            if (vm == null)
                return;

            var symbol = vm.GetSymbolByName(_fellanInstanceName);
            if (symbol == null)
            {
                _fellanIndex = -1;
                Logger.LogWarning($"[SoundRange] {_fellanInstanceName} not found in the scripts - his hammering " +
                                  "keeps Gothic's range.", LogCat.Audio);
                return;
            }

            _fellanIndex = symbol.Index;
        }
    }
}

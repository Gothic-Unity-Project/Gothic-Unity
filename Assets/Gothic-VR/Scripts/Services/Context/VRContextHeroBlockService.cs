using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services.Context
{
    /// <summary>
    /// Immersion option heroBlock (Gothic.ini, on by default): the hero blocks while the hero's props say so
    /// (IsBlocking, BlockWeaponMaterial - set by the VR block). Like Gothic's parry it covers what is in front of him:
    /// a hit is blocked if its attacker is within VRConstants.Melee.BlockConeHalfAngle of where the hero looks
    /// (BlockForward, the head) - hits from the sides and behind land. Option directionalBlock off: every side is
    /// covered. The VR block itself (the hero's props) is VRHeroBlockService (player scope).
    /// </summary>
    public class VRContextHeroBlockService : IContextHeroBlockService
    {
        [Inject] private readonly ConfigService _configService;

        // Gothic.ini heroBlock, read on first use and again when the menu changes it.
        private bool? _isOptionOn;

        public VRContextHeroBlockService()
        {
            GlobalEventDispatcher.PlayerPrefUpdated.AddListener(OnPlayerPrefUpdated);
        }

        public bool IsBlocking(NpcContainer hero)
        {
            _isOptionOn ??= _configService.IsGothicOptionOn(VRConstants.IniNames.HeroBlock,
                VRConstants.HeroBlockDefaultValue == 1);
            return _isOptionOn.Value && hero.Props.IsBlocking;
        }

        private void OnPlayerPrefUpdated(string key, object value)
        {
            if (key == VRConstants.IniNames.HeroBlock)
                _isOptionOn = null;
        }

        public int GetBlockWeaponMaterial(NpcContainer hero)
        {
            return hero.Props.BlockWeaponMaterial;
        }

        public bool TryBlock(NpcContainer attacker, NpcContainer hero)
        {
            if (!IsBlocking(hero) || attacker.Go == null || hero.Go == null)
                return false;
            if (!_configService.IsGothicOptionOn(VRConstants.IniNames.DirectionalBlock,
                    VRConstants.DirectionalBlockDefaultValue == 1))
                return true;

            // Seen from above: where the hero looks against where the attacker stands.
            var toAttacker = Vector3.ProjectOnPlane(attacker.Go.transform.position - hero.Go.transform.position,
                Vector3.up);
            var forward = Vector3.ProjectOnPlane(hero.Props.BlockForward, Vector3.up);
            if (toAttacker.sqrMagnitude < 0.0001f || forward.sqrMagnitude < 0.0001f)
                return true;

            var angle = Vector3.Angle(forward, toAttacker);
            if (angle <= VRConstants.Melee.BlockConeHalfAngle)
                return true;

            Logger.Log($"[VRContextHeroBlockService] {attacker.Instance.GetName(NpcNameSlot.Slot0)}'s hit comes from " +
                       $"{angle:0} degrees off where the hero looks - not blocked", LogCat.Fight);
            return false;
        }
    }
}

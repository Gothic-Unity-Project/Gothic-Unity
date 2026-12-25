using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Audio;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Fight
{
    /// <summary>
    /// The sound and particles where two things meet in a fight, like the engine (OpenGothic World::addHitEffect):
    /// CS_[scheme]_[from]_[to] and CPFX_[scheme]_[from]_[to] (or CPFX_[scheme]_METAL/_WOOD/_STONE by the receiver).
    /// IAM: a weapon hits a body, MAM: a fist or jaws hit a body, IAI: weapons clash (a parry), IHL: an item hits the
    /// world. Stateless, owned by FightService (fights) and ItemImpactService (items hitting the world).
    /// </summary>
    public class HitEffectDomain
    {
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly NpcAiService _npcAiService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly MeshService _meshService;

        /// <summary>
        /// A melee hit landed (OpenGothic World::addWeaponHitEffect): the attacker's weapon material against the
        /// receiver's armor - vanilla has sounds for metal and wood armor only, everything else is flesh (FL). Without
        /// a weapon a fist (FI) or a monster's jaws (JA). heroWeapon: the weapon the hero hit with (VR: in his hand,
        /// not equipped). contactPoint: where the hero's weapon touched (VR), else the middle between both. volume: on
        /// top of the sound's own (a spared hit's bump is quieter).
        /// </summary>
        public void PlayWeaponHit(NpcContainer attacker, NpcContainer target, ItemInstance heroWeapon,
            Vector3? contactPoint, float volume = 1f)
        {
            if (attacker.Go == null || target.Go == null)
                return;

            var armor = _npcAiService.ExtGetEquippedArmor(target.Instance);
            var armorMaterial = armor == null ? -1 : armor.Material;
            var to = armorMaterial is (int)VmGothicEnums.ItemMaterial.Metal or (int)VmGothicEnums.ItemMaterial.Wood
                ? GetMaterialTag(armorMaterial)
                : "FL";

            var weapon = heroWeapon.IsMeleeWeapon() ? heroWeapon : GetReadiedMeleeWeapon(attacker);
            var position = contactPoint ??
                           (attacker.Go.transform.position + target.Go.transform.position) * 0.5f +
                           Vector3.up * FightConst.NpcCenterHeight;

            if (weapon != null)
                Play("IAM", GetMaterialTag(weapon.Material), to, position, volume: volume);
            else
                Play("MAM", attacker.IsHuman() ? "FI" : "JA", to, position, volume: volume);
        }

        /// <summary>
        /// Weapons clash (OpenGothic World::addWeaponBlkEffect). G1 has only CS_IAI_ME_ME - other pairs take the
        /// generic CS_IAI, and sparks (metal) where the defender's material has no particles of its own.
        /// </summary>
        public void PlayWeaponBlock(int attackerMaterial, int defenderMaterial, Vector3 position)
        {
            Play("IAI", GetMaterialTag(attackerMaterial), GetMaterialTag(defenderMaterial), position, "CS_IAI",
                "CPFX_IAI_METAL");
        }

        /// <summary>
        /// An item hits the world (OpenGothic World::addLandHitEffect, IHL): a dropped sword on stone, a potion on
        /// wood, a held blade against a wall. Without a sound for the pair (or on an unknown surface) the generic
        /// CS_IHL.
        /// </summary>
        public void PlayItemHitsLevel(int itemMaterial, SurfaceMaterial surface, Vector3 position, float volume)
        {
            var to = surface switch
            {
                SurfaceMaterial.Metal => "ME",
                SurfaceMaterial.Stone => "ST",
                SurfaceMaterial.Wood => "WO",
                SurfaceMaterial.Water => "WA",
                SurfaceMaterial.Earth => "EA",
                SurfaceMaterial.Sand => "SA",
                _ => "UD"
            };
            Play("IHL", GetMaterialTag(itemMaterial), to, position, "CS_IHL", volume: volume);
        }

        /// <summary>
        /// CS_[scheme]_[from]_[to] at the position and its particle effect, the fallbacks if the game has none. volume:
        /// on top of the sound's own (C_SFX_DEF).
        /// </summary>
        private void Play(string scheme, string from, string to, Vector3 position, string fallbackSound = null,
            string fallbackPfx = null, float volume = 1f)
        {
            var soundName = $"CS_{scheme}_{from}_{to}";
            var clip = _audioService.GetRandomSoundClip(soundName, out var soundVolume);
            if (clip == null && fallbackSound != null)
                clip = _audioService.GetRandomSoundClip(fallbackSound, out soundVolume);
            if (clip != null)
                _audioService.PlaySfxAtPoint(clip, position, soundVolume * volume);
            else
                Logger.LogEditor($"[HitEffect] No sound {soundName}", LogCat.Fight);

            var pfxName = $"CPFX_{scheme}_{from}_{to}";
            if (_vmCacheService.TryGetPfxData(pfxName) == null)
            {
                pfxName = to switch
                {
                    "ME" => $"CPFX_{scheme}_METAL",
                    "WO" => $"CPFX_{scheme}_WOOD",
                    "ST" => $"CPFX_{scheme}_STONE",
                    _ => fallbackPfx
                };
                if (pfxName == null || _vmCacheService.TryGetPfxData(pfxName) == null)
                    return;
            }

            _meshService.CreateVobPfx(pfxName, position, Quaternion.identity, destroyAfterPlay: true);
        }

        /// <summary>
        /// The weapon in the attacker's hand: his equipped melee weapon while it is drawn, null for fists and claws.
        /// </summary>
        private ItemInstance GetReadiedMeleeWeapon(NpcContainer attacker)
        {
            var fightMode = (VmGothicEnums.WeaponState)attacker.Vob.FightMode;
            if (fightMode is not (VmGothicEnums.WeaponState.W1H or VmGothicEnums.WeaponState.W2H))
                return null;
            return _npcHelperService.ExtNpcGetEquippedMeleeWeapon(attacker.Instance);
        }

        public static string GetMaterialTag(int material)
        {
            return (VmGothicEnums.ItemMaterial)material switch
            {
                VmGothicEnums.ItemMaterial.Wood => "WO",
                VmGothicEnums.ItemMaterial.Stone => "ST",
                VmGothicEnums.ItemMaterial.Leather => "LE",
                VmGothicEnums.ItemMaterial.Clay => "CL",
                VmGothicEnums.ItemMaterial.Glass => "GL",
                _ => "ME"
            };
        }
    }
}

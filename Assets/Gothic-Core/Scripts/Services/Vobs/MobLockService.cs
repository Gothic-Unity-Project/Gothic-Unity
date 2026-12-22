using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Reflex.Attributes;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Vobs
{
    /// <summary>
    /// Platform-neutral rules of a locked door or chest (oCMobLockable::CanOpen): the key in the hero's inventory
    /// opens it, otherwise the hero says what he misses. The platform layer only detects the touch. Which locked
    /// doors an NPC opens: CanNpcOpen.
    /// </summary>
    public class MobLockService
    {
        [Inject] private readonly PlayerService _playerService;
        [Inject] private readonly NpcInventoryService _npcInventoryService;
        [Inject] private readonly VmCacheService _vmCacheService;
        [Inject] private readonly DialogService _dialogService;

        // Fallbacks for G1's smaller SVM set: DialogService takes the first one the game has a line for.
        private static readonly string[] _keyOrPickMissingSvms =
            { DaedalusConst.Svm.PickLockOrKeyMissing, DaedalusConst.Svm.NeedKey, DaedalusConst.Svm.DoesntWork };
        private static readonly string[] _keyMissingSvms =
            { DaedalusConst.Svm.KeyMissing, DaedalusConst.Svm.NeedKey, DaedalusConst.Svm.DoesntWork };
        private static readonly string[] _pickMissingSvms =
            { DaedalusConst.Svm.PickLockMissing, DaedalusConst.Svm.NoMorePicks, DaedalusConst.Svm.DoesntWork };
        private static readonly string[] _neverOpenSvms = { DaedalusConst.Svm.NeverOpen, DaedalusConst.Svm.DoesntWork };

        /// <summary>
        /// Like the engine, the key in the inventory opens the lock: it doesn't have to be taken out of the backpack.
        /// </summary>
        public bool CanHeroOpenWithKey(IVirtualObject lockable)
        {
            var hero = _playerService.HeroContainer;
            if (!HasKey(hero?.Instance, lockable, out var key))
                return false;

            Logger.Log($"[MobLock] Key '{key}' in the inventory opens '{lockable.Name}'.", LogCat.Vob);
            return true;
        }

        /// <summary>
        /// An NPC may open the lockable (AI_UseMob, B_MoveMob's door) - like OpenGothic's needToLockpick for NPCs: an
        /// open lock, a lock without a pick combination, or the key in its inventory. It doesn't unlock it (the
        /// engine's lock is cracked by the player only): the door opens, its lock stays. Without, it stays shut.
        /// </summary>
        public bool CanNpcOpen(IVirtualObject lockable, NpcContainer npc)
        {
            if (!lockable.TryGetLock(out var isLocked, out _, out var pickString) || !isLocked ||
                string.IsNullOrEmpty(pickString) || HasKey(npc?.Instance, lockable, out _))
                return true;

            Logger.LogWarningOnce($"NpcDoorLocked.{npc?.Instance?.Index}.{lockable.Name}",
                $"[NpcDoor] {npc?.Instance?.GetName(NpcNameSlot.Slot0)}: '{lockable.Name}' is locked (pick lock, " +
                "no key) - it stays shut.", LogCat.Ai);
            return false;
        }

        /// <summary>
        /// The lockable's key is in the NPC's (or hero's) inventory.
        /// </summary>
        private bool HasKey(NpcInstance npc, IVirtualObject lockable, out string key)
        {
            if (!lockable.TryGetLock(out _, out key, out _) || string.IsNullOrEmpty(key))
                return false;

            var keyItem = _vmCacheService.TryGetItemData(key);
            if (npc == null || keyItem == null)
            {
                Logger.LogWarning($"[MobLock] Key '{key}' of '{lockable.Name}' can't be checked (NPC or item " +
                                  "instance missing).", LogCat.Vob);
                return false;
            }

            return _npcInventoryService.ExtNpcHasItems(npc, keyItem.Index) > 0;
        }

        /// <summary>
        /// Like oCMobLockable::CanOpen: the SVMs for what the hero misses to open it, best first.
        /// </summary>
        public string[] GetLockedSvms(IVirtualObject lockable)
        {
            lockable.TryGetLock(out _, out var key, out var pickString);
            var hasKey = !string.IsNullOrEmpty(key);
            var hasPick = !string.IsNullOrEmpty(pickString);

            if (hasKey && hasPick)
                return _keyOrPickMissingSvms;
            if (hasKey)
                return _keyMissingSvms;
            return hasPick ? _pickMissingSvms : _neverOpenSvms;
        }

        /// <summary>
        /// The hero tried the locked door/chest without key or lock pick: he says why it doesn't open.
        /// </summary>
        public void HeroSayLocked(IVirtualObject lockable)
        {
            _dialogService.HeroSaySvm(GetLockedSvms(lockable));
        }
    }
}

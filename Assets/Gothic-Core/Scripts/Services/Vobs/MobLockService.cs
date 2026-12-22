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
    /// opens it, otherwise the hero says what he misses. The platform layer only detects the touch. An NPC opens it
    /// with its key too (TryOpenAsNpc).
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
            if (!lockable.TryGetLock(out _, out var key, out _) || string.IsNullOrEmpty(key))
                return false;

            var hero = _playerService.HeroContainer;
            var keyItem = _vmCacheService.TryGetItemData(key);
            if (hero?.Instance == null || keyItem == null)
            {
                Logger.LogWarning($"[MobLock] Key '{key}' of '{lockable.Name}' can't be checked (hero or item " +
                                  "instance missing).", LogCat.Vob);
                return false;
            }

            if (_npcInventoryService.ExtNpcHasItems(hero.Instance, keyItem.Index) <= 0)
                return false;

            Logger.Log($"[MobLock] Key '{key}' in the inventory opens '{lockable.Name}'.", LogCat.Vob);
            return true;
        }

        /// <summary>
        /// An NPC opens a lockable (AI_UseMob, B_MoveMob's door): an open lock, or a locked one with its key in the NPC's
        /// inventory - the key unlocks it for good, like the hero's. NPCs don't pick locks. OpenGothic also lets NPCs
        /// through a locked door without a pick combination (key only); we don't: without the key it stays shut.
        /// </summary>
        public bool TryOpenAsNpc(IVirtualObject lockable, NpcContainer npc)
        {
            if (!lockable.TryGetLock(out var isLocked, out var key, out _) || !isLocked)
                return true;

            var name = npc?.Instance?.GetName(NpcNameSlot.Slot0);
            var keyItem = string.IsNullOrEmpty(key) ? null : _vmCacheService.TryGetItemData(key);
            if (keyItem == null || npc?.Instance == null ||
                _npcInventoryService.ExtNpcHasItems(npc.Instance, keyItem.Index) <= 0)
            {
                Logger.Log($"[NpcDoor] {name}: '{lockable.Name}' is locked, no key ('{key}') - it stays shut.",
                    LogCat.Ai);
                return false;
            }

            switch (lockable)
            {
                case IDoor door:
                    door.IsLocked = false;
                    break;
                case IContainer container:
                    container.IsLocked = false;
                    break;
            }
            Logger.Log($"[NpcDoor] {name} unlocks '{lockable.Name}' with its key '{key}'.", LogCat.Ai);
            return true;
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

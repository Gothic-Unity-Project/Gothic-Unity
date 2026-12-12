using System;
using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// One save: the running game's VOBs are converted into Gothic's save layout (NPC inventories, world items,
    /// chests, timers) right before ZenKit writes them. Dispose() undoes every step in reverse order, also when
    /// writing failed, so the live world never stays in save layout.
    /// </summary>
    public class GothicSaveLayoutScope : IDisposable
    {
        private readonly SaveGameInventoryDomain _inventoryDomain = new SaveGameInventoryDomain().Inject();
        private readonly SaveGameVobDomain _vobDomain = new SaveGameVobDomain().Inject();
        private readonly Stack<Action> _undoSteps = new();


        /// <summary>
        /// A live NPC (the hero, or one of the current world) whose VOB is saved.
        /// </summary>
        public void ConvertNpc(NpcContainer npc)
        {
            _undoSteps.Push(_inventoryDomain.ToGothicLayout(npc));
        }

        /// <summary>
        /// Every VOB of a world right before it's written. Its NPCs are converted already (ConvertNpc(), or when we
        /// left their world).
        /// </summary>
        public void ConvertWorld(IReadOnlyCollection<IVirtualObject> rootVobs, IReadOnlyCollection<INpc> farNpcs)
        {
            _undoSteps.Push(_vobDomain.ToGothicLayout(rootVobs, farNpcs));

            foreach (var npc in rootVobs.OfType<INpc>().Concat(farNpcs))
            {
                var undo = _inventoryDomain.FlattenPackedInventoryForSave(npc);
                if (undo != null)
                    _undoSteps.Push(undo);
            }
        }

        public void Dispose()
        {
            while (_undoSteps.Count > 0)
            {
                var undo = _undoSteps.Pop();
                try
                {
                    undo();
                }
                catch (Exception e)
                {
                    // One broken VOB mustn't keep the others in save layout.
                    Logger.LogError($"[SaveGame] Restoring the runtime layout after saving failed: {e}",
                        LogCat.Loading);
                }
            }
        }
    }
}

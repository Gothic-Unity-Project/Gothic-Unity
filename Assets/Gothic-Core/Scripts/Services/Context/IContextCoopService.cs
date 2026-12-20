using System.Collections.Generic;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;

namespace Gothic.Core.Services.Context
{
    /// <summary>
    /// The co-op player's body and dialog view, per platform (VR: head and controllers). Docs/coop.md.
    /// </summary>
    public interface IContextCoopService
    {
        /// <summary>
        /// False while there's no local player (menu, loading).
        /// </summary>
        bool TryGetLocalPose(out CoopAvatarPose pose);

        /// <summary>
        /// The world items in the local player's hands (null: empty hand or no world item).
        /// </summary>
        void GetLocalHeldItems(out VobContainer left, out VobContainer right);

        void ShowRemoteAvatar(int playerId, CoopAvatarPose pose);

        /// <summary>
        /// Item instance names per hand, null: empty.
        /// </summary>
        void ShowRemoteItems(int playerId, string leftItem, string rightItem);

        /// <summary>
        /// The remote player (the host's hero) says a line: voice at his head, subtitles above it.
        /// </summary>
        void PlayRemoteLine(int playerId, string lineName);

        void RemoveRemoteAvatar(int playerId);

        /// <summary>
        /// Spectator: the host's dialog box at the NPC, read only (top to bottom).
        /// </summary>
        void ShowMirroredDialog(NpcContainer npc, List<string> choices);

        void HoverMirroredDialog(int index);
        void HideMirroredDialog();
    }
}

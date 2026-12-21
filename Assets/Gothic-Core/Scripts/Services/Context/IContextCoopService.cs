using Gothic.Core.Models.Coop;
using UnityEngine;

namespace Gothic.Core.Services.Context
{
    /// <summary>
    /// The co-op player's body and view, per platform (VR: head and controllers). Docs/coop.md.
    /// </summary>
    public interface IContextCoopService
    {
        /// <summary>
        /// False while there's no local player (menu, loading).
        /// </summary>
        bool TryGetLocalPose(out CoopAvatarPose pose);

        /// <summary>
        /// Fills in what the local player holds right now (items and spell effects per hand).
        /// </summary>
        void GetLocalHands(CoopHands hands);

        /// <summary>
        /// The other player: his body under the head, his arms reaching for his hands.
        /// </summary>
        void ShowRemoteAvatar(int playerId, CoopAvatarPose pose);

        void ShowRemoteHands(int playerId, CoopHands hands);

        /// <summary>
        /// The other player (the host's hero) says a line: the voice comes from his head.
        /// </summary>
        void PlayRemoteVoice(int playerId, AudioClip clip);

        /// <summary>
        /// Spectator: a line of the host's game as subtitles in the own view, with the speaker's name.
        /// </summary>
        void ShowLine(string speakerName, string text, float seconds);

        /// <summary>
        /// The host skipped the line: the other player's voice stops, the subtitles go.
        /// </summary>
        void StopLines();

        void RemoveRemoteAvatar(int playerId);
    }
}

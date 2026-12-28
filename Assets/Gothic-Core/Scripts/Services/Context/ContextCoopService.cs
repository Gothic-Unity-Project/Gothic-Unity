using Gothic.Core.Models.Coop;
using UnityEngine;

namespace Gothic.Core.Services.Context
{
    /// <summary>
    /// Forwards to the platform's IContextCoopService. Without one (Flat isn't implemented) co-op shows nothing.
    /// </summary>
    public class ContextCoopService : IContextCoopService
    {
        private IContextCoopService _impl;

        public void SetImpl(IContextCoopService impl)
        {
            _impl = impl;
        }

        public bool TryGetLocalPose(out CoopAvatarPose pose)
        {
            pose = default;
            return _impl != null && _impl.TryGetLocalPose(out pose);
        }

        public void GetLocalHands(CoopHands hands)
        {
            hands.Clear();
            _impl?.GetLocalHands(hands);
        }

        public void ShowRemoteAvatar(int playerId, CoopAvatarPose pose) => _impl?.ShowRemoteAvatar(playerId, pose);

        public void ShowRemoteHands(int playerId, CoopHands hands) => _impl?.ShowRemoteHands(playerId, hands);

        public void PlayRemoteVoice(int playerId, AudioClip clip) => _impl?.PlayRemoteVoice(playerId, clip);

        public void ShowLine(string speakerName, string text, float seconds) =>
            _impl?.ShowLine(speakerName, text, seconds);

        public void StopLines() => _impl?.StopLines();

        public void RemoveRemoteAvatar(int playerId) => _impl?.RemoveRemoteAvatar(playerId);
    }
}

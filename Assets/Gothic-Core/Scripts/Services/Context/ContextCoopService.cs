using System.Collections.Generic;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;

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

        public void GetLocalHeldItems(out VobContainer left, out VobContainer right)
        {
            left = null;
            right = null;
            _impl?.GetLocalHeldItems(out left, out right);
        }

        public void ShowRemoteAvatar(int playerId, CoopAvatarPose pose) => _impl?.ShowRemoteAvatar(playerId, pose);

        public void ShowRemoteItems(int playerId, string leftItem, string rightItem) =>
            _impl?.ShowRemoteItems(playerId, leftItem, rightItem);

        public void PlayRemoteLine(int playerId, string lineName) => _impl?.PlayRemoteLine(playerId, lineName);

        public void RemoveRemoteAvatar(int playerId) => _impl?.RemoveRemoteAvatar(playerId);

        public void ShowMirroredDialog(NpcContainer npc, List<string> choices) =>
            _impl?.ShowMirroredDialog(npc, choices);

        public void HoverMirroredDialog(int index) => _impl?.HoverMirroredDialog(index);

        public void HideMirroredDialog() => _impl?.HideMirroredDialog();
    }
}

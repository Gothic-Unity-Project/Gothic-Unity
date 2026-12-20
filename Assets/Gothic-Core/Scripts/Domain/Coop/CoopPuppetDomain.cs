using Gothic.Core.Extensions;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Coop;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.Core.Domain.Coop
{
    /// <summary>
    /// Spectator: moves the host's NPCs smoothly to where the host says they are. Only NPCs with a new target that
    /// they haven't reached yet are touched each frame.
    /// </summary>
    public class CoopPuppetDomain
    {
        // About 100 ms to catch up with a new position.
        private const float _followSpeed = 12f;
        private const float _snapDistance = 10f;
        private const float _reachedDistance = 0.002f;
        private const float _reachedAngle = 0.2f;

        [Inject] private readonly CoopService _coopService;
        [Inject] private readonly ICoopNpcPresenter _npcPresenter;

        public void SetTarget(int id, Vector3 position, float yaw)
        {
            if (!_coopService.Ids.NpcById.TryGetValue(id, out var npc))
                return;

            if (!_coopService.PuppetTargets.TryGetValue(id, out var target))
            {
                target = new CoopPuppetTarget { Npc = npc };
                _coopService.PuppetTargets[id] = target;
            }

            target.Position = position;
            target.Yaw = yaw;
            target.IsReached = false;
        }

        /// <summary>
        /// Returns how many puppets moved this frame.
        /// </summary>
        public int Tick(float deltaTime)
        {
            var moved = 0;
            var factor = 1f - Mathf.Exp(-_followSpeed * deltaTime);
            foreach (var pair in _coopService.PuppetTargets)
            {
                var target = pair.Value;
                if (target.IsReached)
                    continue;

                var go = target.Npc.Go;
                // Not built or culled here: it takes the newest place when it shows up.
                if (go == null || !go.activeInHierarchy)
                {
                    target.Npc.Vob.Position = target.Position.ToZkVector();
                    continue;
                }

                _npcPresenter.MakePuppet(target.Npc);

                var transform = go.transform;
                var position = transform.position;
                var yaw = transform.eulerAngles.y;
                if ((target.Position - position).sqrMagnitude > _snapDistance * _snapDistance)
                {
                    position = target.Position;
                    yaw = target.Yaw;
                }
                else
                {
                    position = Vector3.Lerp(position, target.Position, factor);
                    yaw = Mathf.LerpAngle(yaw, target.Yaw, factor);
                }

                transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
                moved++;

                if ((target.Position - position).sqrMagnitude < _reachedDistance * _reachedDistance &&
                    Mathf.Abs(Mathf.DeltaAngle(yaw, target.Yaw)) < _reachedAngle)
                    target.IsReached = true;
            }

            return moved;
        }
    }
}

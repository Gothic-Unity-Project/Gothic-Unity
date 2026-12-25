using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Models.Container;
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

        [Inject] private readonly ICoopNpcPresenter _npcPresenter;

        // The last animations the host started per NPC, played again when its body shows up here (built late or
        // culled in between - it stood in its rest pose before).
        private const int _maxRememberedAnimations = 4;

        // Net id -> where the host says the NPC is.
        private readonly Dictionary<int, CoopPuppetTarget> _targets = new();
        private readonly Dictionary<NpcContainer, List<string>> _animations = new();

        public void RememberPlayed(NpcContainer npc, string animationName)
        {
            if (!_animations.TryGetValue(npc, out var names))
                _animations[npc] = names = new List<string>(_maxRememberedAnimations);

            names.Remove(animationName);
            if (names.Count >= _maxRememberedAnimations)
                names.RemoveAt(0);
            names.Add(animationName);
        }

        public void RememberStopped(NpcContainer npc, string animationName)
        {
            if (_animations.TryGetValue(npc, out var names))
                names.Remove(animationName);
        }

        /// <summary>
        /// The NPC's body shows here: what the host plays on it plays here too, else it breathes (no rest pose).
        /// </summary>
        public void ReplayAnimations(NpcContainer npc)
        {
            if (!_animations.TryGetValue(npc, out var names) || names.Count == 0)
            {
                _npcPresenter.PlayIdleAnimation(npc);
                return;
            }

            foreach (var name in names)
                _npcPresenter.PlayAnimation(npc, name);
        }

        public void SetTarget(int id, NpcContainer npc, Vector3 position, float yaw)
        {
            if (!_targets.TryGetValue(id, out var target))
            {
                target = new CoopPuppetTarget { Npc = npc };
                _targets[id] = target;
            }

            target.Position = position;
            target.Yaw = yaw;
            target.IsReached = false;
        }

        /// <summary>
        /// A new save loads: its NPCs are new objects.
        /// </summary>
        public void Clear()
        {
            _targets.Clear();
            _animations.Clear();
        }

        /// <summary>
        /// Returns how many puppets moved this frame.
        /// </summary>
        public int Tick(float deltaTime)
        {
            var moved = 0;
            var factor = 1f - Mathf.Exp(-_followSpeed * deltaTime);
            foreach (var pair in _targets)
            {
                var target = pair.Value;
                if (target.IsReached)
                    continue;

                var go = target.Npc.Go;
                // Not built or culled here: it takes the newest place when it shows up.
                if (go == null || !go.activeInHierarchy)
                {
                    if (target.Npc.Vob != null)
                        target.Npc.Vob.Position = target.Position.ToZkVector();
                    // Written once: a newer target from the host makes it unreached again.
                    target.IsReached = true;
                    target.WasShown = false;
                    continue;
                }

                if (_npcPresenter.MakePuppet(target.Npc) || !target.WasShown)
                    ReplayAnimations(target.Npc);
                target.WasShown = true;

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

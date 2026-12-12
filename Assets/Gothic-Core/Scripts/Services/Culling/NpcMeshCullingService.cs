using System.Collections.Generic;
using Gothic.Core.Domain.Culling;
using Gothic.Core.Models.Container;
using Gothic.Core.Extensions;
using UnityEngine;

namespace Gothic.Core.Services.Culling
{
    public class NpcMeshCullingService : AbstractCullingService
    {
        private NpcMeshCullingDomain _npcDomain => Domain as NpcMeshCullingDomain;

        private readonly List<NpcContainer> _awakeNpcs = new();
        private int _awakeFrame = -1;


        public NpcMeshCullingService()
        {
            Domain = new NpcMeshCullingDomain().Inject();
        }

        public void AddCullingEntry(GameObject go)
        {
            _npcDomain.AddCullingEntry(go);
        }

        /// <summary>
        /// The NPC leaves the culling. Returns its lazy-load root (null if it had none).
        /// </summary>
        public UnityEngine.GameObject RemoveCullingEntry(ZenKit.Daedalus.NpcInstance npc)
        {
            return _npcDomain.RemoveCullingEntry(npc);
        }

        /// <summary>
        /// The time-based routine of an NPC changed. The culling domain moves spheres of culled NPCs to the new
        /// scheduled waypoint, so that off-screen NPCs progress their daily routine.
        /// </summary>
        public void NotifyNpcRoutineChanged(NpcContainer npc)
        {
            _npcDomain.OnNpcRoutineChanged(npc);
        }

        /// <summary>
        /// The hero arrived at the spawn point of a loaded world: every NPC's culling state from there, unbuilt NPCs
        /// outside Gothic's spawn range wait at their routine's waypoint.
        /// </summary>
        public void ApplyStatesAround(Vector3 heroPosition)
        {
            _npcDomain.ApplyStatesAround(heroPosition);
        }

        /// <summary>
        /// The NPC is in visible range (not culled), its AI runs.
        /// </summary>
        public bool IsAwake(NpcContainer npc)
        {
            return _npcDomain.IsAwake(npc);
        }

        /// <summary>
        /// The NPCs that are awake (in visible range), without the hero. One snapshot per frame shared by all callers
        /// (perception ticks, fight lookups) - no allocation, no scan of the whole world. Read only, don't keep it.
        /// </summary>
        public IReadOnlyList<NpcContainer> AwakeNpcs
        {
            get
            {
                if (_awakeFrame != Time.frameCount)
                {
                    _awakeFrame = Time.frameCount;
                    _npcDomain.CollectAwakeNpcs(_awakeNpcs);
                }
                return _awakeNpcs;
            }
        }

        public void Update()
        {
            _npcDomain.Update();
        }

        public void UpdateVobPositionOfVisibleNpcs()
        {
            _npcDomain.UpdateVobPositionOfVisibleNpcs();
        }

        public void UpdateVobPositionOfAllNpcs()
        {
            _npcDomain.UpdateVobPositionOfAllNpcs();
        }

        public List<NpcContainer> GetVisibleNpcs()
        {
            return _npcDomain.GetVisibleNpcs();
        }
    }
}

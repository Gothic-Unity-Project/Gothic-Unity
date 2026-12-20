using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Meshes.Builder
{
    public class VobMeshBuilder : AbstractMeshBuilder
    {
        public override GameObject Build()
        {
            if (Mrm != null)
            {
                BuildViaMrm();
            }
            else if (Mdm != null && Mdh != null)
            {
                BuildViaMdmAndMdh();
            }
            else if (Mmb != null)
            {
                BuildViaMmb();
            }
            else
            {
                Logger.LogWarning($"No suitable data for Vob to be created found >{RootGo.name}<", LogCat.Mesh);
                return null;
            }

            FillEmptyCollider();
            AddZsCollider();

            return RootGo;
        }

        /// <summary>
        /// Mobs made of skinned meshes only (Chronicles' barrels) have nothing on the bone with the prefab's collider: they
        /// couldn't be pointed at or grabbed. It gets their shape at rest.
        /// </summary>
        private void FillEmptyCollider()
        {
            if (!HasMeshCollider || Mdm == null || Mdm.Meshes.Count == 0)
                return;

            MeshCollider emptyCollider = null;
            foreach (var meshCollider in RootGo.GetComponentsInChildren<MeshCollider>(true))
            {
                if (meshCollider.sharedMesh != null)
                    return;
                emptyCollider = meshCollider;
            }
            if (emptyCollider == null)
                return;

            var cacheKey = $"{MeshName}_restPose";
            if (!MultiTypeCacheService.Meshes.TryGetValue(cacheKey, out var restPose) || restPose == null)
            {
                restPose = BakeRestPose(emptyCollider.transform);
                restPose.name = cacheKey;
                MultiTypeCacheService.Meshes[cacheKey] = restPose;
            }
            emptyCollider.sharedMesh = restPose;
        }

        private Mesh BakeRestPose(Transform space)
        {
            var entries = new List<CombineInstance>();
            foreach (var renderer in RootGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var baked = new Mesh();
                renderer.BakeMesh(baked, true);
                for (var i = 0; i < baked.subMeshCount; i++)
                    entries.Add(new CombineInstance
                    {
                        mesh = baked,
                        subMeshIndex = i,
                        transform = space.worldToLocalMatrix * renderer.transform.localToWorldMatrix
                    });
            }

            var restPose = new Mesh();
            restPose.CombineMeshes(entries.ToArray(), true, true);
            foreach (var entry in entries)
                Object.Destroy(entry.mesh);
            return restPose;
        }

        /// <summary>
        /// Add ZenGineSlot collider. i.e. positions where an NPC can sit on a bench.
        /// </summary>
        private void AddZsCollider()
        {
            if (!HasMeshCollider || RootGo == null || RootGo.transform.childCount == 0)
            {
                return;
            }

            var zm = RootGo.transform.GetChild(0);
            for (var i = 0; i < zm.childCount; i++)
            {
                var child = zm.GetChild(i).gameObject;
                if (!child.name.StartsWithIgnoreCase("ZS_"))
                {
                    continue;
                }

                // ZS need to be "invisible" for the Raycast teleporter.
                child.layer = Constants.IgnoreRaycastLayer;
                child.transform.localScale = Constants.VobZsScale;
                // Used for event triggers with NPCs.
                var coll = child.AddComponent<SphereCollider>();
                coll.isTrigger = true;
            }
        }
    }
}

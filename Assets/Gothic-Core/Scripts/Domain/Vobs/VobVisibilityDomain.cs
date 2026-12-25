using System;
using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// Scripts show, hide and switch the collision of objects by name (The Chronicles Of Myrtana: ChangeVobCollision - the
    /// intro's ship goes away, walls close a path) and change the name mobs show in the focus. Written to the VOB, so
    /// it's saved with the world and an object that is built later comes out the same way.
    /// </summary>
    public class VobVisibilityDomain
    {
        private readonly Func<IEnumerable<VobContainer>> _getVobs;
        private readonly Dictionary<string, List<VobContainer>> _vobsByName = new(StringComparer.OrdinalIgnoreCase);

        /// <param name="getVobs">All objects of the world.</param>
        public VobVisibilityDomain(Func<IEnumerable<VobContainer>> getVobs)
        {
            _getVobs = getVobs;
        }

        /// <summary>
        /// Another world is loaded: look its objects up again.
        /// </summary>
        public void Clear()
        {
            _vobsByName.Clear();
        }

        public void SetState(string name, bool isColliding, bool isVisible)
        {
            var vobs = Find(name);
            if (vobs == null)
            {
                Logger.LogWarningOnce($"VobVisibility.{name}", $"[VobVisibility] No object named '{name}' (logged once)",
                    LogCat.Vob);
                return;
            }

            foreach (var container in vobs)
            {
                container.Vob.CdDynamic = isColliding;
                container.Vob.CdStatic = isColliding;
                container.Vob.ShowVisual = isVisible;
                if (container.Go != null)
                    Apply(container.Go, isColliding, isVisible);
            }
            Logger.Log($"[VobVisibility] '{name}' ({vobs.Count}): visible {isVisible}, collision {isColliding}",
                LogCat.Vob);
        }

        /// <summary>
        /// The name these mobs show in the focus: the symbol of a string constant, like the world file stores it (The
        /// Chronicles Of Myrtana's Mob_ChangeFocusName: MOBNAME_NOTHING after a place was searched, a mined-out vein).
        /// </summary>
        public void SetFocusName(string name, string nameSymbol)
        {
            var vobs = Find(name);
            if (vobs == null)
            {
                Logger.LogWarningOnce($"VobFocusName.{name}", $"[VobVisibility] No object named '{name}' for the " +
                                                              "focus name (logged once)", LogCat.Vob);
                return;
            }

            var count = 0;
            foreach (var container in vobs)
            {
                if (container.Vob is not IMovableObject mob)
                    continue;
                mob.FocusName = nameSymbol;
                count++;
            }
            Logger.Log($"[VobVisibility] '{name}' ({count}): focus name {nameSymbol}", LogCat.Vob);
        }

        private static void Apply(GameObject go, bool isColliding, bool isVisible)
        {
            // forceRenderingOff like an object built hidden: its bounds still work.
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                renderer.forceRenderingOff = !isVisible;

            var hasCollider = false;
            foreach (var collider in go.GetComponentsInChildren<Collider>(true))
            {
                if (collider.isTrigger)
                    continue;
                collider.enabled = isColliding;
                hasCollider = true;
            }

            if (isColliding && !hasCollider)
                AddMeshColliders(go);
        }

        /// <summary>
        /// An object of the world file without collision (cdDyn 0) is built without a collider. When a script makes it
        /// collide later, it gets one now: The Chronicles Of Myrtana's magic quest MG102 shows ice floes on the moat
        /// (MG102_ICE_01_LARGE: showVisual, cdStatic and cdDyn 0 in ARCHOLOS) after an ice spell - the hero fell
        /// through them into the water.
        /// </summary>
        private static void AddMeshColliders(GameObject go)
        {
            var count = 0;
            foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                    continue;
                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
                count++;
            }
            // Not built yet (lazy loading): it is built with the collider, the VOB's cdDyn is set already.
            if (count > 0)
                Logger.Log($"[VobVisibility] '{go.name}' collides now - built without a collider, {count} added",
                    LogCat.Vob);
        }

        private List<VobContainer> Find(string name)
        {
            if (_vobsByName.Count == 0)
                foreach (var container in _getVobs())
                {
                    var vobName = container?.Vob?.Name;
                    if (string.IsNullOrEmpty(vobName))
                        continue;
                    if (!_vobsByName.TryGetValue(vobName, out var vobs))
                        _vobsByName[vobName] = vobs = new List<VobContainer>();
                    vobs.Add(container);
                }

            return _vobsByName.GetValueOrDefault(name);
        }
    }
}

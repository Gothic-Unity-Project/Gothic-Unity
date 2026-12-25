using UnityEngine;
using UnityEngine.Rendering;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// One weapon mesh on the VR hero body (the melee or the ranged one) at its Gothic body slot (ZS_SWORD,
    /// ZS_LONGSWORD, ZS_BOW, ZS_CROSSBOW). Shown while the weapon is equipped and not in a hand or a holster; too close
    /// to the eyes (the back's weapons over the shoulder) it only casts its shadow. Owned by VrHeroBodyWeapons.
    /// </summary>
    public class VrHeroBodyWeaponSlot
    {
        private GameObject _go;
        private MeshRenderer[] _renderers;
        // The weapon mesh's box in its own space: the eyes' distance to it, without allocations.
        private Bounds _localBounds;
        private bool _isShown;
        private bool _isActive;
        private bool _isShadowOnly;

        /// <summary>
        /// Symbol index of the weapon built (or tried: its body slot is missing) - -1 for none.
        /// </summary>
        public int ItemIndex { get; private set; } = -1;

        public bool IsShown => _isShown;

        /// <summary>
        /// Takes the built mesh (null: the body has no such slot - not tried again until the weapon changes).
        /// </summary>
        public void Set(int itemIndex, GameObject go)
        {
            Clear();
            ItemIndex = itemIndex;
            _go = go;
            if (go == null)
                return;

            _renderers = go.GetComponentsInChildren<MeshRenderer>(true);
            var meshFilter = go.GetComponentInChildren<MeshFilter>(true);
            _localBounds = meshFilter != null && meshFilter.sharedMesh != null
                ? meshFilter.sharedMesh.bounds
                : new Bounds(Vector3.zero, Vector3.zero);
            foreach (var meshRenderer in _renderers)
                meshRenderer.shadowCastingMode = ShadowCastingMode.On;
            _isShadowOnly = false;
            _isActive = go.activeSelf;
            ApplyActive(false);
        }

        /// <summary>
        /// The mesh leaves the body (another weapon, unequipped). Detached first: the NPC weapon builder reuses a
        /// slot's first child, and Destroy only happens at the end of the frame.
        /// </summary>
        public void Clear()
        {
            if (_go != null)
            {
                _go.transform.SetParent(null, false);
                Object.Destroy(_go);
            }
            Forget();
        }

        /// <summary>
        /// The body was destroyed with the mesh on it.
        /// </summary>
        public void Forget()
        {
            _go = null;
            _renderers = null;
            ItemIndex = -1;
            _isShown = false;
            _isActive = false;
        }

        public void SetShown(bool isShown)
        {
            _isShown = isShown;
        }

        /// <summary>
        /// Per frame while the body is posed: shown or not, and only its shadow while the eyes are within clearance
        /// of it. No allocations.
        /// </summary>
        public void Update(bool isBodyVisible, Vector3 eyes, float clearance)
        {
            if (_go == null)
                return;

            var isActive = _isShown && isBodyVisible;
            ApplyActive(isActive);
            if (!isActive)
                return;

            var weapon = _go.transform;
            var closest = weapon.TransformPoint(_localBounds.ClosestPoint(weapon.InverseTransformPoint(eyes)));
            var isShadowOnly = (closest - eyes).sqrMagnitude < clearance * clearance;
            if (isShadowOnly == _isShadowOnly)
                return;

            _isShadowOnly = isShadowOnly;
            var mode = isShadowOnly ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            for (var i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null)
                    _renderers[i].shadowCastingMode = mode;
            }
        }

        private void ApplyActive(bool isActive)
        {
            if (_isActive == isActive)
                return;
            _isActive = isActive;
            _go.SetActive(isActive);
        }
    }
}

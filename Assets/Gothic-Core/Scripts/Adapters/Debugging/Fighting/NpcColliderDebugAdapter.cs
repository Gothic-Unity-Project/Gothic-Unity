using Gothic.Core.Adapters.Npc;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Marvin;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Debugging.Fighting
{
    /// <summary>
    /// Marvin hitbox view (MarvinView.Hitboxes) of one NPC: its hit box - the one box the hero's fists, weapons and
    /// arrows hit - and, while it has a melee weapon or its fists drawn, the zone its own hits land in (a fan on the
    /// ground, FightService.GetMeleeHitZone). Disabled (no Update) while the view is off.
    ///
    /// Hit box: grey = off (outside combat), green = on, red = something touches it right now.
    /// Reach fan: orange, red while the hero stands inside it.
    /// </summary>
    public class NpcColliderDebugAdapter : MonoBehaviour
    {
        [Inject] private readonly MarvinService _marvinService;
        [Inject] private readonly FightService _fightService;
        [Inject] private readonly PlayerService _playerService;

        private const float _fanHeight = 0.05f;
        private const int _fanSegments = 24;
        private const int _maxBoxAttempts = 120;

        // Radius 1, scaled by the reach - no mesh is built per frame.
        private static Mesh _fanMesh;

        private BoxCollider _collider;
        private NpcLoader _npcLoader;
        private MeshRenderer _boxRenderer;
        private Material _boxMaterial;
        private ColliderHitTracker _hitTracker;
        private GameObject _fanGo;
        private Material _fanMaterial;
        private int _boxAttempts;

        private void Awake()
        {
            GlobalEventDispatcher.MarvinViewChanged.AddListener(OnViewChanged);
        }

        /// <summary>
        /// NPCs loaded later read the current state.
        /// </summary>
        private void Start()
        {
            enabled = _marvinService.IsViewOn(MarvinView.Hitboxes);
        }

        private void OnViewChanged(MarvinView view, bool isOn)
        {
            if (view != MarvinView.Hitboxes)
                return;

            enabled = isOn;
            if (_boxRenderer != null)
                _boxRenderer.gameObject.SetActive(isOn);
            if (!isOn && _fanGo != null)
                _fanGo.SetActive(false);
        }

        private void Update()
        {
            // The collider gets its size from NpcMeshBuilder after Start().
            if (_boxRenderer == null && !TryCreateBox())
            {
                // The material is a hard failure; the collider may still arrive, so it gets a few frames.
                if (ColliderDebugVisual.BaseMaterial == null || ++_boxAttempts >= _maxBoxAttempts)
                {
                    Logger.LogWarning($"[NpcColliderDebugAdapter] {name}: no hit box or debug material - no " +
                                      "hitbox view for this NPC.", LogCat.Fight);
                    enabled = false;
                }
                return;
            }

            UpdateBoxColor();
            UpdateReachFan();
        }

        private bool TryCreateBox()
        {
            _collider ??= GetComponent<BoxCollider>();
            _npcLoader ??= GetComponentInParent<NpcLoader>();
            if (_collider == null || ColliderDebugVisual.BaseMaterial == null)
                return false;

            _boxMaterial = new Material(ColliderDebugVisual.BaseMaterial);
            _boxRenderer = ColliderDebugVisual.Create(_collider, _collider.transform, _boxMaterial, "_ColliderDebug");

            // Trigger events on the hit box itself tell whether something touches it.
            _hitTracker = _collider.gameObject.GetComponent<ColliderHitTracker>()
                          ?? _collider.gameObject.AddComponent<ColliderHitTracker>();
            return _boxRenderer != null;
        }

        private void UpdateBoxColor()
        {
            Color color;
            if (_hitTracker.IsBeingHit)
                color = ColliderDebugVisual.ColorNpcBeingHit;
            else if (_collider.enabled)
                color = ColliderDebugVisual.ColorNpcHittable;
            else
                color = ColliderDebugVisual.ColorNpcOff;
            _boxMaterial.color = color;
        }

        private void UpdateReachFan()
        {
            var npc = _npcLoader != null ? _npcLoader.Container : null;
            var hero = _playerService.HeroContainer;
            var isShown = npc?.Go != null && hero?.Go != null && npc != hero && IsMeleeDrawn(npc);
            if (!isShown)
            {
                if (_fanGo != null && _fanGo.activeSelf)
                    _fanGo.SetActive(false);
                return;
            }

            if (_fanGo == null)
                CreateFan(npc.Go.transform);
            if (!_fanGo.activeSelf)
                _fanGo.SetActive(true);

            _fightService.GetMeleeHitZone(npc, hero, out var reach, out var maxAngle);
            _fanGo.transform.localScale = new Vector3(reach, 1f, reach);

            // The same test as the hit (AttackPlayAni.TryFireHit): horizontal distance and angle to the hero.
            var npcTransform = npc.Go.transform;
            var toHero = hero.Go.transform.position - npcTransform.position;
            toHero.y = 0f;
            var isHeroInside = toHero.magnitude <= reach &&
                               Vector3.Angle(npcTransform.forward, toHero.normalized) <= maxAngle;
            _fanMaterial.color = isHeroInside
                ? ColliderDebugVisual.ColorReachHeroInside
                : ColliderDebugVisual.ColorReach;
        }

        private static bool IsMeleeDrawn(NpcContainer npc)
        {
            var state = (VmGothicEnums.WeaponState)npc.Vob.FightMode;
            return state is VmGothicEnums.WeaponState.Fist or VmGothicEnums.WeaponState.W1H
                       or VmGothicEnums.WeaponState.W2H ||
                   (state == VmGothicEnums.WeaponState.Mage && npc.IsSpellMonsterInMelee);
        }

        private void CreateFan(Transform npcRoot)
        {
            _fanGo = new GameObject("_ReachDebug");
            _fanGo.transform.SetParent(npcRoot, false);
            _fanGo.transform.localPosition = new Vector3(0f, _fanHeight, 0f);

            _fanGo.AddComponent<MeshFilter>().sharedMesh = _fanMesh ??= CreateFanMesh();
            var fanRenderer = _fanGo.AddComponent<MeshRenderer>();
            _fanMaterial = new Material(ColliderDebugVisual.BaseMaterial);
            fanRenderer.sharedMaterial = _fanMaterial;
            fanRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>
        /// A flat fan of radius 1 around the forward axis (+Z), FightConst.NpcMeleeHitMaxAngle to each side, facing up.
        /// </summary>
        private static Mesh CreateFanMesh()
        {
            var maxAngle = FightConst.NpcMeleeHitMaxAngle * Mathf.Deg2Rad;
            var vertices = new Vector3[_fanSegments + 2];
            var triangles = new int[_fanSegments * 3];
            vertices[0] = Vector3.zero;
            for (var i = 0; i <= _fanSegments; i++)
            {
                var angle = Mathf.Lerp(-maxAngle, maxAngle, i / (float)_fanSegments);
                vertices[i + 1] = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            }
            // Clockwise seen from above: the upper side is the front.
            for (var i = 0; i < _fanSegments; i++)
            {
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = i + 2;
            }

            var mesh = new Mesh { name = "NpcReachFan", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.MarvinViewChanged.RemoveListener(OnViewChanged);

            if (_boxMaterial != null)
                Destroy(_boxMaterial);
            if (_fanMaterial != null)
                Destroy(_fanMaterial);
            if (_boxRenderer != null)
                Destroy(_boxRenderer.gameObject);
            if (_fanGo != null)
                Destroy(_fanGo);
        }
    }
}

using System;
using Gothic.Core.Adapters.Properties.Vob;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Caches;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Meshes;
using MyBox;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.Rendering;
using Logger = Gothic.Core.Logging.Logger;
using Object = System.Object;

namespace Gothic.Core.Domain.Meshes.Builder
{
    /// <summary>
    /// Please check description at worldofgothic for more details:
    /// https://www.worldofgothic.de/modifikation/index.php?go=particelfx
    /// </summary>
    public class VobPfxMeshBuilder : AbstractMeshBuilder
    {
        /// <summary>
        /// Gothic circles lie flat (Unity's are upright - the teleport ring was a line). dirMode DIR: particles fly in
        /// the head/elevation direction (fire rain down, smoke up) - before, only the shape was rotated. shpScaleKeys:
        /// the shape grows over time (ice wave).
        /// </summary>
        private void ApplyGothicShapeAndDirection(ZenKit.Daedalus.ParticleEffectInstance pfx,
            ParticleSystem particleSystem, GameObject pfxGo)
        {
            var shape = particleSystem.shape;
            shape.rotation = pfx.ShpTypeS.EqualsIgnoreCase("CIRCLE") ? new Vector3(90f, 0f, 0f) : Vector3.zero;

            if (pfx.DirModeS.EqualsIgnoreCase("DIR"))
            {
                var toVelocitySpace = GetVelocityRotation(pfx.DirForS.EqualsIgnoreCase("WORLD"), pfxGo,
                    out var velocitySpace);
                var minSpeed = Mathf.Max(0f, (pfx.VelAvg - pfx.VelVar) * _velocityScale);
                var maxSpeed = Mathf.Max(0f, (pfx.VelAvg + pfx.VelVar) * _velocityScale);
                var min = Vector3.positiveInfinity;
                var max = Vector3.negativeInfinity;
                foreach (var headStep in new[] { -1f, -0.5f, 0f, 0.5f, 1f })
                {
                    foreach (var elevStep in new[] { -1f, 0f, 1f })
                    {
                        var heading = (pfx.DirAngleHead + headStep * pfx.DirAngleHeadVar) * Mathf.Deg2Rad;
                        var elevation = Mathf.Clamp(pfx.DirAngleElev + elevStep * pfx.DirAngleElevVar, -90f, 90f) *
                                        Mathf.Deg2Rad;
                        var sample = toVelocitySpace * new Vector3(Mathf.Cos(elevation) * Mathf.Sin(heading),
                            Mathf.Sin(elevation), Mathf.Cos(elevation) * Mathf.Cos(heading));
                        foreach (var speed in new[] { minSpeed, maxSpeed })
                        {
                            min = Vector3.Min(min, sample * speed);
                            max = Vector3.Max(max, sample * speed);
                        }
                    }
                }

                var main = particleSystem.main;
                main.startSpeed = 0f;
                var velocity = particleSystem.velocityOverLifetime;
                velocity.enabled = true;
                velocity.space = velocitySpace;
                velocity.x = new ParticleSystem.MinMaxCurve(min.x, max.x);
                velocity.y = new ParticleSystem.MinMaxCurve(min.y, max.y);
                velocity.z = new ParticleSystem.MinMaxCurve(min.z, max.z);
            }

            if (!pfx.ShpScaleKeysS.NotNullOrEmpty() || pfx.ShpScaleKeysS == "=" || pfx.ShpScaleFps <= 0f)
                return;
            var tokens = pfx.ShpScaleKeysS.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2)
                return;
            var keys = new float[tokens.Length];
            for (var i = 0; i < tokens.Length; i++)
                keys[i] = float.TryParse(tokens[i], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var key) ? key : 1f;
            pfxGo.AddComponent<Gothic.Core.Adapters.Vob.PfxShapeScaler>().Init(particleSystem, keys, pfx.ShpScaleFps,
                Convert.ToBoolean(pfx.ShpScaleIsLooping), Convert.ToBoolean(pfx.ShpScaleIsSmooth));
        }

        /// <summary>
        /// The space of the velocity module and the rotation that takes a direction there from its frame (the world or
        /// the emitter). With World simulation a Local velocity is turned with the emitter's current rotation every
        /// frame - a turning emitter (the grindstone) curved particles that are already flying. So the direction is
        /// taken into the world once, with the emitter's rotation at creation (dirFor OBJECT: the frame a particle
        /// starts in). Limitation: an emitter that turns after it was built (reparented, a turning mover, a swung
        /// torch) keeps the direction it had then - Unity has no per-particle frame for velocity over lifetime.
        /// Effects that follow their emitter keep both Local (the direction turns with it, like before).
        /// </summary>
        private Quaternion GetVelocityRotation(bool isWorldDir, GameObject pfxGo,
            out ParticleSystemSimulationSpace space)
        {
            if (_isFollowingEmitter)
            {
                space = isWorldDir ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
                return Quaternion.identity;
            }
            space = ParticleSystemSimulationSpace.World;
            return isWorldDir ? Quaternion.identity : pfxGo.transform.rotation;
        }

        private const float _velocityScale = 10f;
        // VELO particles slower than this (m/s) are plain billboards.
        private const float _minStretchSpeed = 0.1f;

        /// <summary>
        /// ppsCreateEm_S: the effect creates another one at its place (fireball explosion -> sparks + wall glow, fire
        /// rain -> burning ground, ice spell -> target end). The delay (ppsCreateEmDelay) is ignored.
        /// </summary>
        private void CreateSubEmitter(ZenKit.Daedalus.ParticleEffectInstance pfx, GameObject pfxGo)
        {
            var childName = pfx.PpsCreateEmS;
            if (string.IsNullOrEmpty(childName) || childName == "=" ||
                string.Equals(childName, _visualName, StringComparison.OrdinalIgnoreCase) ||
                _subEmitterDepth >= _maxSubEmitterDepth)
                return;

            _subEmitterDepth++;
            try
            {
                var child = _pfxMeshService.CreateVobPfx(childName, parent: pfxGo, destroyAfterPlay: _destroyAfterPlay,
                    isFollowingEmitter: _isFollowingEmitter);
                var childRoot = child != null ? child.transform.parent : null;
                if (childRoot != null && childRoot.gameObject != pfxGo)
                    childRoot.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            finally
            {
                _subEmitterDepth--;
            }
        }

        [Reflex.Attributes.Inject] private readonly Gothic.Core.Services.Meshes.MeshService _pfxMeshService;
        // Quest: transparent particles are overdraw on a fill-rate bound GPU - lower caps until a Quest build is
        // measured (follow-up).
        private static readonly float _maxBurstEmissionRate = Application.isMobilePlatform ? 600f : 2000f;
        private const float _minBurstSeconds = 0.5f;
        private static readonly float _maxLoopEmissionRate = Application.isMobilePlatform ? 150f : 500f;
        private const float _gothicGravityScale = 10000f; // cm/ms^2 -> m/s^2
        private bool _isFullRate;
        // Share of the particle's lifetime its trail lasts (trlFadeSpeed fades them fast in Gothic).
        private const float _trailLifetime = 0.15f;
        private static readonly System.Collections.Generic.HashSet<string> _loggedPfx = new();
        private const int _maxSubEmitterDepth = 3;
        private static int _subEmitterDepth;
        // One-shot (non-looping) effect: Gothic emission over the ppsScaleKeys time.
        private bool _isGothicBurst;
        private float _burstSeconds = 1f;

        [Inject] private readonly TextureService _textureService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;

        private string _visualName;
        private bool _destroyAfterPlay;
        private bool _isFollowingEmitter;


        public void SetPfxData(string visualName)
        {
            _visualName = visualName;
        }
        
        public void SetDestroyAfterPlay(bool destroyAfterPlay)
        {
            _destroyAfterPlay = destroyAfterPlay;
        }

        /// <summary>
        /// An effect that sticks to a moving body (a spell's glow in a hand, an aura on an NPC): its particles move and
        /// turn with the emitter (Local simulation). Otherwise they live in the world once emitted.
        /// </summary>
        public void SetFollowingEmitter(bool isFollowingEmitter)
        {
            _isFollowingEmitter = isFollowingEmitter;
        }

        /// <summary>
        /// Spell/visual effects: looping ones emit their full ppsValue (the /100 was tuned for world fires).
        /// </summary>
        public void SetFullRate(bool isFullRate)
        {
            _isFullRate = isFullRate;
        }

        public override GameObject Build()
        {
            var pfxGo = _resourceCacheService.TryGetPrefabObject(PrefabType.VobPfx, parent: RootGo)!;
            pfxGo.name = _visualName;

            var pfx = VmCacheService.TryGetPfxData(_visualName);
            if (pfx == null)
            {
                Logger.LogWarning($"PFX '{_visualName}' not found in VM - skipping particle build.", LogCat.Mesh);
                UnityEngine.Object.Destroy(pfxGo);
                return null;
            }

            var particleSystem = pfxGo.GetComponent<ParticleSystem>();

            pfxGo.GetComponent<VobPfxProperties>().PfxData = pfx;

            particleSystem.Stop();

            var gravity = pfx.FlyGravityS.Split();
            float gravityX = 0f, gravityY = 0f, gravityZ = 0f;
            if (gravity.Length == 3)
            {
                // Gravity values in Gothic are very small (e.g., -0.0003)
                // Multiplying by 1k - Blood effects for Zombies are spreading good then.
                var gravityScale = _gothicGravityScale;
                gravityX = float.Parse(gravity[0]) * gravityScale;
                gravityY = float.Parse(gravity[1]) * gravityScale;
                gravityZ = float.Parse(gravity[2]) * gravityScale;
            }

            // Main module
            {
                var mainModule = particleSystem.main;
                // I assume we need to change milliseconds to seconds.
                var minLifeTime = (pfx.LspPartAvg - pfx.LspPartVar) / 1000;
                var maxLifeTime = (pfx.LspPartAvg + pfx.LspPartVar) / 1000;
                mainModule.duration = 1f; // I assume pfx data wants a cycle being 1 second long.
                // Gothic one-shot effects run through their ppsScaleKeys at ppsFps (pickaxe sparks: 1 key at 10 fps).
                _isGothicBurst = !Convert.ToBoolean(pfx.PpsIsLooping);
                if (_isGothicBurst)
                {
                    var keyCount = pfx.PpsScaleKeysS.NotNullOrEmpty() && pfx.PpsScaleKeysS != "="
                        ? pfx.PpsScaleKeysS.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length
                        : 0;
                    _burstSeconds = keyCount > 0 && pfx.PpsFps > 0f
                        ? Mathf.Clamp(keyCount / pfx.PpsFps, _minBurstSeconds, 10f)
                        : 1f;
                    mainModule.duration = _burstSeconds;
                }
                mainModule.startLifetime = new ParticleSystem.MinMaxCurve(minLifeTime, maxLifeTime);
                mainModule.loop = Convert.ToBoolean(pfx.PpsIsLooping);

                // Velocity in Gothic PFX seems already in a small unit (samples use 0.1). 
                // For blood splatter effects it's tested to work with a scale factor for spreading
                var velocityScale = 10f; // Empirical value for blood splatter
                var minSpeed = Mathf.Max(0f, (pfx.VelAvg - pfx.VelVar) * velocityScale);
                var maxSpeed = Mathf.Max(0f, (pfx.VelAvg + pfx.VelVar) * velocityScale);
                mainModule.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
                
                // Always disable Unity's built-in gravity - use Force over Lifetime instead
                mainModule.gravityModifier = 0f;

                // Like the engine, an emitted particle lives in the world: it doesn't move or turn with its emitter
                // afterwards. dirFor/shpFor only say in which frame a particle starts (velocity module below). Local
                // simulation carried the sparks along with the turning grindstone - a line instead of a falling shower.
                // Effects stuck to a moving body (a glow in a hand, an aura) move with it (SetFollowingEmitter).
                mainModule.simulationSpace = _isFollowingEmitter
                    ? ParticleSystemSimulationSpace.Local
                    : ParticleSystemSimulationSpace.World;

                // Start size from visSizeStart (cm->m). Allow end scale via Size over Lifetime below.
                if (!string.IsNullOrEmpty(pfx.VisSizeStartS) && pfx.VisSizeStartS != "=")
                {
                    var sizeTokens = pfx.VisSizeStartS.Split();
                    if (sizeTokens.Length >= 1 && float.TryParse(sizeTokens[0], out var sx))
                    {
                        // Billboard uses uniform size; take X as base.
                        mainModule.startSize = Mathf.Max(0.001f, sx / 100f);
                    }
                }
            }

            // Emission module
            {
                var emissionModule = particleSystem.emission;
                
                // Gothic's ppsValue is particles/second, emitted at that rate (capped): one-shot effects over their
                // ppsScaleKeys, looping ones too - torches, camp fires and ground fog were cut to ~10 particles/s (a
                // few sparks instead of a flame), low-rate ones (LIGHTSMOKE: 5 pps) emitted nothing.
                var scaledEmissionRate = Mathf.Min(pfx.PpsValue,
                    _isGothicBurst ? _maxBurstEmissionRate : _maxLoopEmissionRate);
                
                // Use ppsScaleKeys to modulate emission over normalized time [0..1]
                if (pfx.PpsScaleKeysS.NotNullOrEmpty() && pfx.PpsScaleKeysS != "=")
                {
                    var keys = pfx.PpsScaleKeysS.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (keys.Length > 0)
                    {
                        var curve = new AnimationCurve();
                        for (var i = 0; i < keys.Length; i++)
                        {
                            if (!float.TryParse(keys[i], out var k)) k = 1f;
                            var t = keys.Length == 1 ? 0f : (float)i / (keys.Length - 1);
                            curve.AddKey(new Keyframe(t, k));
                        }

                        // Optional smoothing
                        if (Convert.ToBoolean(pfx.PpsIsSmooth))
                        {
                            for (var i = 0; i < curve.keys.Length; i++)
                            {
                                curve.SmoothTangents(i, 0f);
                            }
                        }

                        // Apply with scaled multiplier
                        emissionModule.rateOverTime = new ParticleSystem.MinMaxCurve(scaledEmissionRate, curve);
                    }
                    else
                    {
                        emissionModule.rateOverTime = new ParticleSystem.MinMaxCurve(scaledEmissionRate);
                    }
                }
                else
                {
                    emissionModule.rateOverTime = new ParticleSystem.MinMaxCurve(scaledEmissionRate);
                }
            }

            // Force over Lifetime module
            {
                var forceModule = particleSystem.forceOverLifetime;
                if (gravity.Length == 3)
                {
                    forceModule.enabled = true;
                    // flyGravity is a world vector (down is -Y): in the emitter's frame a turned emitter (a grindstone,
                    // a spell in the hand) pulled its particles sideways.
                    forceModule.space = ParticleSystemSimulationSpace.World;
                    forceModule.x = gravityX;
                    forceModule.y = gravityY;
                    forceModule.z = gravityZ;
                }
            }

            // Color over Lifetime module
            {
                var colorOverTime = particleSystem.colorOverLifetime;
                colorOverTime.enabled = true;
                var gradient = new Gradient();
                var colorStart = pfx.VisTexColorStartS.Split();
                var colorEnd = pfx.VisTexColorEndS.Split();
                gradient.SetKeys(
                    new GradientColorKey[]
                    {
                        new(
                            new Color(float.Parse(colorStart[0]) / 255, float.Parse(colorStart[1]) / 255,
                                float.Parse(colorStart[2]) / 255),
                            0f),
                        new(
                            new Color(float.Parse(colorEnd[0]) / 255, float.Parse(colorEnd[1]) / 255,
                                float.Parse(colorEnd[2]) / 255), 1f)
                    },
                    new GradientAlphaKey[]
                    {
                        new(pfx.VisAlphaStart / 255, 0),
                        new(pfx.VisAlphaEnd / 255, 1)
                    });
                colorOverTime.color = gradient;
            }

            // Size over lifetime module (from vis size)
            {
                var sizeOverTime = particleSystem.sizeOverLifetime;
                sizeOverTime.enabled = false;

                // Gothic uses visSizeStart_S as base size and visSizeEndScale as multiplier over life
                var endScale = pfx.VisSizeEndScale;
                if (endScale > 0f && Math.Abs(endScale - 1f) > 0.001f)
                {
                    var curve = new AnimationCurve();
                    curve.AddKey(0f, 1f);
                    curve.AddKey(1f, endScale);
                    sizeOverTime.enabled = true;
                    sizeOverTime.size = new ParticleSystem.MinMaxCurve(1f, curve);
                }
                else if (pfx.ShpScaleKeysS.NotNullOrEmpty() && pfx.ShpScaleKeysS != "=")
                {
                    // We do not support animating emitter shape scale yet; log once
                    Logger.LogWarning($"shpScaleKeys_S currently not applied to the emitter shape (Unity API limitation without custom script).", LogCat.Mesh);
                }
            }

            // Renderer module
            {
                var rendererModule = pfxGo.GetComponent<ParticleSystemRenderer>();
                // Like VOB meshes (AbstractMeshBuilder.PrepareMeshRenderer): not culled by the baked occlusion data.
                rendererModule.allowOcclusionWhenDynamic = false;
                // FIXME - Move to a cached constant value
                var standardShader = Constants.ShaderUnlitParticles;
                var material = new Material(standardShader);
                rendererModule.material = material;
                _textureService.SetTexture(pfx.VisNameS, rendererModule.material);
                var isTextureMissing = rendererModule.material.mainTexture == null;
                // renderer.material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest; // First check with no change.

                switch (pfx.VisAlphaFuncS.ToUpper())
                {
                    case "BLEND":
                        rendererModule.material.ToParticleAlphaBlendMode(); // e.g. leaves.pfx, smoke.
                        break;
                    case "ADD":
                        rendererModule.material.ToAdditiveMode();
                        break;
                    default:
                        Logger.LogWarning($"Particle AlphaFunc {pfx.VisAlphaFuncS} not yet handled.", LogCat.Mesh);
                        break;
                }

                // Soft particles (smoke, fog) are mostly below 50 % alpha - the alpha test (cutoff 0.5) of the material
                // modes discarded them completely: 38 smoke particles, nothing visible.
                rendererModule.material.DisableKeyword("_ALPHATEST_ON");
                rendererModule.material.SetFloat("_Cutoff", 0f);

                // makes the material render both faces
                rendererModule.material.SetInt("_Cull", (int)CullMode.Off);

                switch (pfx.VisOrientationS)
                {
                    case "NONE":
                        rendererModule.alignment = ParticleSystemRenderSpace.View;
                        break;
                    case "WORLD":
                        rendererModule.alignment = ParticleSystemRenderSpace.World;
                        break;
                    case "VELO":
                        // VELO is a billboard facing the camera with its
                        // length along the flight (OpenGothic: velocity orientation) - Velocity alignment turned the
                        // quad's face into the flight direction, seen from the side it was a thin line or nothing
                        // (transformation glow and sparks). Particles that hardly move (summoning's glow: 0.00001)
                        // have no flight direction - a plain billboard (a stretched one without speed is invisible).
                        // All of them have to fly: one at 0 m/s stretched along nothing is invisible (the fire
                        // storm's flames: 0.008 +- 0.03).
                        if ((pfx.VelAvg - pfx.VelVar) * _velocityScale >= _minStretchSpeed)
                        {
                            rendererModule.renderMode = ParticleSystemRenderMode.Stretch;
                            rendererModule.lengthScale = 1f;
                            rendererModule.velocityScale = 0f;
                        }
                        break;
                    default:
                        Logger.LogWarning($"visOrientation {pfx.VisOrientationS} not yet handled.", LogCat.Mesh);
                        break;
                }

                // A texture the game doesn't have (G1's transformation sparks: WAVEOFINSANITY_A0.TGA isn't in its
                // textures) drew plain white squares - only its trails show.
                if (isTextureMissing)
                    rendererModule.renderMode = ParticleSystemRenderMode.None;

                // Billboard vs Mesh (quad poly)
                // 1 => quad billboard (default). 0 => tri mesh (not supported directly) -> keep billboard and warn.
                if (pfx.VisTexIsQuadPoly == 0)
                {
                    Logger.LogWarning("visTexIsQuadPoly=0 (triMesh) is not supported; using billboard quad.", LogCat.Mesh);
                }
            }

            // Shape module
            {
                var shapeModule = particleSystem.shape;
                switch (pfx.ShpTypeS.ToUpper())
                {
                    case "SPHERE":
                        shapeModule.shapeType = ParticleSystemShapeType.Sphere;
                        break;
                    case "CIRCLE":
                        shapeModule.shapeType = ParticleSystemShapeType.Circle;
                        break;
                    case "BOX":
                        shapeModule.shapeType = ParticleSystemShapeType.Box;
                        break;
                    case "MESH":
                        shapeModule.shapeType = ParticleSystemShapeType.Sphere;
                        break;
                    case "POINT":
                        shapeModule.shapeType = ParticleSystemShapeType.Sphere;
                        shapeModule.radius = 0f;
                        break;
                    case "LINE":
                        // Use circle with very small radius and arc to approximate a line, or leave as point with radiusThickness
                        shapeModule.shapeType = ParticleSystemShapeType.Cone;
                        shapeModule.radius = 0f;
                        shapeModule.angle = 0f;
                        break;
                    default:
                        Logger.LogWarning($"Particle ShapeType {pfx.ShpTypeS} not yet handled.", LogCat.Mesh);
                        break;
                }

                var shapeDimensions = pfx.ShpDimS.Split();
                switch (shapeDimensions.Length)
                {
                    case 1:
                        // cm in m
                        shapeModule.radius = float.Parse(shapeDimensions[0]) / 100;
                        break;
                    case 2:
                        // e.g. circle radius (x) and thickness (y) not supported separately. Use x as radius
                        if (float.TryParse(shapeDimensions[0], out var r))
                            shapeModule.radius = r / 100f;
                        break;
                    case 3:
                        // Box or sphere scale in cm -> m
                        if (float.TryParse(shapeDimensions[0], out var sx) &&
                            float.TryParse(shapeDimensions[1], out var sy) &&
                            float.TryParse(shapeDimensions[2], out var sz))
                        {
                            shapeModule.scale = new Vector3(sx / 100f, sy / 100f, sz / 100f);
                        }
                        break;
                    default:
                        Logger.LogWarning($"shpDim >{pfx.ShpDimS}< not yet handled", LogCat.Mesh);
                        break;
                }

                // Apply direction mode and angle variations. RAND only randomizes the direction, the emitter keeps
                // its Gothic shape (ApplyGothicShapeAndDirection) - the old point-like sphere for RAND was already
                // unreachable on the author's branch (its flag's default).
                if (pfx.DirModeS.EqualsIgnoreCase("RAND"))
                {
                    shapeModule.randomDirectionAmount = 1f;
                }
                else if (pfx.DirModeS.EqualsIgnoreCase("DIR"))
                {
                    // Fixed direction using head/elev angles
                    shapeModule.angle = 0f;
                    shapeModule.randomDirectionAmount = 0f;
                    shapeModule.rotation = new Vector3(pfx.DirAngleElev, pfx.DirAngleHead, 0);
                }

                var shapeOffsetVec = pfx.ShpOffsetVecS.Split();
                if (float.TryParse(shapeOffsetVec[0], out var x) && float.TryParse(shapeOffsetVec[1], out var y) &&
                    float.TryParse(shapeOffsetVec[2], out var z))
                {
                    shapeModule.position = new Vector3(x / 100, y / 100, z / 100);
                }

                shapeModule.alignToDirection = false; // Don't align to direction for blood splatter
            }

            // Only a requested position. Quaternion's == / != compare by dot product (default != default is true) -
            // Equals() compares the components. Before the velocity: it takes the emitter's rotation into the world.
            var hasRotation = !RootRotation.Equals(default(Quaternion));
            if (RootPosition != Vector3.zero || hasRotation)
                RootGo.transform.SetPositionAndRotation(RootPosition, hasRotation ? RootRotation : Quaternion.identity);

            ApplyGothicShapeAndDirection(pfx, particleSystem, pfxGo);

            // Velocity over Lifetime module (for directional spread and TARGET)
            {
                var velocityModule = particleSystem.velocityOverLifetime;
                
                if (pfx.DirModeS.ToUpper() == "RAND")
                {
                    // For RAND mode, particles should spread in multiple directions
                    // The shape module handles the initial random direction
                    // We don't need additional velocity over lifetime for basic spreading
                    velocityModule.enabled = false;
                }
                else if (pfx.DirModeS.ToUpper() == "TARGET" && !string.IsNullOrEmpty(pfx.DirModeTargetPosS) && pfx.DirModeTargetPosS != "=")
                {
                    // Direct particles towards a fixed target position; we override main.startSpeed
                    var posTokens = pfx.DirModeTargetPosS.Split();
                    if (posTokens.Length >= 3 &&
                        float.TryParse(posTokens[0], out var tx) &&
                        float.TryParse(posTokens[1], out var ty) &&
                        float.TryParse(posTokens[2], out var tz))
                    {
                        var target = new Vector3(tx / 100f, ty / 100f, tz / 100f);
                        var origin = Vector3.zero; // assuming emitter origin in Local space by default
                        // The target is in the emitter's frame (as before) - into the world with the emitter's
                        // rotation at creation (GetVelocityRotation).
                        var toVelocitySpace = GetVelocityRotation(false, pfxGo, out var velocitySpace);
                        var dir = toVelocitySpace * (target - origin).normalized;

                        // Use average speed
                        var speed = Mathf.Max(0f, pfx.VelAvg);
                        velocityModule.enabled = true;
                        velocityModule.space = velocitySpace;
                        velocityModule.x = new ParticleSystem.MinMaxCurve(dir.x * speed);
                        velocityModule.y = new ParticleSystem.MinMaxCurve(dir.y * speed);
                        velocityModule.z = new ParticleSystem.MinMaxCurve(dir.z * speed);

                        // Ensure start speed does not add extra magnitude
                        var mainModule = particleSystem.main;
                        mainModule.startSpeed = 0f;
                    }
                }
            }

            // Collision module
            {
                var collision = particleSystem.collision;
                // ZenKit naming uses FlyCollisionDetectionB
                if (pfx.FlyCollisionDetectionB > 0)
                {
                    collision.enabled = true;
                    collision.type = ParticleSystemCollisionType.World;
                    collision.mode = ParticleSystemCollisionMode.Collision3D;
                    collision.collidesWith = ~0; // everything
                    collision.bounce = 0f;
                    collision.lifetimeLoss = 0f;
                }
            }

            // Trails module (basic)
            {
                var trails = particleSystem.trails;
                var wantTrail = pfx.TrlWidth > 0f || (!string.IsNullOrEmpty(pfx.TrlTextureS) && pfx.TrlTextureS != "=");
                if (wantTrail)
                {
                    trails.enabled = true;
                    trails.ratio = 1f;
                    trails.lifetime = 0.25f;
                    trails.widthOverTrail = pfx.TrlWidth > 0 ? new ParticleSystem.MinMaxCurve(pfx.TrlWidth / 100f) : new ParticleSystem.MinMaxCurve(0.1f);
                    // trlWidth is the trail's width in cm - Unity multiplied it by the particle's size (the
                    // transformation's lightning: 2 cm x 1 cm particles = 0.2 mm).
                    trails.sizeAffectsWidth = false;

                    // Assign trail material if texture provided
                    if (!string.IsNullOrEmpty(pfx.TrlTextureS) && pfx.TrlTextureS != "=")
                    {
                        var trailMat = new Material(Constants.ShaderUnlitParticles);
                        _textureService.SetTexture(pfx.TrlTextureS, trailMat);
                        if (pfx.VisAlphaFuncS.EqualsIgnoreCase("ADD"))
                            trailMat.ToAdditiveMode();
                        else
                            trailMat.ToParticleAlphaBlendMode();
                        trailMat.SetInt("_Cull", (int)CullMode.Off);
                        trails.lifetime = _trailLifetime;
                        trails.inheritParticleColor = true;
                        var renderer = pfxGo.GetComponent<ParticleSystemRenderer>();
                        renderer.trailMaterial = trailMat;
                        // Without its particles the trails are the effect - they don't take the invisible particles'
                        // alpha (transformation: 20 of 255).
                        if (renderer.renderMode == ParticleSystemRenderMode.None)
                            trails.inheritParticleColor = false;
                    }
                }
            }

            particleSystem.Play();
            CreateSubEmitter(pfx, pfxGo);

            if (_loggedPfx.Add(_visualName))
            {
                var main = particleSystem.main;
                Logger.Log($"[PFX] {_visualName}: at {pfxGo.transform.position}, loop={main.loop}, " +
                           $"rate={particleSystem.emission.rateOverTimeMultiplier:F1}/s, " +
                           $"duration={main.duration:F2}s, " +
                           $"life={main.startLifetime.constantMax:F2}s, size={main.startSize.constantMax:F2}, " +
                           $"shape={pfx.ShpTypeS} dir={pfx.DirModeS} vel={pfx.VelAvg}", LogCat.Mesh);
            }

            // WARNING: If we provided an existing GO, then it will also destroy other Components. We assume it's a new GO() for Destroy only.
            if (!particleSystem.main.loop && _destroyAfterPlay)
            {
                // A burst's particles outlive its emission (fireball explosion: 1.4 s) - they vanished after 1 s.
                var lifetime = _isGothicBurst ? (pfx.LspPartAvg + pfx.LspPartVar) / 1000f : 0f;
                UnityEngine.Object.Destroy(RootGo, particleSystem.main.duration + lifetime);
            }

            return pfxGo;
        }
    }
}

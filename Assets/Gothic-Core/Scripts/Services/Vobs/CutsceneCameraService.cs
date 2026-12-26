using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Const;
using Gothic.Core.Domain.Vobs;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Vob;
using Gothic.Core.Services.Config;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Vobs
{
    /// <summary>
    /// Gothic's cutscene cameras (zCCSCamera): a trigger (Wld_SendTrigger, trigger lists, message filters) starts one,
    /// its duration or an untrigger ends it. Like in OpenGothic only one plays, the next one ends it. Knows where the
    /// camera is (TryGetPose) - the platform shows it (VR: VrCutsceneView).
    /// DeveloperConfig.EnableCutsceneCameras. Not saved: a loaded game starts at the hero.
    /// </summary>
    public class CutsceneCameraService
    {
        /// <summary>
        /// What the player's skip button does right now (GetSkipTarget).
        /// </summary>
        public enum SkipTarget
        {
            // Nothing to skip: the button is free (the menu opens, the view goes back to the hero).
            None,
            // The line being said in the dialog.
            Line,
            // The camera's picture.
            Camera
        }

        /// <summary>
        /// Order of the script that moves the view to the camera: after everything that reads the hero's head, before
        /// what follows the view (AfterViewOrder: rain, spectator camera).
        /// </summary>
        public const int ViewOrder = 10000;
        public const int AfterViewOrder = ViewOrder + 1;

        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        // Cameras that wait for an untrigger (G2 Irdorath, 3-10 s) must not hold the player forever if it never comes.
        private const float _maxSecondsWithoutUntrigger = 60f;
        // A camera that waits for an untrigger and whose scene is over (IsSceneOver) ends after this long quiet.
        private const float _sceneOverQuietSeconds = 10f;
        // Ambient lines (smalltalk of NPCs nearby) aren't the scene's.
        private const string _ambientLinePrefix = "SVM_";

        // From here on the hero is out of the picture: his effects belong to the shot (see GetHeroEffectOrigin).
        private const float _heroEffectMinDistance = 15f;
        // Effects start at the hero's feet - at the camera as far below the view.
        private const float _headHeight = 1.7f;

        private readonly Dictionary<string, ICutsceneCamera> _cameras = new();
        private List<IVirtualObject> _worldVobs = new();
        private CutsceneCameraShot _shot;
        private float _time;
        // The world's scripts start scenes that are a chain of events (DaedalusConst.CutsceneStartFunc): set per
        // camera in Trigger, not looked up every frame.
        private bool _hasSceneScript;
        private Vector3? _viewPosition;
        private Transform _effectOrigin;
        // The view's fallback, looked up again when the scene's camera is gone (loading -> world).
        private Camera _mainCamera;
        // The playing camera's scene (IsSceneOver): a dialog was open under it, how long nothing went on.
        private bool _hadDialog;
        private float _quietSeconds;

        public bool IsPlaying => _shot != null;

        public CutsceneCameraService()
        {
            // A line of the scene (in a dialog or not) - it goes on.
            GlobalEventDispatcher.NpcLineStarted.AddListener((_, line, _) =>
            {
                if (line == null || !line.StartsWith(_ambientLinePrefix, System.StringComparison.OrdinalIgnoreCase))
                    _quietSeconds = 0f;
            });
        }

        /// <summary>
        /// The camera's picture may be skipped: Skip only ends the picture, the script, its speech and its next cameras
        /// go on. So not in The Chronicles Of Myrtana's scenes that wait for an untrigger - people walk and talk, the
        /// next camera starts: there the player skips the line being said (GetSkipTarget).
        /// </summary>
        public bool CanSkip => _shot != null && (_shot.IsEndingItself || !_hasSceneScript);

        // Resolved when first used: DialogService -> NpcService -> VobService -> this service is a DI cycle. Kept, the
        // softlock safety asks it every frame of a camera.
        private DialogService _dialogService;
        private DialogService DialogService =>
            _dialogService ??= ReflexProjectInstaller.DIContainer.Resolve<DialogService>();

        public IEnumerable<string> CameraNames => _cameras.Keys;

        /// <summary>
        /// Where the player's view is while it's away from the hero (set by the platform), null = at his head. Readers
        /// ask TryGetViewPosition.
        /// </summary>
        public Vector3? ViewPosition
        {
            get => _viewPosition;
            set
            {
                _viewPosition = value;
                if (value.HasValue && _effectOrigin != null)
                    _effectOrigin.position = value.Value + Vector3.down * _headHeight;
            }
        }

        /// <summary>
        /// Where the player's view is - the one answer for everything picked around it (faces, fires, lights, the VOBs
        /// to build next): the cutscene camera while it shows the picture (ViewPosition; the main camera moves there
        /// only right before rendering), else the scene's main camera at the hero's head. False without a camera
        /// (loading).
        /// </summary>
        public bool TryGetViewPosition(out Vector3 position)
        {
            if (_viewPosition.HasValue)
            {
                position = _viewPosition.Value;
                return true;
            }

            if (_mainCamera == null || !_mainCamera.isActiveAndEnabled)
                _mainCamera = Camera.main;
            if (_mainCamera == null)
            {
                position = default;
                return false;
            }

            position = _mainCamera.transform.position;
            return true;
        }

        /// <summary>
        /// Where an effect on the hero plays. Scripts put a cutscene's rain on the hero (New Balance's intro: the
        /// camera circles Xardas' tower, the hero stands inside) - it goes with a camera that is far away from him.
        /// When the shot ends, it stays where the camera was until it's over.
        /// </summary>
        public Transform GetHeroEffectOrigin(Transform hero)
        {
            if (!_viewPosition.HasValue ||
                Vector3.Distance(_viewPosition.Value, hero.position) < _heroEffectMinDistance)
                return hero;

            if (_effectOrigin == null)
            {
                _effectOrigin = new GameObject("CutsceneCamera-Effects").transform;
                ViewPosition = _viewPosition;
            }
            return _effectOrigin;
        }

        /// <summary>
        /// The world is left: its cameras are gone.
        /// </summary>
        public void ClearWorld()
        {
            End("world left");
            _cameras.Clear();
            _worldVobs = new List<IVirtualObject>();
        }

        public void SetWorldVobs(List<IVirtualObject> vobs)
        {
            _worldVobs = vobs;
        }

        /// <summary>
        /// Found by name like the other trigger VOBs - but a camera needs no GameObject.
        /// </summary>
        public void Register(ICutsceneCamera camera)
        {
            if (!string.IsNullOrEmpty(camera.Name))
                _cameras.TryAdd(camera.Name.ToUpperInvariant(), camera);
        }

        /// <summary>
        /// False if no camera has this name.
        /// </summary>
        public bool Trigger(string name)
        {
            if (!_cameras.TryGetValue(name.ToUpperInvariant(), out var camera))
                return false;

            if (!_configService.Dev.EnableCutsceneCameras)
            {
                Logger.Log($"[CutsceneCamera] '{name}' triggered, but EnableCutsceneCameras is off.", LogCat.Vob);
                return true;
            }

            // Already running: a second trigger doesn't restart it.
            if (IsCurrent(name))
                return true;

            var shot = CutsceneCameraReaderDomain.Read(camera, _worldVobs);
            if (shot == null)
            {
                Logger.LogWarning($"[CutsceneCamera] '{name}' has no key frames - not played.", LogCat.Vob);
                return true;
            }

            End("the next camera starts");
            _shot = shot;
            _hasSceneScript = _gameStateService.GothicVm?.GetSymbolByName(DaedalusConst.CutsceneStartFunc) != null;
            _time = 0f;
            _hadDialog = false;
            _quietSeconds = 0f;
            Logger.Log($"[CutsceneCamera] '{shot.Name}' starts: {shot.Duration:F1} s, " +
                       $"{shot.PositionKeys.Length} keys, {shot.TargetKeys.Length} targets, " +
                       $"focus '{camera.AutoFocusVob}', " +
                       (shot.IsEndingItself ? "ends itself" : "until untriggered"), LogCat.Vob);
            GlobalEventDispatcher.CutsceneCameraStarted.Invoke(shot.Name);
            _unityMonoService.StartCoroutine(Run(shot));
            return true;
        }

        /// <summary>
        /// False if no camera has this name.
        /// </summary>
        public bool Untrigger(string name)
        {
            if (!_cameras.ContainsKey(name.ToUpperInvariant()))
                return false;

            if (IsCurrent(name))
                End("untriggered");
            return true;
        }

        /// <summary>
        /// The one rule of the skip button while the view is at a camera (every platform asks it): in a dialog the line
        /// being said - the scene goes on from line to line; outside one the camera, if CanSkip; else nothing.
        /// </summary>
        public SkipTarget GetSkipTarget()
        {
            if (_shot == null)
                return SkipTarget.None;
            if (DialogService.GetTalking() != null)
                return SkipTarget.Line;
            return !_gameStateService.Dialogs.IsInDialog && CanSkip ? SkipTarget.Camera : SkipTarget.None;
        }

        /// <summary>
        /// The player pressed skip (the platform reads the input): does what GetSkipTarget says. False if nothing was
        /// skipped.
        /// </summary>
        public bool SkipPressed()
        {
            switch (GetSkipTarget())
            {
                case SkipTarget.Line:
                    var talker = DialogService.GetTalking();
                    Logger.Log("[CutsceneCamera] Skip: the line of " +
                               $"{talker.Instance?.GetName(ZenKit.Daedalus.NpcNameSlot.Slot0)}", LogCat.Vob);
                    DialogService.SkipCurrentDialogLine(talker.Props);
                    return true;
                case SkipTarget.Camera:
                    Skip();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Ends the camera's picture and says so (CutsceneCameraSkipped) - nothing in this game listens yet: the
        /// script, its speech and its next cameras go on.
        /// </summary>
        public void Skip()
        {
            if (_shot == null)
                return;

            var name = _shot.Name;
            End("skipped");
            GlobalEventDispatcher.CutsceneCameraSkipped.Invoke(name);
        }

        /// <summary>
        /// Ends the playing camera, whatever it waits for (Marvin). False if none plays.
        /// </summary>
        public bool EndCurrent()
        {
            var wasPlaying = IsPlaying;
            End("ended by hand");
            return wasPlaying;
        }

        /// <summary>
        /// The camera right now. False while none plays.
        /// </summary>
        public bool TryGetPose(out Vector3 position, out Vector3 lookDirection)
        {
            if (_shot == null)
            {
                position = lookDirection = default;
                return false;
            }

            var hero = _gameStateService.GothicVm?.GetHeroContainer()?.Go;
            position = CutsceneCameraPathDomain.GetPosition(_shot.PositionKeys, _time);
            lookDirection = CutsceneCameraPathDomain.GetLookDirection(_shot, _time,
                hero != null ? hero.transform.position : (Vector3?)null);
            return true;
        }

        private bool IsCurrent(string name)
        {
            return _shot != null && _shot.Name.EqualsIgnoreCase(name);
        }

        private IEnumerator Run(CutsceneCameraShot shot)
        {
            while (true)
            {
                yield return null;
                if (_shot != shot)
                    yield break;

                _time += Time.deltaTime;
                if (shot.IsEndingItself && _time >= shot.Duration + shot.EndDelay)
                    End("finished");
                else if (_time >= shot.Duration + shot.EndDelay + _maxSecondsWithoutUntrigger)
                    End("no untrigger came");
                else if (!shot.IsEndingItself && IsSceneOver(shot, Time.deltaTime))
                    End($"its scene is over: {(_hadDialog ? "the dialog under it ended" : "its key frames ran out")}" +
                        $", nothing went on for {_sceneOverQuietSeconds:F0} s - no untrigger came (softlock safety)");
            }
        }

        /// <summary>
        /// Softlock safety for a camera that waits for an untrigger - in Gothic only the scene's script ends it, and
        /// one that stays holds the hero (The Chronicles of Myrtana's reflecting amulet: TRAP90_SHOOT_05 stayed when
        /// the scene's end ran too early). Its scene is over when its key frames ran out (the picture only stands) or a
        /// dialog was open under it and closed, and then for _sceneOverQuietSeconds no dialog is open, the hero says
        /// nothing and nobody starts a line of the scene (ambient smalltalk doesn't count). A scene that goes on keeps
        /// it: a dialog, its lines, the next camera (Trigger starts the count again) - trialogue cameras
        /// (Q108_MEETING_*, KM_TRIALOG_*) play in a dialog and chain that way.
        /// </summary>
        private bool IsSceneOver(CutsceneCameraShot shot, float deltaTime)
        {
            if (_gameStateService.Dialogs.IsInDialog || DialogService.IsHeroInMonologue)
            {
                _hadDialog |= _gameStateService.Dialogs.IsInDialog;
                _quietSeconds = 0f;
                return false;
            }

            if (!_hadDialog && _time < shot.Duration + shot.EndDelay)
                return false;

            _quietSeconds += deltaTime;
            return _quietSeconds >= _sceneOverQuietSeconds;
        }

        private void End(string reason)
        {
            if (_shot == null)
                return;

            var name = _shot.Name;
            _shot = null;
            Logger.Log($"[CutsceneCamera] '{name}' ends after {_time:F1} s ({reason})", LogCat.Vob);
            GlobalEventDispatcher.CutsceneCameraEnded.Invoke(name);
        }
    }
}

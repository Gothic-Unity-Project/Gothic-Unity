using Gothic.Core.Domain.Vm;
using UnityEngine;

namespace Gothic.Core.Adapters.Vm
{
    /// <summary>
    /// Runs LeGo's FrameFunctions (VmLeGoFrameFunctionsDomain) every frame, like LeGo's hook in oCGame::Render - only
    /// while a world is loaded: the scheduled functions reach into NPCs and VOBs.
    /// </summary>
    public class LeGoFrameFunctionsAdapter : MonoBehaviour
    {
        private VmLeGoFrameFunctionsDomain _domain;
        private bool _isWorldRunning;

        public void Init(VmLeGoFrameFunctionsDomain domain)
        {
            _domain = domain;
        }

        private void Awake()
        {
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(OnWorldSceneLoaded);
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(OnLoadingSceneLoaded);
        }

        private void OnDestroy()
        {
            GlobalEventDispatcher.WorldSceneLoaded.RemoveListener(OnWorldSceneLoaded);
            GlobalEventDispatcher.LoadingSceneLoaded.RemoveListener(OnLoadingSceneLoaded);
        }

        private void OnWorldSceneLoaded()
        {
            _isWorldRunning = true;
        }

        /// <summary>
        /// A world loads (new game, save, level change): its scripts schedule their functions again in INIT_*.
        /// </summary>
        private void OnLoadingSceneLoaded()
        {
            _isWorldRunning = false;
            _domain?.Clear();
        }

        private void Update()
        {
            if (_domain == null || !_isWorldRunning)
                return;
            // Game time stops while the game is paused (Time.timeScale 0: menus, videos).
            _domain.Tick(Time.unscaledDeltaTime, Time.deltaTime);
        }
    }
}

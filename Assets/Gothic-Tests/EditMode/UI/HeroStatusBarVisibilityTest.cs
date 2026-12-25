using System.Reflection;
using Gothic.Core;
using Gothic.Core.Adapters.UI.StatusBars;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace Gothic.Tests.EditMode.UI
{
    /// <summary>
    /// When the hero's health bar is shown (StatusBarAdapter): in the world, not in menus, while a video really plays
    /// or a cutscene camera runs. Regression: a PlayVideo whose file is missing (mods without a video folder, e.g.
    /// Chronicles of Myrtana's "IntroKm.bik") hid the bar for the whole game - the skipped video never ends.
    /// The real GlobalEventDispatcher events are fired, so a handler on the wrong event fails here.
    /// </summary>
    public class HeroStatusBarVisibilityTest
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private GameObject _gameObject;
        private StatusBarAdapter _bar;
        private Image _background;

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("HeroHealthBar", typeof(RectTransform));
            _background = _gameObject.AddComponent<Image>();
            var valueObject = new GameObject("Value", typeof(RectTransform));
            valueObject.transform.SetParent(_gameObject.transform);
            var value = valueObject.AddComponent<Image>();

            _bar = _gameObject.AddComponent<StatusBarAdapter>();
            SetField("_statusType", StatusBarAdapter.StatusType.Health);
            SetField("_isPlayer", true);
            SetField("_background", _background);
            SetField("_statusValue", value);

            // Edit mode doesn't run the MonoBehaviour messages.
            Invoke("Awake");
        }

        [TearDown]
        public void TearDown()
        {
            Invoke("OnDestroy");
            Object.DestroyImmediate(_gameObject);
        }

        [Test]
        public void HiddenUntilTheWorldIsLoaded()
        {
            Assert.IsFalse(_background.enabled, "Shown before the world (menus, loading).");

            GlobalEventDispatcher.WorldSceneLoaded.Invoke();
            Assert.IsTrue(_background.enabled, "Not shown in the world.");

            GlobalEventDispatcher.LoadingSceneLoaded.Invoke();
            Assert.IsFalse(_background.enabled, "Shown on the loading screen.");
        }

        [Test]
        public void AMissingVideoDoesNotHideTheBar()
        {
            GlobalEventDispatcher.WorldSceneLoaded.Invoke();

            // VRCinemaService skips a missing file: no VideoPlaybackStarted, no VideoPlaybackFinished.
            GlobalEventDispatcher.PlayVideo.Invoke("IntroKm.bik");
            Assert.IsTrue(_background.enabled, "A video that never played hid the bar.");

            // The order of the build log: the intro's PlayVideo comes before the world scene is loaded.
            GlobalEventDispatcher.LoadingSceneLoaded.Invoke();
            GlobalEventDispatcher.PlayVideo.Invoke("IntroKm.bik");
            GlobalEventDispatcher.WorldSceneLoaded.Invoke();
            Assert.IsTrue(_background.enabled, "A video that never played kept the bar hidden in the next world.");
        }

        [Test]
        public void HiddenWhileAVideoPlays()
        {
            GlobalEventDispatcher.WorldSceneLoaded.Invoke();

            GlobalEventDispatcher.VideoPlaybackStarted.Invoke();
            Assert.IsFalse(_background.enabled, "Shown during a video.");

            GlobalEventDispatcher.VideoPlaybackFinished.Invoke();
            Assert.IsTrue(_background.enabled, "Not shown again after the video.");
        }

        [Test]
        public void HiddenWhileACutsceneCameraRuns()
        {
            GlobalEventDispatcher.WorldSceneLoaded.Invoke();

            GlobalEventDispatcher.CutsceneCameraStarted.Invoke("TEST_CAM");
            Assert.IsFalse(_background.enabled, "Shown during a cutscene camera.");

            GlobalEventDispatcher.CutsceneCameraEnded.Invoke("TEST_CAM");
            Assert.IsTrue(_background.enabled, "Not shown again after the cutscene camera.");
        }

        private void SetField(string name, object value)
        {
            var field = typeof(StatusBarAdapter).GetField(name, Private);
            Assert.IsNotNull(field, $"StatusBarAdapter has no field {name} anymore.");
            field.SetValue(_bar, value);
        }

        private void Invoke(string methodName)
        {
            var method = typeof(StatusBarAdapter).GetMethod(methodName, Private);
            Assert.IsNotNull(method, $"StatusBarAdapter has no {methodName} anymore.");
            method.Invoke(_bar, null);
        }
    }
}

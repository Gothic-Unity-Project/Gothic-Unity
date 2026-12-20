using System;
using Gothic.Core;
using Gothic.Core.Adapters.Animations.Morph;
using Gothic.Core.Extensions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// The face of the hero's body while a cutscene camera sees it: the lips move with his lines and he blinks, like an
    /// NPC (HeadMorph). Nothing is set up or runs before he is seen.
    /// </summary>
    public class VrHeroFace : IDisposable
    {
        private GameObject _head;
        private string _headName;
        private HeadMorph _morph;
        // The head's own copy of the cached mesh, made for morphing.
        private Mesh _morphedMesh;
        private bool _isSeen;
        private float _speaksUntil;

        public void Initialize()
        {
            GlobalEventDispatcher.HeroLineStarted.AddListener(OnHeroLineStarted);
            GlobalEventDispatcher.HeroLineEnded.AddListener(OnHeroLineEnded);
        }

        public void Dispose()
        {
            GlobalEventDispatcher.HeroLineStarted.RemoveListener(OnHeroLineStarted);
            GlobalEventDispatcher.HeroLineEnded.RemoveListener(OnHeroLineEnded);
            Clear();
        }

        /// <param name="head">The object with the head's mesh.</param>
        /// <param name="headName">Its morph mesh.</param>
        public void Bind(GameObject head, string headName)
        {
            _head = head;
            _headName = headName;
        }

        /// <summary>
        /// The body is gone or built anew.
        /// </summary>
        public void Clear()
        {
            if (_morphedMesh != null)
                Object.Destroy(_morphedMesh);
            _morphedMesh = null;
            _morph = null;
            _head = null;
            _isSeen = false;
        }

        public void SetSeen(bool isSeen)
        {
            _isSeen = isSeen;
            if (_head == null || string.IsNullOrEmpty(_headName))
                return;

            if (isSeen && _morph == null)
            {
                _morphedMesh = _head.GetComponent<MeshFilter>().mesh;
                _morph = _head.AddComponent<HeadMorph>().Inject();
                _morph.HeadName = _headName;
            }
            if (_morph == null)
                return;

            _morph.enabled = isSeen;
            if (isSeen)
                MoveLips();
            else
                StopLips();
        }

        private void OnHeroLineStarted(float seconds)
        {
            _speaksUntil = Time.time + seconds;
            MoveLips();
        }

        private void OnHeroLineEnded()
        {
            _speaksUntil = 0f;
            StopLips();
        }

        /// <summary>
        /// For the rest of the line: the view can come in the middle of it.
        /// </summary>
        private void MoveLips()
        {
            var seconds = _speaksUntil - Time.time;
            if (_isSeen && _morph != null && seconds > 0f)
                _morph.StartFaceAnimation(_morph.GetAnimationNameByType(HeadMorph.HeadMorphType.Viseme), 1f, seconds);
        }

        private void StopLips()
        {
            if (_morph != null)
                _morph.StopAnimation(_morph.GetAnimationNameByType(HeadMorph.HeadMorphType.Viseme));
        }
    }
}

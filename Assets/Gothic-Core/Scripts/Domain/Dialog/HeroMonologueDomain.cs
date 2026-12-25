using System;
using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Dialog
{
    /// <summary>
    /// What the hero says to himself outside a dialog (AI_Output(hero, nobody/hero, ...), Dolina Zombie at places he
    /// gets to): the lines play one after the other like the engine's output queue - a script that says two in a row
    /// is heard in full. Nobody runs the VR hero's own queue, so this does. A loaded game drops what is left (Stop).
    /// Owned by DialogService (new().Inject()).
    /// </summary>
    public class HeroMonologueDomain
    {
        [Inject] private readonly UnityMonoService _unityMonoService;

        // A line whose audio length is broken must not hold the ones after it forever.
        private const float _maxLineSeconds = 30f;

        private readonly Queue<Output> _lines = new();
        private Output _current;
        private Coroutine _runner;
        private bool _isRunning;

        /// <summary>
        /// The hero says a line to himself right now, or one is waiting for its turn.
        /// </summary>
        public bool IsTalking => _current != null || _lines.Count > 0;

        public void Say(Output line)
        {
            _lines.Enqueue(line);
            if (_isRunning)
                return;

            // Run() sets the flag first: a coroutine runs synchronously until its first yield.
            _runner = _unityMonoService.StartCoroutine(Run());
        }

        /// <summary>
        /// The line playing stops, the waiting ones are dropped (a game is loaded).
        /// </summary>
        public void Stop()
        {
            if (_runner != null)
                _unityMonoService.StopCoroutine(_runner);
            _runner = null;
            _isRunning = false;

            var dropped = _lines.Count + (_current != null ? 1 : 0);
            _lines.Clear();
            if (_current != null)
                TryStep(_current, () => _current.StopImmediately());
            _current = null;
            if (dropped > 0)
                Logger.Log($"[Monologue] {dropped} line(s) of the hero to himself dropped.", LogCat.Dialog);
        }

        private IEnumerator Run()
        {
            _isRunning = true;
            while (_lines.Count > 0)
            {
                var line = _lines.Dequeue();
                _current = line;
                var startTime = Time.time;
                if (TryStep(line, line.Start))
                {
                    while (_current == line && !IsFinished(line) && Time.time - startTime < _maxLineSeconds)
                        yield return null;
                }

                if (_current != line)
                    yield break;
                _current = null;
            }

            _isRunning = false;
            _runner = null;
        }

        /// <summary>
        /// A broken line (the hero container replaced meanwhile) counts as finished: the coroutine goes on.
        /// </summary>
        private bool IsFinished(Output line)
        {
            var isFinished = true;
            TryStep(line, () => isFinished = line.IsFinished());
            return isFinished;
        }

        private static bool TryStep(Output line, Action step)
        {
            try
            {
                step();
                return true;
            }
            catch (Exception e)
            {
                Logger.LogWarning($"[Monologue] The hero's line {line.GetType().Name} failed: {e.Message}",
                    LogCat.Dialog);
                return false;
            }
        }
    }
}

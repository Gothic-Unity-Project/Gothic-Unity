using System.Collections.Generic;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.Core.Domain.Dialog
{
    /// <summary>
    /// The NPCs who say a script's lines (AI_Output) - the dialog partner's and the hero's, and those of the others in
    /// the scene. The Chronicles Of Myrtana (a Gothic 2 mod) starts scenes from a frame function: in Silbach (Q108) Kurt
    /// and Jorn talk to the hero with no dialog open, and between two of its dialogs they go on talking. While one of
    /// them still has a line to say near the hero, a scene runs (IsRunning); who says one right now can be skipped
    /// (GetTalking).
    /// Owned by DialogService (new().Inject()). Not saved: the queued lines aren't either.
    /// </summary>
    public class SceneLinesDomain
    {
        [Inject] private readonly NpcService _npcService;

        // Farther away the hero isn't in the scene any more (a speaker whose AI doesn't run there keeps his lines).
        private const float _maxDistance = 25f;

        private readonly List<NpcContainer> _speakers = new();

        /// <summary>
        /// A line of this NPC is queued (the hero's lines are queued on the NPC he talks to).
        /// </summary>
        public void OnLineQueued(NpcContainer npc)
        {
            if (npc != null && !_speakers.Contains(npc))
                _speakers.Add(npc);
        }

        /// <summary>
        /// Somebody near the hero still has a line of the scene to say.
        /// </summary>
        public bool IsRunning
        {
            get
            {
                Prune();
                return _speakers.Count > 0;
            }
        }

        public bool IsSpeaker(NpcContainer npc)
        {
            Prune();
            return _speakers.Contains(npc);
        }

        /// <summary>
        /// The one whose line plays right now (the hero's lines play on the NPC he talks to). Null if none does.
        /// </summary>
        public NpcContainer GetTalking()
        {
            Prune();
            return _speakers.Find(IsSaying);
        }

        /// <summary>
        /// A game is loaded: the NPCs go with the world.
        /// </summary>
        public void Clear()
        {
            _speakers.Clear();
        }

        /// <summary>
        /// The line plays right now: a script's line (not an SVM), not ended yet. The ended one stays the current
        /// action until the next one starts.
        /// </summary>
        public static bool IsSaying(NpcContainer npc)
        {
            var action = npc.Props?.CurrentAction;
            return action != null && action.GetType() == typeof(Output) && !action.HasEnded;
        }

        private void Prune()
        {
            if (_speakers.Count == 0)
                return;

            var hero = _npcService.GetHeroContainer()?.Go;
            for (var i = _speakers.Count - 1; i >= 0; i--)
            {
                var npc = _speakers[i];
                if (npc.Go == null || npc.Props == null || npc.Props.IsDead || !HasLineToSay(npc) || IsFar(npc, hero))
                    _speakers.RemoveAt(i);
            }
        }

        private static bool IsFar(NpcContainer npc, GameObject hero)
        {
            return hero != null && Vector3.Distance(hero.transform.position, npc.Go.transform.position) > _maxDistance;
        }

        private static bool HasLineToSay(NpcContainer npc)
        {
            return IsSaying(npc) || npc.Props.HasQueued(action => action.GetType() == typeof(Output));
        }
    }
}

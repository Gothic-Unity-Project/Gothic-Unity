using Gothic.Core.Models.Container;
using Gothic.Core.Extensions;
using Gothic.Core.Services.Caches;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class OutputSvm : Output
    {
        // About as long as a smalltalk line.
        private const float _silentSmalltalkSeconds = 2f;

        private string _preparedSvmFileName;

        // Overwriting this lookup as it let's us reuse the inherited Output class.
        protected override string OutputName => _preparedSvmFileName;

        public OutputSvm(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        public override void Start()
        {
            var svm = VmCacheService.TryGetSvmData(NpcInstance.Voice);
            // G1's ZS_ClearRoom says "$WhyAreYouInHere " (trailing space) - not mapped,
            // the NPC moved his lips without sound and subtitle.
            var key = Action.String0;
            if (key != null)
                key = key.Trim();
            _preparedSvmFileName = svm?.GetAudioName(key);

            // A key ZenKit's SvmInstance doesn't know (a mod's own C_SVM member). Vanilla scripts name every entry
            // SVM_<voice>_<key>, like the OU.BIN subtitle.
            if (_preparedSvmFileName == null && svm != null && !string.IsNullOrEmpty(key))
                _preparedSvmFileName = $"SVM_{NpcInstance.Voice}_{key.TrimStart('$')}";

            if (_preparedSvmFileName == null)
            {
                IsFinishedFlag = true;
                return;
            }

            // Nothing is heard or shown, the NPC waits as long as he would talk: his smalltalk loop keeps its pace.
            if (Action.Int0 != 0 && DialogService.IsSmalltalkSilenced(NpcContainer, key))
            {
                if (Action.Bool0)
                    IsFinishedFlag = true;
                else
                    _audioPlaySeconds = _silentSmalltalkSeconds;
                return;
            }

            base.Start();

            // Hero SVM or overlay SVM: audio plays, queue continues immediately.
            // Bool0 = true means AI_OutputSVM_Overlay — fire-and-forget for NPC combat chatter.
            if (Action.Int0 == 0)
                StartHeroFireAndForget();
            else if (Action.Bool0)
            {
                PrefabProps.NpcSubtitles.ScheduleHide(_audioPlaySeconds);
                IsFinishedFlag = true;
            }
        }
    }
}

using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Animations;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Vobs;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Vob
{
    public class MobAnimatorFactory : IMobAnimatorFactory
    {
        [Inject] private readonly AudioService _audioService;

        public IMobAnimator GetOrCreate(VobContainer mob, AnimationSkeleton skeleton)
        {
            if (mob?.Go == null || skeleton == null)
                return null;

            if (mob.Go.TryGetComponent<MobAnimator>(out var animator))
                return animator;

            // The nodes are mapped once: a lazily loaded mob without its mesh yet gets its animator later.
            if (mob.Go.TryGetComponent<VobLoader>(out var loader) && !loader.IsLoaded)
            {
                Logger.LogEditor($"[MobAnimation] {mob.Vob?.Name} isn't loaded yet - its animation is skipped.",
                    LogCat.Vob);
                return null;
            }

            animator = mob.Go.AddComponent<MobAnimator>();
            animator.Init(skeleton, _audioService.SoundEffectsGroup);
            return animator;
        }

        public IMobAnimator TryGet(VobContainer mob)
        {
            if (mob?.Go == null)
                return null;

            return mob.Go.TryGetComponent<MobAnimator>(out var animator) ? animator : null;
        }
    }
}

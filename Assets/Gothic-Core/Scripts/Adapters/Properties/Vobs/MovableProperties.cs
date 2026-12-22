using Gothic.Core.Services.Caches;
using Reflex.Attributes;
using ZenKit.Vobs;

namespace Gothic.Core.Adapters.Properties.Vobs
{
    public class MovableProperties : VobProperties2
    {
        [Inject] private readonly VmCacheService _vmCacheService;

        public MovableProperties(IVirtualObject vob) : base(vob)
        { }

        public override string GetFocusName()
        {
            return _vmCacheService.GetMobFocusName(VobAs<IMovableObject>());
        }
    }
}

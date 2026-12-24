namespace Gothic.Core.Services.Context
{
    /// <summary>
    /// The sound range rule the game version module registered (G2ContextBootstrap). Without one, every sound keeps
    /// Gothic's range.
    /// </summary>
    public class ContextSoundRangeService : IContextSoundRangeService
    {
        private IContextSoundRangeService _impl;

        public void SetImpl(IContextSoundRangeService impl)
        {
            _impl = impl;
        }

        public float GetRangeMeters(int npcInstanceIndex, string sfxName, float gothicRangeMeters)
        {
            return _impl == null
                ? gothicRangeMeters
                : _impl.GetRangeMeters(npcInstanceIndex, sfxName, gothicRangeMeters);
        }
    }
}

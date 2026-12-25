using Gothic.Core.Domain.Vm;

namespace Gothic.Core.Services.Vm
{
    public class VmExternalService
    {
        private VmExternalDomain _domain = new();

        // One per Gothic VM, null while its scripts have no Ikarus.
        private VmIkarusLeGoDomain _ikarusLeGoDomain;

        public void RegisterExternals()
        {
            _domain.RegisterExternals();
        }

        public void RegisterIkarusLeGo()
        {
            _ikarusLeGoDomain = new VmIkarusLeGoDomain();
            _ikarusLeGoDomain.Init();
        }

        /// <summary>
        /// Before another Gothic VM replaces the running one.
        /// </summary>
        public void StopIkarusLeGo()
        {
            _ikarusLeGoDomain?.Stop();
            _ikarusLeGoDomain = null;
        }

        /// <summary>
        /// Gothic2 isn't calling this external function in NotR within Daedalus. Therefore, we set it here.
        /// </summary>
        public void ExchangeGuildAttitudes(string name)
        {
            _domain.Wld_ExchangeGuildAttitudes(name);
        }
    }
}

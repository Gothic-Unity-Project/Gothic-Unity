using System;
using System.Collections.Generic;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Models.Npc;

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
        /// A hit, before its damage is taken: a mod's oCNpc::OnDamage hooks (LeGo) may change its damage and whether
        /// it kills. Nothing without Ikarus.
        /// </summary>
        /// <returns>The stats of the NPCs before the hooks: what the hooks wrote into the NPCs' instances is the
        /// caller's to take over (NpcService.TakeOverScriptWrites). Empty if no hook ran.</returns>
        public IReadOnlyList<NpcStatsSnapshot> RunDamageHooks(DamageDescriptor descriptor)
        {
            return _ikarusLeGoDomain?.RunDamageHooks(descriptor) ?? Array.Empty<NpcStatsSnapshot>();
        }

        /// <summary>
        /// The hit's damage is taken: the mod's hooks behind it run (life steal, ...). Ends the hit.
        /// </summary>
        /// <returns>Like <see cref="RunDamageHooks"/>.</returns>
        public IReadOnlyList<NpcStatsSnapshot> RunDamageAppliedHooks(DamageDescriptor descriptor)
        {
            return _ikarusLeGoDomain?.RunDamageAppliedHooks(descriptor) ?? Array.Empty<NpcStatsSnapshot>();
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

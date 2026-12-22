using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.Core.Services.Vobs;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// Ikarus' MEM_SearchVobByName(name) for movers: a block of the scripts' memory laid out as their zCMover class,
    /// whose moverState, moveSpeed and stayOpenTimeSec are the mover's VOB (VmMoverMemoryBlock). The Chronicles Of
    /// Myrtana (a Gothic 2 mod) calls it in 437 functions: trigger a mover, wait until moverState says it arrived, then
    /// give its collision back; MG102-MG104 and Q514 also slow movers down. Its objectName and vtable are filled in,
    /// the other engine fields read 0. Names of other VOBs still give null, logged once per name.
    /// One block per name for the whole game: it finds the mover of that name in the current world when read.
    /// One per Gothic VM, owned by VmIkarusLeGoDomain.
    /// </summary>
    public class VmIkarusMoverDomain
    {
        [Inject] private readonly GameStateService _gameStateService;

        private const string _searchFunction = "MEM_SEARCHVOBBYNAME";
        private const string _moverClass = "ZCMOVER";
        private const string _moverVtable = "ZCMOVER_VTBL";
        private const string _objectNameField = "ZCMOVER._ZCOBJECT_OBJECTNAME";
        private const string _vtableField = "ZCMOVER._VTBL";
        private const string _moverStateField = "ZCMOVER.MOVERSTATE";
        private const string _moveSpeedField = "ZCMOVER.MOVESPEED";
        private const string _stayOpenTimeField = "ZCMOVER.STAYOPENTIMESEC";

        private DaedalusVm _vm;
        private VmVirtualMemory _memory;
        private int _blockSize;
        private readonly Dictionary<string, int> _addresses = new();

        public VmIkarusMoverDomain()
        {
            this.Inject();
        }

        /// <returns>False if the scripts have no Ikarus zCMover or MEM_SearchVobByName: nothing overridden.</returns>
        public bool Init(VmExternalGuard guard, VmVirtualMemory memory)
        {
            _vm = _gameStateService.GothicVm;
            _memory = memory;
            var moverClass = _vm.GetSymbolByName(_moverClass);
            if (moverClass is not { Type: DaedalusDataType.Class } || Offset(_moverStateField) < 0 ||
                !_vm.HasSignature(_searchFunction, typeof(int), typeof(string)))
                return false;

            _blockSize = (int)moverClass.ClassSize;
            guard.OverrideFunction<int, string>(_searchFunction, Search);
            return true;
        }

        public void Stop()
        {
            _addresses.Clear();
        }

        private int Search(string name)
        {
            if (string.IsNullOrEmpty(name))
                return 0;

            var key = name.ToUpperInvariant();
            if (_addresses.TryGetValue(key, out var address))
                return address;

            var container = FindMover(name);
            if (container == null)
            {
                Logger.LogWarningOnce($"Ikarus.SearchVob {key}",
                    $"[Ikarus] MEM_SearchVobByName({name}): no mover of that name - null (only movers are emulated, " +
                    "logged once).", LogCat.ZenKit);
                return 0;
            }

            _addresses[key] = address = CreateBlock(name, container);
            Logger.Log($"[Ikarus] MEM_SearchVobByName({name}): the mover is in the scripts' memory.", LogCat.ZenKit);
            return address;
        }

        private int CreateBlock(string name, VobContainer found)
        {
            // Looked up again once its GO is gone: another world (or a reloaded one) has its own mover of that name.
            var container = found;
            IMover GetMover()
            {
                if (container?.Go == null)
                    container = FindMover(name);
                return container?.Vob as IMover;
            }

            var block = new VmMoverMemoryBlock(name, GetMover, Offset(_moverStateField), Offset(_moveSpeedField),
                Offset(_stayOpenTimeField));
            var address = _memory.AllocMapped(_blockSize, block);
            if (Offset(_objectNameField) >= 0)
                _memory.WriteString(address + Offset(_objectNameField), found.Vob.Name);
            var vtable = _vm.GetSymbolByName(_moverVtable);
            if (vtable is { Type: DaedalusDataType.Int } && Offset(_vtableField) >= 0)
                _memory.WriteInt(address + Offset(_vtableField), vtable.GetInt(0));
            return address;
        }

        private static VobContainer FindMover(string name)
        {
            // Resolved when called - injected, the VOB services closed a DI cycle through VmExternalService.
            var vobService = ReflexProjectInstaller.DIContainer.Resolve<VobService>();
            return vobService.TryGetMovers(name, out var movers) && movers.Count > 0 ? movers[0] : null;
        }

        /// <returns>The field's offset in the scripts' class, -1 if it has none.</returns>
        private int Offset(string field)
        {
            var symbol = _vm.GetSymbolByName(field);
            return symbol is { IsMember: true } ? (int)symbol.OffsetAsMember : -1;
        }
    }
}

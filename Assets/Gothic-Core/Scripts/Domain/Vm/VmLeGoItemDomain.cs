using System;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// LeGo's Itm_GetPtr(instance): a pointer to an item of that instance, to read its fields (name, texts, value).
    /// LeGo gives the helper NPC the item and returns _@(item) - our _@ has no engine item behind it, every caller got
    /// a pointer to nothing. Here it is a block of our memory laid out as the engine's oCItem, with the item's script
    /// fields copied in: C_Item and Ikarus' oCItem read the same offsets there (oCItem.magic is C_Item.magic),
    /// so both work. ZenKit refuses oCItem's fields on the game's own item object ("unbound member").
    /// One block per instance, refreshed on every call - LeGo's helper also has one item of each. Like the engine's item it
    /// knows its instance (oCItem.instanz, Hlp_GetInstanceID): The Chronicles Of Myrtana compare it with special items.
    /// Written fields stay in that block only, the game's items don't change.
    /// One per Gothic VM, owned by VmIkarusLeGoDomain.
    /// </summary>
    public class VmLeGoItemDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly VmCacheService _vmCacheService;

        private const string _itemClass = "C_ITEM";
        private const string _engineItemClass = "OCITEM";
        private const string _engineInstanceField = "OCITEM.INSTANZ";
        private const int _stringSize = 20;

        private DaedalusVm _vm;
        private VmVirtualMemory _memory;
        private readonly Dictionary<int, int> _itemAddresses = new();
        private readonly List<DaedalusSymbol> _itemFields = new();
        private int _blockSize;
        private DaedalusSymbol _instanceField;

        public VmLeGoItemDomain()
        {
            this.Inject();
        }

        public void Init(VmExternalGuard guard, VmVirtualMemory memory)
        {
            _vm = _gameStateService.GothicVm;
            _memory = memory;
            if (!_vm.HasSignature("ITM_GETPTR", typeof(int), typeof(int)) || !CollectItemFields())
                return;
            guard.OverrideFunction<int, int>("ITM_GETPTR", GetItemPointer);
        }

        public void Stop()
        {
            _itemAddresses.Clear();
            _itemFields.Clear();
            _instanceField = null;
        }

        private bool CollectItemFields()
        {
            var itemClass = _vm.GetSymbolByName(_itemClass);
            if (itemClass is not { Type: DaedalusDataType.Class })
                return false;

            var end = 0;
            for (var index = itemClass.Index + 1; index <= itemClass.Index + itemClass.Size; index++)
            {
                var field = _vm.GetSymbolByIndex(index);
                if (field is not { IsMember: true })
                    break;
                _itemFields.Add(field);
                var elementSize = field.Type == DaedalusDataType.String ? _stringSize : 4;
                end = Math.Max(end, (int)field.OffsetAsMember + elementSize * (int)field.Size);
            }

            var engineClass = _vm.GetSymbolByName(_engineItemClass);
            var engineSize = engineClass is { Type: DaedalusDataType.Class } ? (int)engineClass.ClassSize : 0;
            // Ikarus' oCItem holds C_Item at the same offsets: smaller means another layout, oCItem fields read wrong.
            if (engineSize > 0 && engineSize < end)
                Logger.LogWarning($"[LeGo] Itm_GetPtr: oCItem ({engineSize} bytes) is smaller than C_Item's fields " +
                                  $"({end} bytes) - oCItem fields may read the wrong values.", LogCat.ZenKit);
            _blockSize = Math.Max(end, engineSize);
            // Not inside the block: another layout, the field is left out.
            _instanceField = _vm.GetSymbolByName(_engineInstanceField);
            if (_instanceField is not { IsMember: true, Type: DaedalusDataType.Int } ||
                _instanceField.OffsetAsMember + 4 > _blockSize)
                _instanceField = null;
            return _itemFields.Count > 0;
        }

        private int GetItemPointer(int instance)
        {
            var item = _vmCacheService.TryGetItemData(instance);
            if (item == null)
            {
                Logger.LogWarningOnce($"LeGoItem.{instance}",
                    $"[LeGo] Itm_GetPtr({_vm.GetSymbolByIndex(instance)?.Name ?? $"#{instance}"}): no item instance " +
                    "- 0 (logged once).", LogCat.ZenKit);
                return 0;
            }

            if (!_itemAddresses.TryGetValue(instance, out var address))
            {
                _itemAddresses[instance] = address = _memory.Alloc(_blockSize);
                _memory.SetInstanceId(address, instance);
            }
            CopyFields(item, address);
            if (_instanceField != null)
                _memory.WriteInt(address + (int)_instanceField.OffsetAsMember, instance);
            return address;
        }

        private void CopyFields(ItemInstance item, int address)
        {
            foreach (var field in _itemFields)
            {
                try
                {
                    CopyField(field, item, address + (int)field.OffsetAsMember);
                }
                catch (Exception e)
                {
                    // The field stays 0 in the block, the others are copied.
                    Logger.LogWarningOnce($"LeGoItem.{field.Name}",
                        $"[LeGo] Itm_GetPtr: {field.Name} can't be read from the item ({e.Message}) - 0 (logged once).",
                        LogCat.ZenKit);
                }
            }
        }

        private void CopyField(DaedalusSymbol field, ItemInstance item, int offset)
        {
            for (ushort element = 0; element < field.Size; element++)
            {
                if (field.Type == DaedalusDataType.String)
                    _memory.WriteString(offset + element * _stringSize, field.GetString(element, item));
                else if (field.Type == DaedalusDataType.Float)
                    _memory.WriteInt(offset + element * 4,
                        BitConverter.SingleToInt32Bits(field.GetFloat(element, item)));
                else
                    _memory.WriteInt(offset + element * 4, field.GetInt(element, item));
            }
        }
    }
}

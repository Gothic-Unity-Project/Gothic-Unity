using System;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.UI;
using Gothic.Core.Services;
using Gothic.Core.Services.UI;
using Reflex.Attributes;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Vm
{
    /// <summary>
    /// LeGo's screen functions - views (ViewPtr_*), texts (Print_Ext) and item renders (Render_*) - in C#. LeGo makes
    /// the engine's zCView/zCViewText objects by machine code and the engine draws them; neither exists here. The
    /// calls are kept as ScriptScreenElements instead (ScriptScreenService), the platform draws them.
    /// What the scripts get back keeps working as in LeGo: a view or render entry is a block of our virtual memory of
    /// its class' size (scripts read its fields, e.g. RenderItem.itmPtr), a permanent text a handle of its own number
    /// range (Hlp_IsValidHandle knows it). Only the pointer API: LeGo's View_* handle functions go to these.
    /// Measuring: Print_GetScreenSize is a 1080p screen (ScriptScreenService), text widths come from the game's .fnt.
    /// One per Gothic VM, owned by VmIkarusLeGoDomain.
    /// </summary>
    public class VmLeGoScreenDomain
    {
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly ScriptScreenService _screenService;
        [Inject] private readonly FontService _fontService;

        // LeGo's handles are counted from 1 (PermMem); a text's handle here can't be one of them, nor an address of
        // our memory (all below 0x7000_0000, VmVirtualMemory) - views and texts share ScriptScreenService's ids.
        private const int _firstTextHandle = 0x7E00_0000;
        private const int _permanentTime = -1;
        private const int _centered = -1;

        private DaedalusVm _vm;
        private VmExternalGuard _guard;
        private VmVirtualMemory _memory;
        private int _nextTextHandle = _firstTextHandle;
        private int _isValidHandleIndex = -1;

        // Render entry -> its view (LeGo's RenderItem.view). Render_Remove deletes the view too, like LeGo.
        private readonly Dictionary<int, int> _renderViews = new();
        private readonly HashSet<string> _loggedFallbacks = new();

        public VmLeGoScreenDomain()
        {
            this.Inject();
        }

        public void Init(VmExternalGuard guard, VmVirtualMemory memory)
        {
            _vm = _gameStateService.GothicVm;
            _guard = guard;
            _memory = memory;
            _isValidHandleIndex = _vm.GetSymbolByName("HLP_ISVALIDHANDLE")?.Index ?? -1;

            SetupMeasureFunctions();
            SetupViewFunctions();
            SetupPrintFunctions();
            SetupRenderFunctions();
        }

        /// <summary>
        /// The scripts are replaced: their views and texts go with them.
        /// </summary>
        public void Stop()
        {
            _renderViews.Clear();
            _screenService.Clear();
        }

        private void SetupMeasureFunctions()
        {
            if (Fits("PRINT_GETSCREENSIZE", null))
                _guard.OverrideFunction("PRINT_GETSCREENSIZE", SetScreenSize);
            if (Fits("PRINT_TOVIRTUAL", typeof(int), typeof(int), typeof(int)))
                _guard.OverrideFunction<int, int, int>("PRINT_TOVIRTUAL", ScriptScreenService.ToVirtual);
            if (Fits("PRINT_TOPIXEL", typeof(int), typeof(int), typeof(int)))
                _guard.OverrideFunction<int, int, int>("PRINT_TOPIXEL", ScriptScreenService.ToPixel);
            if (Fits("PRINT_GETSTRINGWIDTH", typeof(int), typeof(string), typeof(string)))
                // Print_GetStringWidth(text, font) - FontService takes the font first.
                _guard.OverrideFunction<int, string, string>("PRINT_GETSTRINGWIDTH",
                    (text, font) => _fontService.GetTextWidth(font, text));
            if (Fits("PRINT_GETFONTHEIGHT", typeof(int), typeof(string)))
                _guard.OverrideFunction<int, string>("PRINT_GETFONTHEIGHT", _fontService.GetFontHeight);
            // The Chronicles Of Myrtana scale their panels by the HP bar's width (180 px at scale 1): no bar views
            // here, scale 1.
            if (Fits("BAR_GETINTERFACESCALING", typeof(int)))
                _guard.OverrideFunction("BAR_GETINTERFACESCALING", () => BitConverter.SingleToInt32Bits(1f));
        }

        private void SetupViewFunctions()
        {
            if (Fits("VIEWPTR_CREATE", typeof(int), typeof(int), typeof(int), typeof(int), typeof(int)))
                _guard.OverrideFunction<int, int, int, int, int>("VIEWPTR_CREATE",
                    (x1, y1, x2, y2) => CreateView(ScriptScreenElementKind.View, x1, y1, x2, y2, -1));
            if (Fits("VIEWPTR_SETTEXTURE", null, typeof(int), typeof(string)))
                _guard.OverrideFunction<int, string>("VIEWPTR_SETTEXTURE", (view, texture) =>
                {
                    if (_screenService.Contains(view))
                        _screenService.SetTexture(view, texture?.ToUpperInvariant());
                    else
                        RunLeGo("VIEWPTR_SETTEXTURE", view, texture);
                });
            OverrideViewFunction("VIEWPTR_OPEN", view => _screenService.SetOpen(view, true));
            OverrideViewFunction("VIEWPTR_CLOSE", view => _screenService.SetOpen(view, false));
            OverrideViewFunction("VIEWPTR_TOP", _screenService.BringToFront);
            OverrideViewFunction("VIEWPTR_DELETE", view =>
            {
                _screenService.Remove(view);
                _memory.Free(view);
            });
        }

        private void SetupPrintFunctions()
        {
            if (Fits("PRINT_EXT", typeof(int), typeof(int), typeof(int), typeof(string), typeof(string), typeof(int),
                    typeof(int)))
                _guard.OverrideFunction<int, int, int, string, string, int, int>("PRINT_EXT", PrintExt);
            if (Fits("PRINT_DELETETEXT", null, typeof(int)))
                _guard.OverrideFunction<int>("PRINT_DELETETEXT", handle =>
                {
                    if (IsTextHandle(handle))
                        _screenService.Remove(handle);
                    else
                        RunLeGo("PRINT_DELETETEXT", handle);
                });
            // A text handle is ours, every other one is LeGo's: its own function decides (a call by index runs the
            // script body, not this override).
            if (_isValidHandleIndex >= 0 && Fits("HLP_ISVALIDHANDLE", typeof(int), typeof(int)))
                _guard.OverrideFunction<int, int>("HLP_ISVALIDHANDLE", handle =>
                    IsTextHandle(handle) ? (_screenService.Contains(handle) ? 1 : 0)
                        : _vm.Call<int, int>(_isValidHandleIndex, handle));
        }

        private void SetupRenderFunctions()
        {
            if (Fits("RENDER_ADDITEMPRIO", typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int),
                    typeof(int)))
                _guard.OverrideFunction<int, int, int, int, int, int, int>("RENDER_ADDITEMPRIO",
                    (item, x1, y1, x2, y2, _) => AddRenderEntry(
                        CreateView(ScriptScreenElementKind.Item, x1, y1, x2, y2, item), item, false));
            if (Fits("RENDER_ADDVIEWPRIO", typeof(int), typeof(int), typeof(int)))
                _guard.OverrideFunction<int, int, int>("RENDER_ADDVIEWPRIO", (view, priority) =>
                    _screenService.Contains(view) ? AddRenderEntry(view, 0, true)
                        : RunLeGo("RENDER_ADDVIEWPRIO", view, priority));
            OverrideRenderFunction("RENDER_OPENVIEW", entry => SetRenderOpen(entry, true));
            OverrideRenderFunction("RENDER_CLOSEVIEW", entry => SetRenderOpen(entry, false));
            OverrideRenderFunction("RENDER_REMOVE", RemoveRenderEntry);
        }

        /// <summary>
        /// A function on a view: ours here, any other view (the engine's, one made by LeGo's View_* handles) goes to
        /// LeGo's own function, as before.
        /// </summary>
        private void OverrideViewFunction(string name, Action<int> onOurView)
        {
            if (!Fits(name, null, typeof(int)))
                return;
            _guard.OverrideFunction<int>(name, view =>
            {
                if (_screenService.Contains(view))
                    onOurView(view);
                else
                    RunLeGo(name, view);
            });
        }

        private void OverrideRenderFunction(string name, Action<int> onOurEntry)
        {
            if (!Fits(name, null, typeof(int)))
                return;
            _guard.OverrideFunction<int>(name, entry =>
            {
                if (_renderViews.ContainsKey(entry))
                    onOurEntry(entry);
                else
                    RunLeGo(name, entry);
            });
        }

        /// <summary>
        /// LeGo's Print_GetScreenSize reads the engine's viewport (0 here, scripts divided by it): our pixel screen.
        /// </summary>
        private void SetScreenSize()
        {
            var screen = _vm.GetSymbolByName("PRINT_SCREEN");
            if (screen is not { Type: DaedalusDataType.Int } || screen.Size < 2)
            {
                Logger.LogWarningOnce("LeGoScreen.PrintScreen",
                    "[LeGo] Print_GetScreenSize: no PRINT_SCREEN[2] in the scripts - screen size not set " +
                    "(logged once).",
                    LogCat.ZenKit);
                return;
            }
            screen.SetInt(ScriptScreenService.ScreenWidth, 0);
            screen.SetInt(ScriptScreenService.ScreenHeight, 1);
            var ratio = _vm.GetSymbolByName("PRINT_RATIO");
            if (ratio is { Type: DaedalusDataType.Int })
                ratio.SetInt(BitConverter.SingleToInt32Bits(
                    (float)ScriptScreenService.ScreenWidth / ScriptScreenService.ScreenHeight), 0);
        }

        private int CreateView(ScriptScreenElementKind kind, int x1, int y1, int x2, int y2, int item)
        {
            var view = AllocClass("ZCVIEW");
            _screenService.Add(new ScriptScreenElement
            {
                Id = view, Kind = kind, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, ItemInstance = item
            });
            return view;
        }

        /// <summary>
        /// Print_Ext(x, y, text, font, color, time), virtual positions, -1 centers. time -1: a text that stays until
        /// Print_DeleteText, its handle is returned. Else the text goes away after time ms (our PrintScreen), -1.
        /// </summary>
        private int PrintExt(int x, int y, string text, string font, int color, int time)
        {
            var width = ScriptScreenService.ToVirtual(_fontService.GetTextWidth(font, text), ScriptScreenService.AxisX);
            var height = ScriptScreenService.ToVirtual(_fontService.GetFontHeight(font), ScriptScreenService.AxisY);
            if (time != _permanentTime)
            {
                GlobalEventDispatcher.PrintScreen.Invoke(new PrintScreenMessage(text, ToPercent(x), ToPercent(y), font,
                    Math.Max(0, time) / 1000f));
                return _permanentTime;
            }

            if (x == _centered)
                x = (ScriptScreenService.VirtualSize - width) / 2;
            if (y == _centered)
                y = (ScriptScreenService.VirtualSize - height) / 2;
            var handle = _nextTextHandle++;
            _screenService.Add(new ScriptScreenElement
            {
                Id = handle, Kind = ScriptScreenElementKind.Text, X1 = x, Y1 = y, X2 = x + width, Y2 = y + height,
                Text = text ?? string.Empty, Font = font ?? string.Empty, Color = color, IsOpen = true
            });
            return handle;
        }

        private static int ToPercent(int virtualValue)
        {
            return virtualValue == _centered ? PrintScreenMessage.Centered
                : virtualValue * 100 / ScriptScreenService.VirtualSize;
        }

        private static bool IsTextHandle(int handle)
        {
            return handle >= _firstTextHandle;
        }

        /// <summary>
        /// A RenderItem in memory, filled like LeGo's (scripts read it: KM's Render_Top looks at itmPtr and view).
        /// A view in the render list is drawn at once, an item's view once Render_OpenView opens it.
        /// </summary>
        private int AddRenderEntry(int view, int item, bool isOpen)
        {
            var entry = AllocClass("RENDERITEM");
            WriteField(entry, "RENDERITEM.VIEW", view);
            WriteField(entry, "RENDERITEM.INST", item);
            WriteField(entry, "RENDERITEM.VIEW_OPEN", isOpen ? 1 : 0);
            // Not the item itself (no engine item here), but set: "this entry renders an item".
            WriteField(entry, "RENDERITEM.ITMPTR", item > 0 ? view : 0);
            _renderViews[entry] = view;
            _screenService.SetOpen(view, isOpen);
            return entry;
        }

        private void SetRenderOpen(int entry, bool isOpen)
        {
            var view = _renderViews[entry];
            WriteField(entry, "RENDERITEM.VIEW_OPEN", isOpen ? 1 : 0);
            _screenService.SetOpen(view, isOpen);
        }

        private void RemoveRenderEntry(int entry)
        {
            _renderViews.Remove(entry, out var view);
            _screenService.Remove(view);
            _memory.Free(view);
            _memory.Free(entry);
        }

        private int AllocClass(string className)
        {
            var symbol = _vm.GetSymbolByName(className);
            return _memory.Alloc(symbol is { Type: DaedalusDataType.Class } ? Math.Max(4, (int)symbol.ClassSize) : 4);
        }

        private void WriteField(int address, string field, int value)
        {
            var symbol = _vm.GetSymbolByName(field);
            if (symbol != null)
                _memory.WriteInt(address + (int)symbol.OffsetAsMember, value);
        }

        /// <summary>
        /// Not one of our views, texts or render entries: LeGo's own function runs (a call by index runs the script
        /// body, not the override) - for the engine's views it does nothing here, as before.
        /// </summary>
        private void RunLeGo(string name, int pointer)
        {
            LogLeGoRuns(name, pointer);
            _vm.Call(_vm.GetSymbolByName(name).Index, pointer);
        }

        private void RunLeGo(string name, int pointer, string text)
        {
            LogLeGoRuns(name, pointer);
            _vm.Call(_vm.GetSymbolByName(name).Index, pointer, text);
        }

        private int RunLeGo(string name, int pointer, int value)
        {
            LogLeGoRuns(name, pointer);
            return _vm.Call<int, int, int>(_vm.GetSymbolByName(name).Index, pointer, value);
        }

        private void LogLeGoRuns(string name, int pointer)
        {
            if (_loggedFallbacks.Add(name))
                Logger.Log($"[LeGo] {name}(0x{pointer:X}): not a view, text or render entry of ours - LeGo's own " +
                           "function runs (logged once per function).", LogCat.ZenKit);
        }

        private bool Fits(string name, Type returnType, params Type[] parameterTypes)
        {
            return _vm.HasSignature(name, returnType, parameterTypes);
        }
    }
}

using System.Collections.Generic;
using Gothic.Core.Models.UI;

namespace Gothic.Core.Services.UI
{
    /// <summary>
    /// What Ikarus/LeGo scripts draw on Gothic's screen with views, texts and item renders (VmLeGoScreenDomain fills
    /// it from the scripts' calls). The engine draws them over the game; the platform decides where they go (VR: a
    /// panel in front of the player, VRScriptScreen). Every change raises GlobalEventDispatcher.ScriptScreenChanged -
    /// a script builds a whole panel in one call, so a listener should redraw once per frame at most.
    /// Not saved: LeGo keeps these in its own PermMem file, which we don't load (VmIkarusLeGoDomain.OpenLeGoSave).
    /// </summary>
    public class ScriptScreenService
    {
        public const int VirtualSize = ScriptScreenElement.VirtualSize;

        /// <summary>
        /// The pixel screen the scripts measure in (Print_GetScreenSize, Print_ToVirtual, font sizes). There is no
        /// monitor in VR: a 1080p one, the resolution mods are made for.
        /// </summary>
        public const int ScreenWidth = 1920;
        public const int ScreenHeight = 1080;

        private readonly Dictionary<int, ScriptScreenElement> _elements = new();
        private int _nextOrder;

        public IReadOnlyCollection<ScriptScreenElement> Elements => _elements.Values;

        public void Add(ScriptScreenElement element)
        {
            element.Order = ++_nextOrder;
            _elements[element.Id] = element;
            GlobalEventDispatcher.ScriptScreenChanged.Invoke();
        }

        public bool TryGet(int id, out ScriptScreenElement element)
        {
            return _elements.TryGetValue(id, out element);
        }

        public bool Contains(int id)
        {
            return _elements.ContainsKey(id);
        }

        public void Remove(int id)
        {
            if (_elements.Remove(id))
                GlobalEventDispatcher.ScriptScreenChanged.Invoke();
        }

        public void SetOpen(int id, bool isOpen)
        {
            if (!_elements.TryGetValue(id, out var element) || element.IsOpen == isOpen)
                return;
            element.IsOpen = isOpen;
            GlobalEventDispatcher.ScriptScreenChanged.Invoke();
        }

        public void SetTexture(int id, string texture)
        {
            if (!_elements.TryGetValue(id, out var element))
                return;
            element.Texture = texture ?? string.Empty;
            GlobalEventDispatcher.ScriptScreenChanged.Invoke();
        }

        /// <summary>
        /// Draws it over everything drawn so far (zCView::Top).
        /// </summary>
        public void BringToFront(int id)
        {
            if (!_elements.TryGetValue(id, out var element))
                return;
            element.Order = ++_nextOrder;
            GlobalEventDispatcher.ScriptScreenChanged.Invoke();
        }

        /// <summary>
        /// The scripts are replaced (another game, a save): nothing of theirs stays on the screen.
        /// </summary>
        public void Clear()
        {
            if (_elements.Count == 0)
                return;
            _elements.Clear();
            GlobalEventDispatcher.ScriptScreenChanged.Invoke();
        }

        /// <summary>
        /// LeGo's PS_X (0) / PS_Y (1): which axis a conversion is for.
        /// </summary>
        public const int AxisX = 0;
        public const int AxisY = 1;

        /// <summary>
        /// Pixels of the script screen to Gothic's virtual screen (LeGo's Print_ToVirtual, rounded like it).
        /// </summary>
        public static int ToVirtual(int pixels, int axis)
        {
            return (int)System.Math.Round((double)pixels * VirtualSize / GetScreenSize(axis));
        }

        /// <summary>
        /// Gothic's virtual screen to pixels of the script screen (LeGo's Print_ToPixel, rounded like it).
        /// </summary>
        public static int ToPixel(int virtualValue, int axis)
        {
            return (int)System.Math.Round((double)virtualValue * GetScreenSize(axis) / VirtualSize);
        }

        public static int ToPixelX(int virtualX)
        {
            return ToPixel(virtualX, AxisX);
        }

        public static int ToPixelY(int virtualY)
        {
            return ToPixel(virtualY, AxisY);
        }

        private static int GetScreenSize(int axis)
        {
            return axis == AxisX ? ScreenWidth : ScreenHeight;
        }
    }
}

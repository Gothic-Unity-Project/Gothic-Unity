namespace Gothic.Core.Models.UI
{
    /// <summary>
    /// One thing Ikarus/LeGo scripts draw on Gothic's screen: a view, a text line or an item render. Positions are
    /// Gothic's virtual screen (0..8192 on both axes, top left is 0/0), like the engine's zCView.
    /// Kept by ScriptScreenService, drawn by the platform (VR: VRScriptScreen).
    /// </summary>
    public class ScriptScreenElement
    {
        /// <summary>
        /// Gothic's virtual screen size on both axes (PS_VMax).
        /// </summary>
        public const int VirtualSize = 8192;

        /// <summary>
        /// The script's number for it: the view's or render entry's pointer, or the text's handle.
        /// </summary>
        public int Id;

        public ScriptScreenElementKind Kind;

        public int X1;
        public int Y1;
        public int X2;
        public int Y2;

        /// <summary>
        /// The view's texture (e.g. DLG_CHOICE.TGA), empty for none.
        /// </summary>
        public string Texture = string.Empty;

        public string Text = string.Empty;
        public string Font = string.Empty;

        /// <summary>
        /// Gothic's zColor as the scripts build it (LeGo's RGBA): alpha << 24 | red << 16 | green << 8 | blue.
        /// </summary>
        public int Color = -1;

        /// <summary>
        /// The item instance's symbol index (Kind.Item).
        /// </summary>
        public int ItemInstance = -1;

        /// <summary>
        /// Shown on the screen: a text from its creation, a view once opened or put into the render list.
        /// </summary>
        public bool IsOpen;

        /// <summary>
        /// Drawing order: higher is drawn over lower.
        /// </summary>
        public int Order;

        /// <summary>
        /// A view over the whole screen: a screen tint (The Chronicles Of Myrtana's fade to black is one). The
        /// platform fades its own view for that (GlobalEventDispatcher.ScriptFadeChanged), it isn't a panel.
        /// </summary>
        public bool IsScreenTint => Kind == ScriptScreenElementKind.View && X1 <= 0 && Y1 <= 0 &&
                                    X2 >= VirtualSize && Y2 >= VirtualSize;
    }
}

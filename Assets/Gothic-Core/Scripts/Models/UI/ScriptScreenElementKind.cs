namespace Gothic.Core.Models.UI
{
    /// <summary>
    /// What a <see cref="ScriptScreenElement"/> draws.
    /// </summary>
    public enum ScriptScreenElementKind
    {
        /// <summary>
        /// A zCView: a rectangle with a texture (LeGo's ViewPtr_*).
        /// </summary>
        View,

        /// <summary>
        /// A zCViewText: one line of text (LeGo's Print_Ext).
        /// </summary>
        Text,

        /// <summary>
        /// A view an item is rendered into (LeGo's Render_AddItem).
        /// </summary>
        Item
    }
}

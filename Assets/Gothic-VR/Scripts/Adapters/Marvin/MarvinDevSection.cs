using UnityEngine;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// One page of the Dev tab (switches, spawn, weapons, stats), built at runtime into its RectTransform. Shown by
    /// MarvinDevTabHandler through the section buttons.
    /// </summary>
    public abstract class MarvinDevSection
    {
        // Layout inside a section (750 x 350, center origin): a row of buttons, the list, a status line, each a
        // MarvinUiFactory.Gap apart. The section buttons sit above, at y 175..225.
        protected const float Width = 750;
        protected const float TopRowHeight = 40;
        protected const float TopRowY = 175 - MarvinUiFactory.Gap - TopRowHeight / 2;
        protected const float StatusHeight = 25;
        protected const float StatusY = -175 + StatusHeight / 2;
        protected const float ListTop = TopRowY - TopRowHeight / 2 - MarvinUiFactory.Gap;
        protected const float ListBottom = StatusY + StatusHeight / 2 + MarvinUiFactory.Gap / 2;
        protected const float ListHeight = ListTop - ListBottom;
        protected const float ListY = (ListTop + ListBottom) / 2;
        protected const int ListRows = 4;

        public readonly RectTransform Root;
        public abstract string Title { get; }

        protected MarvinDevSection(RectTransform root)
        {
            Root = root;
        }

        public virtual void OnShown()
        {
        }

        /// <summary>
        /// Every frame while shown.
        /// </summary>
        public virtual void Tick()
        {
        }
    }
}

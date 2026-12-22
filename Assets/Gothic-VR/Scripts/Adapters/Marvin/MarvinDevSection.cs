using UnityEngine;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// One page of the Dev tab (switches, spawn, weapons, stats), built at runtime into its RectTransform. Shown by
    /// MarvinDevTabHandler through the section buttons.
    /// </summary>
    public abstract class MarvinDevSection
    {
        // Layout inside a section (750 x 350, center origin): a row of buttons, the list, a status line.
        protected const float TopRowY = 150;
        protected const float TopRowHeight = 40;
        protected const float ListY = -10;
        protected const float ListHeight = 270;
        protected const float StatusY = -162;
        protected const float StatusHeight = 25;
        protected const float Width = 750;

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

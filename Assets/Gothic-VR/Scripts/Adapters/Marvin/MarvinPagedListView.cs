using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gothic.VR.Adapters.Marvin
{
    /// <summary>
    /// A long list (NPC instances, weapons) as a grid of buttons, one page at a time. A horizontal swipe with the laser
    /// pointer (trigger held, like dragging a slider) turns the page: to the left for the next one, to the right for
    /// the one before. The page follows the pointer and slides in. Added at runtime by the Dev tab (Init).
    /// </summary>
    public class MarvinPagedListView : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        // Share of the width a swipe needs to turn the page.
        private const float _swipeShare = 0.15f;
        // How far the first and last page follow the pointer beyond their end.
        private const float _rubberBand = 0.3f;
        // Higher is a faster slide in, per second.
        private const float _slideSharpness = 14f;

        private readonly List<Button> _cells = new();
        private IReadOnlyList<(string Label, Action OnClick)> _entries = Array.Empty<(string, Action)>();

        private RectTransform _rect;
        private RectTransform _page;
        private int _pageIndex;
        private bool _isDragging;
        private float _dragStartX;
        private float _offset;

        public int PageIndex => _pageIndex;
        public int PageCount =>
            _cells.Count == 0 ? 1 : Mathf.Max(1, (_entries.Count + _cells.Count - 1) / _cells.Count);
        public int EntryCount => _entries.Count;

        public event Action PageChanged;

        /// <summary>
        /// columns x rows buttons, filling the RectTransform this sits on.
        /// </summary>
        public void Init(MarvinUiFactory factory, int columns, int rows, float spacing)
        {
            _rect = (RectTransform)transform;
            // Transparent, so a swipe that starts between the buttons counts too.
            gameObject.AddComponent<Image>().color = Color.clear;
            // The page sliding in stays inside the panel.
            gameObject.AddComponent<RectMask2D>();

            var size = _rect.rect.size;
            _page = factory.CreateArea(_rect, "Page", Vector2.zero, size);
            var cellSize = new Vector2((size.x - spacing * (columns - 1)) / columns,
                (size.y - spacing * (rows - 1)) / rows);
            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var index = _cells.Count;
                    var position = new Vector2(
                        -size.x / 2 + cellSize.x / 2 + column * (cellSize.x + spacing),
                        size.y / 2 - cellSize.y / 2 - row * (cellSize.y + spacing));
                    _cells.Add(factory.CreateButton(_page, string.Empty, position, cellSize,
                        () => OnCellClicked(index)));
                }
            }
            Refill();
        }

        /// <summary>
        /// New entries, from the first page (a new filter) or on the same page if it still exists.
        /// </summary>
        public void SetEntries(IReadOnlyList<(string Label, Action OnClick)> entries, bool isPageKept = false)
        {
            _entries = entries ?? Array.Empty<(string, Action)>();
            _pageIndex = isPageKept ? Mathf.Min(_pageIndex, PageCount - 1) : 0;
            _offset = 0;
            Refill();
            PageChanged?.Invoke();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!TryGetLocalX(eventData, out var x))
                return;
            _isDragging = true;
            _dragStartX = x - _offset;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isDragging || !TryGetLocalX(eventData, out var x))
                return;

            var offset = x - _dragStartX;
            var isBeyondEnd = (offset > 0 && _pageIndex == 0) || (offset < 0 && _pageIndex >= PageCount - 1);
            SetOffset(isBeyondEnd ? offset * _rubberBand : offset);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_isDragging)
                return;
            _isDragging = false;

            var threshold = _rect.rect.width * _swipeShare;
            if (_offset < -threshold && _pageIndex < PageCount - 1)
                Turn(1);
            else if (_offset > threshold && _pageIndex > 0)
                Turn(-1);
        }

        private void Update()
        {
            if (_isDragging || Mathf.Approximately(_offset, 0))
                return;

            var offset = Mathf.Lerp(_offset, 0, 1 - Mathf.Exp(-_slideSharpness * Time.unscaledDeltaTime));
            SetOffset(Mathf.Abs(offset) < 0.5f ? 0 : offset);
        }

        private void OnDisable()
        {
            _isDragging = false;
            SetOffset(0);
        }

        /// <summary>
        /// The next page comes in from the side the swipe went to.
        /// </summary>
        private void Turn(int direction)
        {
            _pageIndex += direction;
            Refill();
            SetOffset(_offset + direction * _rect.rect.width);
            PageChanged?.Invoke();
        }

        private void Refill()
        {
            for (var i = 0; i < _cells.Count; i++)
            {
                var entryIndex = _pageIndex * _cells.Count + i;
                var hasEntry = entryIndex < _entries.Count;
                _cells[i].gameObject.SetActive(hasEntry);
                if (hasEntry)
                    MarvinUiFactory.SetLabel(_cells[i], _entries[entryIndex].Label);
            }
        }

        private void OnCellClicked(int cellIndex)
        {
            var entryIndex = _pageIndex * _cells.Count + cellIndex;
            if (entryIndex < _entries.Count)
                _entries[entryIndex].OnClick?.Invoke();
        }

        private void SetOffset(float offset)
        {
            _offset = offset;
            if (_page != null)
                _page.anchoredPosition = new Vector2(offset, 0);
        }

        /// <summary>
        /// Where the pointer is on the list, horizontally. The laser's hit point on the canvas; the screen point
        /// (mouse) when it has none.
        /// </summary>
        private bool TryGetLocalX(PointerEventData eventData, out float x)
        {
            var hit = eventData.pointerCurrentRaycast;
            if (hit.isValid && hit.worldPosition != Vector3.zero)
            {
                x = _rect.InverseTransformPoint(hit.worldPosition).x;
                return true;
            }

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, eventData.position,
                    eventData.pressEventCamera, out var local))
            {
                x = local.x;
                return true;
            }

            x = 0;
            return false;
        }
    }
}

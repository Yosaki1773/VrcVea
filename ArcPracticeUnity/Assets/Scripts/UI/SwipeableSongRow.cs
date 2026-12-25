using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ArcPractice.UI
{
    /// <summary>
    /// Smooth right-swipe action drawer controller for Song Select rows:
    /// - Dragging a song strip to the right smoothly slides the foreground card open to reveal
    ///   hidden Pin (置顶) and Delete (删除) crystal action buttons on the left.
    /// - Vertical drags are transparently forwarded to the parent ScrollRect so list scrolling
    ///   remains buttery smooth on touch (iPadOS) and mouse.
    /// - Only one row stays open at a time; tapping an open card closes it cleanly.
    /// </summary>
    public sealed class SwipeableSongRow : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        private static SwipeableSongRow _currentlyOpenRow;

        private RectTransform _foreground;
        private ScrollRect _parentScroll;
        private float _revealWidth = 196f;

        private bool _draggingHorizontal;
        private bool _routingToParentScroll;
        private float _dragStartOffsetX;
        private Vector2 _dragStartPointerPos;
        private float _currentOffsetX;
        private float _targetOffsetX;

        public bool IsOpen => _targetOffsetX > _revealWidth * 0.5f;
        public float CurrentOffsetX => _currentOffsetX;

        public void Configure(RectTransform foregroundCard, float revealWidth = 196f)
        {
            _foreground = foregroundCard;
            _revealWidth = Mathf.Max(60f, revealWidth);
            _parentScroll = GetComponentInParent<ScrollRect>();
            SetOffsetImmediate(0f);
        }

        public static void CloseAnyOpenRow()
        {
            if (_currentlyOpenRow != null)
            {
                _currentlyOpenRow.SetOpen(false);
                _currentlyOpenRow = null;
            }
        }

        public void SetOpen(bool open, bool immediate = false)
        {
            if (open)
            {
                if (_currentlyOpenRow != null && _currentlyOpenRow != this)
                    _currentlyOpenRow.SetOpen(false);
                _currentlyOpenRow = this;
                _targetOffsetX = _revealWidth;
            }
            else
            {
                if (_currentlyOpenRow == this)
                    _currentlyOpenRow = null;
                _targetOffsetX = 0f;
            }

            if (immediate)
                SetOffsetImmediate(_targetOffsetX);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_foreground == null) return;
            if (_parentScroll == null) _parentScroll = GetComponentInParent<ScrollRect>();

            Vector2 delta = eventData.delta;
            bool isVertical = Mathf.Abs(delta.y) > Mathf.Abs(delta.x) * 1.05f;

            if (isVertical && _parentScroll != null)
            {
                _routingToParentScroll = true;
                _draggingHorizontal = false;
                _parentScroll.OnBeginDrag(eventData);
                return;
            }

            _routingToParentScroll = false;
            _draggingHorizontal = true;
            _dragStartOffsetX = _currentOffsetX;
            _dragStartPointerPos = eventData.position;

            if (_currentlyOpenRow != null && _currentlyOpenRow != this)
                _currentlyOpenRow.SetOpen(false);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_routingToParentScroll)
            {
                _parentScroll?.OnDrag(eventData);
                return;
            }
            if (!_draggingHorizontal || _foreground == null) return;

            float scale = GetCanvasScaleFactor();
            float dx = (eventData.position.x - _dragStartPointerPos.x) / Mathf.Max(0.01f, scale);
            float raw = _dragStartOffsetX + dx;

            // Clamp left at 0; allow gentle rubber-band past revealWidth
            if (raw < 0f)
                raw = 0f;
            else if (raw > _revealWidth)
                raw = _revealWidth + (raw - _revealWidth) * 0.25f;

            SetOffsetImmediate(raw);
            _targetOffsetX = raw;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (_routingToParentScroll)
            {
                _parentScroll?.OnEndDrag(eventData);
                _routingToParentScroll = false;
                return;
            }
            if (!_draggingHorizontal) return;
            _draggingHorizontal = false;

            float threshold = _revealWidth * 0.36f;
            bool fastRightSwipe = eventData.delta.x > 10f && _currentOffsetX > 24f;
            bool fastLeftSwipe = eventData.delta.x < -10f;

            if (fastLeftSwipe)
                SetOpen(false);
            else if (fastRightSwipe || _currentOffsetX >= threshold)
                SetOpen(true);
            else
                SetOpen(false);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_draggingHorizontal || _routingToParentScroll) return;
            if (IsOpen)
                SetOpen(false);
        }

        private void Update()
        {
            if (_foreground == null || _draggingHorizontal) return;
            if (Mathf.Abs(_currentOffsetX - _targetOffsetX) <= 0.25f)
            {
                if (_currentOffsetX != _targetOffsetX)
                    SetOffsetImmediate(_targetOffsetX);
                return;
            }

            float next = Mathf.Lerp(_currentOffsetX, _targetOffsetX, 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime));
            SetOffsetImmediate(next);
        }

        private void SetOffsetImmediate(float x)
        {
            _currentOffsetX = x;
            if (_foreground != null)
                _foreground.anchoredPosition = new Vector2(x, 0f);
        }

        private float GetCanvasScaleFactor()
        {
            var canvas = GetComponentInParent<Canvas>();
            return canvas != null ? canvas.scaleFactor : 1f;
        }

        private void OnDisable()
        {
            if (_currentlyOpenRow == this)
                _currentlyOpenRow = null;
        }
    }
}

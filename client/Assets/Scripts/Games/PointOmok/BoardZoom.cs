using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Boardgame.Games.PointOmok
{
    /// <summary>
    /// 판의 확대와 이동, 누르기를 처리한다 (docs/games/point-omok.md 5장). 판이 보이는 영역(RectMask2D)에 붙인다.
    /// 두 손가락으로 벌리거나 오므리면 확대/축소, 한 손가락으로 끌면 이동, 움직이지 않고 떼면 누르기다.
    /// 마우스에서는 휠로 확대/축소한다.
    /// </summary>
    public sealed class BoardZoom : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IInitializePotentialDragHandler, IDragHandler, IScrollHandler
    {
        private const float MinScale = 1f;
        private const float MaxScale = 2.5f;
        private const float ButtonStep = 1.6f; // 버튼 두 번이면 최대로 확대된다
        private const float WheelStep = 1.15f;
        private const float TapMoveInches = 0.06f; // 이보다 많이 움직이면 누르기가 아니라 끌기로 본다
        private const float MinTapMovePixels = 10f;

        // 지금 닿아 있는 손가락(마우스 왼쪽 버튼 포함)
        private struct Finger
        {
            public int Id;
            public Vector2 Position; // 화면 좌표
        }

        [SerializeField] private RectTransform content; // 확대하고 옮길 판. 이 오브젝트의 자식이고 크기가 같으며 가운데 기준
        [SerializeField] private Button zoomInButton;
        [SerializeField] private Button zoomOutButton;

        private readonly List<Finger> fingers = new List<Finger>();
        private RectTransform viewport;
        private Vector2 pressPosition; // 누르기 시작한 화면 좌표
        private bool canTap;           // 이번 조작이 아직 누르기일 수 있는지
        private float scale = MinScale;

        /// <summary>판을 눌렀을 때 불린다 (판 위의 위치. 판 가운데가 (0, 0)이고 확대는 반영하지 않는다).</summary>
        public event Action<Vector2> Tapped;

        private void Awake()
        {
            viewport = (RectTransform)transform;
            if (content == null || zoomInButton == null || zoomOutButton == null)
            {
                Debug.LogError("[PointOmok] BoardZoom의 Content, Zoom In Button, Zoom Out Button을 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            Apply(MinScale, Vector2.zero);
        }

        private void OnEnable()
        {
            zoomInButton.onClick.AddListener(OnZoomInClicked);
            zoomOutButton.onClick.AddListener(OnZoomOutClicked);
        }

        private void OnDisable()
        {
            zoomInButton.onClick.RemoveListener(OnZoomInClicked);
            zoomOutButton.onClick.RemoveListener(OnZoomOutClicked);
            fingers.Clear();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                fingers.Clear(); // 앱이 가려진 사이에 뗀 손가락은 알림이 오지 않을 수 있다
            }
        }

        /// <summary>확대한 상태에서 points(판 위의 위치) 중 보이지 않는 것이 있으면 모두 보이도록 판을 옮긴다.</summary>
        public void Reveal(IReadOnlyList<Vector2> points)
        {
            if (points.Count == 0)
            {
                return;
            }
            Vector2 half = viewport.rect.size / 2f;
            Vector2 center = Vector2.zero;
            bool allVisible = true;
            foreach (Vector2 point in points)
            {
                Vector2 shown = content.anchoredPosition + point * scale;
                allVisible &= Mathf.Abs(shown.x) < half.x && Mathf.Abs(shown.y) < half.y;
                center += point / points.Count;
            }
            if (!allVisible)
            {
                Apply(scale, -center * scale);
            }
        }

        // ---- 터치와 마우스 ----

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || IndexOf(eventData.pointerId) >= 0)
            {
                return;
            }
            fingers.Add(new Finger { Id = eventData.pointerId, Position = eventData.position });
            canTap = fingers.Count == 1; // 두 번째 손가락이 닿으면 확대 조작이므로 누르기가 아니다
            pressPosition = eventData.position;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            int index = IndexOf(eventData.pointerId);
            if (eventData.button != PointerEventData.InputButton.Left || index < 0)
            {
                return;
            }
            fingers.RemoveAt(index);
            if (canTap && IsTapDistance(eventData.position)
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(content, pressPosition, eventData.pressEventCamera, out Vector2 point))
            {
                Tapped?.Invoke(point);
            }
            canTap = false;
        }

        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            eventData.useDragThreshold = false; // 얼마나 움직여야 끌기인지는 여기서 직접 정한다
        }

        public void OnDrag(PointerEventData eventData)
        {
            int index = IndexOf(eventData.pointerId);
            if (index < 0)
            {
                return;
            }
            if (canTap && IsTapDistance(eventData.position))
            {
                return; // 아직 누르기일 수 있다
            }
            canTap = false;

            if (fingers.Count == 1)
            {
                Vector2 before = ToViewport(fingers[0].Position, eventData);
                MoveFinger(index, eventData.position);
                Apply(scale, content.anchoredPosition + ToViewport(fingers[0].Position, eventData) - before);
                return;
            }

            // 먼저 닿은 두 손가락의 가운데와 거리가 바뀐 만큼 옮기고 확대한다.
            Vector2 oldA = ToViewport(fingers[0].Position, eventData);
            Vector2 oldB = ToViewport(fingers[1].Position, eventData);
            MoveFinger(index, eventData.position);
            Vector2 newA = ToViewport(fingers[0].Position, eventData);
            Vector2 newB = ToViewport(fingers[1].Position, eventData);
            float oldDistance = Vector2.Distance(oldA, oldB);
            float ratio = oldDistance > 1f ? Vector2.Distance(newA, newB) / oldDistance : 1f;
            ZoomAt((oldA + oldB) / 2f, (newA + newB) / 2f, scale * ratio);
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (Mathf.Approximately(eventData.scrollDelta.y, 0f))
            {
                return;
            }
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, eventData.position, eventData.enterEventCamera, out Vector2 point);
            ZoomAt(point, point, eventData.scrollDelta.y > 0f ? scale * WheelStep : scale / WheelStep);
        }

        private void OnZoomInClicked()
        {
            ZoomAt(Vector2.zero, Vector2.zero, scale * ButtonStep);
        }

        private void OnZoomOutClicked()
        {
            ZoomAt(Vector2.zero, Vector2.zero, scale / ButtonStep);
        }

        // ---- 확대와 이동 ----

        // from에 보이던 판의 위치가 to에 오도록 확대한다. from, to는 보이는 영역의 가운데가 (0, 0)인 위치.
        private void ZoomAt(Vector2 from, Vector2 to, float newScale)
        {
            newScale = Mathf.Clamp(newScale, MinScale, MaxScale);
            Vector2 boardPoint = (from - content.anchoredPosition) / scale;
            Apply(newScale, to - boardPoint * newScale);
        }

        private void Apply(float newScale, Vector2 position)
        {
            scale = newScale;
            Vector2 limit = viewport.rect.size * ((scale - 1f) / 2f); // 판 밖이 보이지 않는 범위
            content.localScale = new Vector3(scale, scale, 1f);
            content.anchoredPosition = new Vector2(
                Mathf.Clamp(position.x, -limit.x, limit.x),
                Mathf.Clamp(position.y, -limit.y, limit.y));
            zoomInButton.interactable = scale < MaxScale - 0.001f;
            zoomOutButton.interactable = scale > MinScale + 0.001f;
        }

        // ---- 손가락 ----

        private bool IsTapDistance(Vector2 position)
        {
            float limit = Mathf.Max(MinTapMovePixels, Screen.dpi * TapMoveInches); // dpi를 모르면 0이다
            return Vector2.Distance(position, pressPosition) <= limit;
        }

        private Vector2 ToViewport(Vector2 screenPosition, PointerEventData eventData)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, screenPosition, eventData.pressEventCamera, out Vector2 point);
            return point;
        }

        private int IndexOf(int fingerId)
        {
            return fingers.FindIndex(finger => finger.Id == fingerId);
        }

        private void MoveFinger(int index, Vector2 position)
        {
            Finger finger = fingers[index];
            finger.Position = position;
            fingers[index] = finger;
        }
    }
}

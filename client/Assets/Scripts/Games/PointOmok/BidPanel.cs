using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Games.PointOmok
{
    /// <summary>
    /// 칸 3개에 포인트를 거는 입력 (docs/games/point-omok.md 2장, 6장).
    /// 칸마다 1포인트 이상, 합계는 가진 포인트까지만 걸 수 있게 버튼을 막는다. 보내는 일은 PointOmokScreen이 한다.
    /// </summary>
    public sealed class BidPanel : MonoBehaviour
    {
        private const int MinPoint = 1;

        [SerializeField] private Image[] numberBadges; // 왼쪽부터. 판의 칸과 같은 색으로 칠한다
        [SerializeField] private Button[] minusButtons;
        [SerializeField] private Button[] plusButtons;
        [SerializeField] private TMP_Text[] pointTexts;
        [SerializeField] private Button submitButton;

        private readonly int[] points = new int[CellPicker.PickCount];
        private int held;          // 이번 턴에 가진 포인트
        private bool interactable;

        /// <summary>제출 버튼을 눌렀을 때 불린다.</summary>
        public event Action Submitted;

        /// <summary>건 포인트가 바뀌었을 때 불린다. 새로 걸기 시작할 때도 불린다.</summary>
        public event Action PointsChanged;

        /// <summary>칸마다 건 포인트. 왼쪽부터.</summary>
        public IReadOnlyList<int> Points => points;

        /// <summary>가진 포인트에서 건 포인트를 뺀 값.</summary>
        public int Remaining => held - points.Sum();

        private void Awake()
        {
            if (submitButton == null || !IsConnected(numberBadges)
                || !IsConnected(minusButtons) || !IsConnected(plusButtons) || !IsConnected(pointTexts))
            {
                Debug.LogError("[PointOmok] BidPanel의 Submit Button과 Number Badges, Minus Buttons, Plus Buttons, Point Texts 3개씩을 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            for (int i = 0; i < points.Length; i++)
            {
                int index = i; // 반복 변수를 그대로 쓰면 모든 버튼이 마지막 값을 쓴다
                minusButtons[i].onClick.AddListener(() => Change(index, -1));
                plusButtons[i].onClick.AddListener(() => Change(index, 1));
            }
            submitButton.onClick.AddListener(() => Submitted?.Invoke());
        }

        /// <summary>칸 표시를 판의 포인트를 걸 칸과 같은 모양과 색으로 바꾼다. colors는 왼쪽부터.</summary>
        public void SetBadges(Sprite sprite, IReadOnlyList<Color> colors)
        {
            for (int i = 0; i < numberBadges.Length; i++)
            {
                numberBadges[i].sprite = sprite;
                numberBadges[i].color = colors[i];
            }
        }

        /// <summary>새로 걸기 시작한다. 세 칸 모두 1포인트에서 시작한다.</summary>
        public void Begin(int heldPoints)
        {
            held = heldPoints;
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = MinPoint;
            }
            SetInteractable(true);
            PointsChanged?.Invoke();
        }

        public void SetInteractable(bool value)
        {
            interactable = value;
            Refresh();
        }

        private void Change(int index, int amount)
        {
            points[index] += amount;
            Refresh();
            PointsChanged?.Invoke();
        }

        private void Refresh()
        {
            for (int i = 0; i < points.Length; i++)
            {
                pointTexts[i].text = points[i].ToString();
                minusButtons[i].interactable = interactable && points[i] > MinPoint;
                plusButtons[i].interactable = interactable && Remaining > 0;
            }
            submitButton.interactable = interactable;
        }

        private static bool IsConnected<T>(T[] items) where T : UnityEngine.Object
        {
            return items != null && items.Length == CellPicker.PickCount && items.All(item => item != null);
        }
    }
}

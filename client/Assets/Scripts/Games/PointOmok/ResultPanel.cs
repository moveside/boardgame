using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Games.PointOmok
{
    /// <summary>
    /// 게임 결과. 오목이 된 줄을 볼 수 있도록 판을 가리지 않고 판 아래에 보여 준다.
    /// </summary>
    public sealed class ResultPanel : MonoBehaviour
    {
        [SerializeField] private TMP_Text titleText;  // 승리, 패배, 무승부
        [SerializeField] private TMP_Text reasonText;
        [SerializeField] private Button confirmButton;

        /// <summary>확인 버튼을 눌렀을 때 불린다.</summary>
        public event Action Confirmed;

        private void Awake()
        {
            if (titleText == null || reasonText == null || confirmButton == null)
            {
                Debug.LogError("[PointOmok] ResultPanel의 Title Text, Reason Text, Confirm Button을 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            confirmButton.onClick.AddListener(() => Confirmed?.Invoke());
        }

        public void SetResult(string title, string reason)
        {
            titleText.text = title;
            reasonText.text = reason;
        }
    }
}

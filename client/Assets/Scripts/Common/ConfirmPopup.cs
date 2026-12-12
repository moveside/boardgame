using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Common
{
    /// <summary>
    /// 되돌릴 수 없는 일을 하기 전에 한 번 더 묻는 창. 화면 전체를 덮어 뒤의 버튼이 눌리지 않게 한다.
    /// 버튼 글자는 씬에서 정한다.
    /// </summary>
    public sealed class ConfirmPopup : MonoBehaviour
    {
        [SerializeField] private TMP_Text messageText;
        [SerializeField] private Button confirmButton;
        [SerializeField] private Button cancelButton;

        private Action onConfirmed;

        private void Awake()
        {
            if (messageText == null || confirmButton == null || cancelButton == null)
            {
                Debug.LogError("[Common] ConfirmPopup의 Message Text, Confirm Button, Cancel Button을 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            confirmButton.onClick.AddListener(OnConfirmClicked);
            cancelButton.onClick.AddListener(Close);
        }

        /// <summary>창을 연다. 확인을 누르면 창을 닫고 onConfirm을 부른다. 취소하면 닫기만 한다.</summary>
        public void Open(string message, Action onConfirm)
        {
            onConfirmed = onConfirm;
            messageText.text = message;
            gameObject.SetActive(true);
        }

        public void Close()
        {
            onConfirmed = null;
            gameObject.SetActive(false);
        }

        private void OnConfirmClicked()
        {
            Action action = onConfirmed;
            Close();
            action?.Invoke();
        }
    }
}

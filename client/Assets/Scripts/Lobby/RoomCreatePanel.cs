using System;
using System.Collections.Generic;
using Boardgame.Games;
using Boardgame.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Lobby
{
    /// <summary>
    /// 방 만들기 팝업 (docs/screens.md "로비" 방 만들기). 방 제목과 게임 종류를 입력받는다.
    /// 패킷은 직접 보내지 않는다. 만들기를 누르면 CreateRequested를 부르고, 결과는 LobbyScreen이 알려 준다.
    /// 이 컴포넌트를 팝업 루트에 붙인다. 루트를 켜고 끄는 것으로 팝업을 열고 닫는다.
    /// </summary>
    public sealed class RoomCreatePanel : MonoBehaviour
    {
        [SerializeField] private TMP_InputField titleInput;
        [SerializeField] private TMP_Dropdown gameDropdown;
        [SerializeField] private Button createButton;
        [SerializeField] private Button cancelButton;
        [SerializeField] private TMP_Text messageText;

        private bool busy; // RoomCreateRes를 기다리는 중

        /// <summary>만들기를 눌렀을 때 (앞뒤 공백을 지운 제목, 고른 게임 종류). 제목 규칙을 통과한 경우에만 불린다.</summary>
        public event Action<string, GameType> CreateRequested;

        private void Awake()
        {
            if (titleInput == null || gameDropdown == null || createButton == null || cancelButton == null || messageText == null)
            {
                Debug.LogError("[Lobby] RoomCreatePanel의 Title Input, Game Dropdown, Create Button, Cancel Button, Message Text를 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            titleInput.characterLimit = RoomTitleRule.MaxLength;
            titleInput.richText = false;

            var names = new List<string>();
            foreach (GameType type in GameCatalog.Selectable)
            {
                names.Add(GameCatalog.DisplayName(type));
            }
            gameDropdown.ClearOptions();
            gameDropdown.AddOptions(names);
        }

        // 팝업을 열 때마다 입력을 비운다.
        private void OnEnable()
        {
            titleInput.onValueChanged.AddListener(OnTitleChanged);
            titleInput.onSubmit.AddListener(OnTitleSubmitted);
            createButton.onClick.AddListener(OnCreateClicked);
            cancelButton.onClick.AddListener(OnCancelClicked);

            busy = false;
            titleInput.SetTextWithoutNotify("");
            gameDropdown.SetValueWithoutNotify(0);
            ShowGuide();
            RefreshInteractable();
        }

        private void OnDisable()
        {
            titleInput.onValueChanged.RemoveListener(OnTitleChanged);
            titleInput.onSubmit.RemoveListener(OnTitleSubmitted);
            createButton.onClick.RemoveListener(OnCreateClicked);
            cancelButton.onClick.RemoveListener(OnCancelClicked);
        }

        public void Open()
        {
            gameObject.SetActive(true);
        }

        public void Close()
        {
            gameObject.SetActive(false);
        }

        /// <summary>요청을 보내고 응답을 기다리는 동안 입력과 버튼을 막는다.</summary>
        public void SetBusy(bool value)
        {
            busy = value;
            RefreshInteractable();
        }

        public void ShowMessage(string text)
        {
            messageText.text = text;
        }

        private void OnTitleChanged(string _)
        {
            ShowGuide();
            RefreshInteractable();
        }

        private void OnTitleSubmitted(string _)
        {
            OnCreateClicked();
        }

        private void OnCreateClicked()
        {
            if (busy)
            {
                return;
            }
            string title = RoomTitleRule.Normalize(titleInput.text);
            if (RoomTitleRule.Check(title) != RoomTitleRule.Result.Ok)
            {
                return; // 버튼은 막혀 있지만 Enter로 들어올 수 있다
            }
            int index = gameDropdown.value;
            if (index < 0 || index >= GameCatalog.Selectable.Count)
            {
                return;
            }
            CreateRequested?.Invoke(title, GameCatalog.Selectable[index]);
        }

        private void OnCancelClicked()
        {
            if (!busy)
            {
                Close();
            }
        }

        private void RefreshInteractable()
        {
            titleInput.interactable = !busy;
            gameDropdown.interactable = !busy;
            cancelButton.interactable = !busy;
            createButton.interactable = !busy
                && RoomTitleRule.Check(RoomTitleRule.Normalize(titleInput.text)) == RoomTitleRule.Result.Ok;
        }

        // 입력 중인 제목에 맞는 안내 문구를 보여 준다.
        private void ShowGuide()
        {
            ShowMessage(GuideFor(RoomTitleRule.Normalize(titleInput.text)));
        }

        private static string GuideFor(string title)
        {
            if (title.Length == 0)
            {
                return $"방 제목을 입력해 주세요. ({RoomTitleRule.MinLength}~{RoomTitleRule.MaxLength}글자)";
            }
            switch (RoomTitleRule.Check(title))
            {
                case RoomTitleRule.Result.InvalidCharacter:
                    return "한글, 영문, 숫자, 공백, 키보드 특수문자만 쓸 수 있어요. (이모지 불가)";
                case RoomTitleRule.Result.TooLong:
                    return $"{RoomTitleRule.MaxLength}글자까지 쓸 수 있어요.";
                case RoomTitleRule.Result.TooShort:
                    return $"{RoomTitleRule.MinLength}글자 이상 입력해 주세요.";
                default:
                    return "";
            }
        }
    }
}

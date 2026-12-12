using System;
using Boardgame.Common;
using Boardgame.Network;
using Boardgame.Protocol;
using Boardgame.Room;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Login
{
    /// <summary>
    /// 닉네임 입력 화면 (docs/screens.md "닉네임 입력").
    /// 입장 버튼(또는 Enter)을 누르면 연결이 없을 때 먼저 접속하고 LoginReq를 보낸다.
    /// </summary>
    public sealed class LoginScreen : MonoBehaviour
    {
        private const float ResponseTimeoutSeconds = 5f;

        [SerializeField] private TMP_InputField nicknameInput;
        [SerializeField] private Button enterButton;
        [SerializeField] private TMP_Text messageText;

        private bool busy;            // 접속 중이거나 LoginRes를 기다리는 중
        private bool loggedIn;
        private bool waitingResponse;
        private bool timedOut;        // 응답이 없어 직접 연결을 끊었는지 (끊김 문구를 고르는 데 쓴다)
        private float responseDeadline;
        private string requestedNickname;

        private void Awake()
        {
            if (nicknameInput == null || enterButton == null || messageText == null)
            {
                Debug.LogError("[Login] LoginScreen의 Nickname Input, Enter Button, Message Text를 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            nicknameInput.characterLimit = NicknameRule.MaxWidth; // 폭 12면 글자는 많아야 12개
        }

        private void OnEnable()
        {
            nicknameInput.onValueChanged.AddListener(OnNicknameChanged);
            nicknameInput.onSubmit.AddListener(OnNicknameSubmitted);
            enterButton.onClick.AddListener(OnEnterClicked);

            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.SetHandler<LoginRes>(PacketId.LoginRes, OnLoginRes);
                network.Disconnected += OnDisconnected;
            }
            else
            {
                Debug.LogError("[Login] 씬에 NetworkManager가 없습니다.", this);
            }

            ShowGuide();
            string returnMessage = SceneFlow.TakeLoginMessage(); // 로비나 방에서 연결이 끊겨 돌아온 경우
            if (!string.IsNullOrEmpty(returnMessage))
            {
                ShowMessage(returnMessage);
            }
            RefreshInteractable();
        }

        private void OnDisable()
        {
            nicknameInput.onValueChanged.RemoveListener(OnNicknameChanged);
            nicknameInput.onSubmit.RemoveListener(OnNicknameSubmitted);
            enterButton.onClick.RemoveListener(OnEnterClicked);

            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.RemoveHandler(PacketId.LoginRes);
                network.Disconnected -= OnDisconnected;
            }
        }

        private void Update()
        {
            if (waitingResponse && Time.unscaledTime >= responseDeadline)
            {
                waitingResponse = false;
                timedOut = true;
                NetworkManager network = NetworkManager.Instance;
                if (network != null)
                {
                    network.Disconnect("LoginRes 응답 시간 초과"); // 문구는 OnDisconnected에서 보여 준다
                }
            }
        }

        private void OnNicknameChanged(string _)
        {
            ShowGuide();
            RefreshInteractable();
        }

        private void OnNicknameSubmitted(string _)
        {
            OnEnterClicked();
        }

        private async void OnEnterClicked()
        {
            if (busy || loggedIn)
            {
                return;
            }
            string nickname = nicknameInput.text;
            if (NicknameRule.Check(nickname) != NicknameRule.Result.Ok)
            {
                return; // 버튼은 막혀 있지만 Enter로 들어올 수 있다
            }
            NetworkManager network = NetworkManager.Instance;
            if (network == null)
            {
                ShowMessage("네트워크 설정에 문제가 있어요. (NetworkManager 없음)");
                return;
            }

            SetBusy(true);
            if (!network.IsConnected)
            {
                ShowMessage("서버에 접속하는 중...");
                try
                {
                    await network.ConnectAsync();
                }
                catch (Exception e)
                {
                    if (this == null)
                    {
                        return; // 기다리는 동안 화면이 없어졌다 (Play 종료 등)
                    }
                    Debug.LogWarning($"[Login] 서버 접속 실패: {e.Message}");
                    SetBusy(false);
                    ShowMessage("서버에 접속할 수 없어요. 잠시 후 다시 시도해 주세요.");
                    return;
                }
                if (this == null)
                {
                    return;
                }
            }

            requestedNickname = nickname;
            if (!network.Send(PacketId.LoginReq, new LoginReq { Nickname = nickname }))
            {
                SetBusy(false);
                ShowMessage("서버와 연결이 끊겼어요. 다시 시도해 주세요.");
                return;
            }
            waitingResponse = true;
            timedOut = false;
            responseDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            ShowMessage("입장하는 중...");
        }

        private void OnLoginRes(LoginRes res)
        {
            if (!waitingResponse)
            {
                return; // 기다리지 않던 응답은 무시한다
            }
            waitingResponse = false;
            SetBusy(false);

            switch (res.Result)
            {
                case ErrorCode.None:
                    loggedIn = true;
                    RefreshInteractable();
                    ShowMessage($"{requestedNickname} 님, 입장했어요!");
                    Debug.Log($"[Login] 로그인 성공: {requestedNickname}");
                    RoomSession.SetMyNickname(requestedNickname);
                    SceneFlow.GoToLobby();
                    break;
                case ErrorCode.NicknameDuplicate:
                    ShowMessage("이미 접속 중인 닉네임이에요. 다른 닉네임을 입력해 주세요.");
                    break;
                case ErrorCode.NicknameInvalid:
                    ShowMessage("사용할 수 없는 닉네임이에요.");
                    break;
                case ErrorCode.AlreadyLoggedIn: // 입장한 뒤에는 버튼을 막으므로 보통 오지 않는다
                    ShowMessage("이미 입장한 상태예요.");
                    break;
                default:
                    ShowMessage($"입장하지 못했어요. (오류: {res.Result})");
                    break;
            }
        }

        private void OnDisconnected(string reason)
        {
            bool wasTimedOut = timedOut;
            waitingResponse = false;
            timedOut = false;
            loggedIn = false;
            SetBusy(false);
            ShowMessage(wasTimedOut
                ? "서버 응답이 없어요. 잠시 후 다시 시도해 주세요."
                : "서버와 연결이 끊겼어요. 다시 시도해 주세요.");
        }

        private void SetBusy(bool value)
        {
            busy = value;
            RefreshInteractable();
        }

        private void RefreshInteractable()
        {
            bool editable = !busy && !loggedIn;
            nicknameInput.interactable = editable;
            enterButton.interactable = editable && NicknameRule.Check(nicknameInput.text) == NicknameRule.Result.Ok;
        }

        // 입력 중인 닉네임에 맞는 안내 문구를 보여 준다.
        private void ShowGuide()
        {
            ShowMessage(GuideFor(nicknameInput.text));
        }

        private static string GuideFor(string nickname)
        {
            if (string.IsNullOrEmpty(nickname))
            {
                return "닉네임을 입력해 주세요. (한글 6자, 영문·숫자 12자까지)";
            }
            switch (NicknameRule.Check(nickname))
            {
                case NicknameRule.Result.InvalidCharacter:
                    return "한글, 영문, 숫자만 쓸 수 있어요. (공백·특수문자 불가)";
                case NicknameRule.Result.TooWide:
                    return "너무 길어요. (한글은 2칸, 영문·숫자는 1칸으로 세서 12칸까지)";
                case NicknameRule.Result.TooShort:
                    return "2글자 이상 입력해 주세요.";
                default:
                    return "";
            }
        }

        private void ShowMessage(string text)
        {
            messageText.text = text;
        }
    }
}

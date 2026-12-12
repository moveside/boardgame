using Boardgame.Common;
using Boardgame.Games;
using Boardgame.Network;
using Boardgame.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Room
{
    /// <summary>
    /// 방 화면 (docs/screens.md "방"). 방 정보와 방에 있는 사람을 보여 주고 게임 시작과 방 나가기를 처리한다.
    /// 다른 사람이 들어오거나 나가면 알림(Ntf)을 받아 바로 반영한다. 방의 상태는 RoomSession에 있다.
    /// 게임 화면이 생기기 전까지는 게임이 시작되고 끝난 것을 문구로만 보여 준다.
    /// 방 채팅은 패킷이 생기면 추가한다.
    /// </summary>
    public sealed class RoomScreen : MonoBehaviour
    {
        private const float ResponseTimeoutSeconds = 5f;
        private const string DisconnectedMessage = "서버와 연결이 끊겼어요. 다시 입장해 주세요.";
        private const string TimedOutMessage = "서버 응답이 없어요. 잠시 후 다시 입장해 주세요.";
        private const string RoomClosedMessage = "방장이 나가서 방이 없어졌어요.";

        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text infoText;    // 방 번호, 게임, 방장, 인원, 참가자 (여러 줄)
        [SerializeField] private TMP_Text messageText; // 안내 문구
        [SerializeField] private Button startButton;   // 방장에게만 보인다
        [SerializeField] private Button leaveButton;

        private bool waitingStart; // GameStartRes를 기다리는 중
        private float startDeadline;
        private bool waitingLeave; // RoomLeaveRes를 기다리는 중
        private float leaveDeadline;
        private bool playing;      // 게임 중 (시작 알림을 받고 종료 알림을 받기 전)
        private bool timedOut;     // 응답이 없어 직접 연결을 끊었는지 (끊김 문구를 고르는 데 쓴다)

        private void Awake()
        {
            if (titleText == null || infoText == null || messageText == null || startButton == null || leaveButton == null)
            {
                Debug.LogError("[Room] RoomScreen의 Title Text, Info Text, Message Text, Start Button, Leave Button을 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            titleText.richText = false; // 방 제목에 < > 를 쓸 수 있으므로 태그로 해석하지 않는다
        }

        private void OnEnable()
        {
            startButton.onClick.AddListener(OnStartClicked);
            leaveButton.onClick.AddListener(OnLeaveClicked);

            NetworkManager network = NetworkManager.Instance;
            if (network == null)
            {
                Debug.Log("[Room] NetworkManager가 없어 Login 씬으로 이동합니다. (Room 씬에서 바로 Play한 경우)");
                SceneFlow.GoToLogin(null);
                return;
            }
            if (!network.IsConnected)
            {
                SceneFlow.GoToLogin(DisconnectedMessage); // 방으로 넘어오는 사이에 연결이 끊겼다
                return;
            }
            network.SetHandler<RoomLeaveRes>(PacketId.RoomLeaveRes, OnRoomLeaveRes);
            network.SetHandler<RoomJoinNtf>(PacketId.RoomJoinNtf, OnRoomJoinNtf);
            network.SetHandler<RoomLeaveNtf>(PacketId.RoomLeaveNtf, OnRoomLeaveNtf);
            network.SetHandler<RoomCloseNtf>(PacketId.RoomCloseNtf, OnRoomCloseNtf);
            network.SetHandler<GameStartRes>(PacketId.GameStartRes, OnGameStartRes);
            network.SetHandler<PointOmokStartNtf>(PacketId.PointOmokStartNtf, OnPointOmokStartNtf);
            network.SetHandler<PointOmokEndNtf>(PacketId.PointOmokEndNtf, OnPointOmokEndNtf);
            network.Disconnected += OnDisconnected;

            if (RoomSession.Room == null)
            {
                Debug.LogError("[Room] 방 정보가 없습니다. SceneFlow.GoToRoom으로 들어와야 합니다.", this);
            }
            Refresh();
        }

        private void OnDisable()
        {
            startButton.onClick.RemoveListener(OnStartClicked);
            leaveButton.onClick.RemoveListener(OnLeaveClicked);

            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.RemoveHandler(PacketId.RoomLeaveRes);
                network.RemoveHandler(PacketId.RoomJoinNtf);
                network.RemoveHandler(PacketId.RoomLeaveNtf);
                network.RemoveHandler(PacketId.RoomCloseNtf);
                network.RemoveHandler(PacketId.GameStartRes);
                network.RemoveHandler(PacketId.PointOmokStartNtf);
                network.RemoveHandler(PacketId.PointOmokEndNtf);
                network.Disconnected -= OnDisconnected;
            }
        }

        private void Update()
        {
            if (waitingStart && Time.unscaledTime >= startDeadline)
            {
                waitingStart = false;
                DisconnectByTimeout("GameStartRes");
            }
            if (waitingLeave && Time.unscaledTime >= leaveDeadline)
            {
                waitingLeave = false;
                DisconnectByTimeout("RoomLeaveRes");
            }
        }

        // ---- 게임 시작 ----

        private void OnStartClicked()
        {
            if (waitingStart || waitingLeave || playing)
            {
                return;
            }
            NetworkManager network = NetworkManager.Instance;
            if (network == null || !network.Send(PacketId.GameStartReq, new GameStartReq()))
            {
                return; // 연결이 끊겼으면 OnDisconnected에서 로그인 화면으로 돌아간다
            }
            waitingStart = true;
            startDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            messageText.text = "게임을 시작하는 중...";
            RefreshButtons();
        }

        private void OnGameStartRes(GameStartRes res)
        {
            if (!waitingStart)
            {
                return; // 기다리지 않던 응답은 무시한다
            }
            waitingStart = false;
            RefreshButtons();

            switch (res.Result)
            {
                case ErrorCode.None:
                    break; // 이어서 오는 게임별 시작 알림에서 처리한다 (방장이 아닌 사람과 같은 흐름)
                case ErrorCode.NotEnoughPlayers: // 시작을 누르는 사이에 상대가 나갔다
                    messageText.text = "상대가 나가서 시작하지 못했어요.";
                    break;
                default:
                    Debug.LogWarning($"[Room] 게임 시작 실패: {res.Result}");
                    messageText.text = $"게임을 시작하지 못했어요. (오류: {res.Result})";
                    break;
            }
        }

        private void OnPointOmokStartNtf(PointOmokStartNtf ntf)
        {
            Debug.Log($"[Room] 포인트오목 시작: 내 돌={ntf.MyStone}, 상대={ntf.OpponentNickname}");
            playing = true;
            Refresh();
        }

        private void OnPointOmokEndNtf(PointOmokEndNtf ntf)
        {
            Debug.Log($"[Room] 포인트오목 종료: 이긴 돌={ntf.Winner}, 이유={ntf.Reason}");
            playing = false;
            Refresh();
        }

        // ---- 방 나가기 ----

        private void OnLeaveClicked()
        {
            if (waitingLeave || waitingStart)
            {
                return;
            }
            NetworkManager network = NetworkManager.Instance;
            if (network == null || !network.Send(PacketId.RoomLeaveReq, new RoomLeaveReq()))
            {
                return; // 연결이 끊겼으면 OnDisconnected에서 로그인 화면으로 돌아간다
            }
            waitingLeave = true;
            leaveDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            RefreshButtons();
        }

        private void OnRoomLeaveRes(RoomLeaveRes res)
        {
            if (!waitingLeave)
            {
                return; // 기다리지 않던 응답은 무시한다
            }
            waitingLeave = false;

            // 방장과 거의 동시에 나가면 NOT_IN_ROOM이 올 수 있다. 이미 방에서 나온 것이므로 로비로 간다 (PROTOCOL.md 4장).
            if (res.Result == ErrorCode.None || res.Result == ErrorCode.NotInRoom)
            {
                SceneFlow.GoToLobby();
                return;
            }
            Debug.LogWarning($"[Room] 방 나가기 실패: {res.Result}");
            RefreshButtons();
            messageText.text = $"방에서 나가지 못했어요. (오류: {res.Result})";
        }

        // ---- 방 알림 ----

        private void OnRoomJoinNtf(RoomJoinNtf ntf)
        {
            RoomSession.AddMember(ntf.Nickname);
            Refresh();
        }

        private void OnRoomLeaveNtf(RoomLeaveNtf ntf)
        {
            RoomSession.RemoveMember(ntf.Nickname);
            Refresh();
        }

        private void OnRoomCloseNtf(RoomCloseNtf ntf)
        {
            SceneFlow.GoToLobby(RoomClosedMessage); // 서버에서는 이미 방에서 나온 상태라 RoomLeaveReq를 보내지 않는다
        }

        // ---- 공통 ----

        private void DisconnectByTimeout(string packetName)
        {
            timedOut = true;
            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.Disconnect($"{packetName} 응답 시간 초과"); // 화면 이동은 OnDisconnected에서 한다
            }
        }

        private void OnDisconnected(string reason)
        {
            SceneFlow.GoToLogin(timedOut ? TimedOutMessage : DisconnectedMessage);
        }

        private void Refresh()
        {
            RefreshButtons();

            RoomInfo room = RoomSession.Room;
            if (room == null)
            {
                titleText.text = "";
                infoText.text = "";
                messageText.text = "방 정보가 없어요.";
                return;
            }
            titleText.text = room.Title;
            infoText.text = $"방 번호: {room.RoomId}\n"
                + $"게임: {GameCatalog.DisplayName(room.GameType)}\n"
                + $"방장: {room.HostNickname}\n"
                + $"인원: {RoomSession.Members.Count}/{room.MaxPlayers}\n"
                + $"참가자: {string.Join(", ", RoomSession.Members)}";
            messageText.text = GuideMessage();
        }

        private string GuideMessage()
        {
            if (playing)
            {
                return "게임이 시작됐어요! 게임 화면은 준비 중이에요.";
            }
            if (!RoomSession.IsFull)
            {
                return "다른 사람이 들어오기를 기다리는 중이에요.";
            }
            return RoomSession.IsHost
                ? "모두 모였어요! 시작 버튼을 눌러 주세요."
                : "방장이 시작하기를 기다리는 중이에요.";
        }

        // 시작 인원이 최대 인원과 같은 게임만 있으므로 인원이 가득 차면 시작할 수 있다 (PROTOCOL.md 6장).
        private void RefreshButtons()
        {
            bool busy = waitingStart || waitingLeave;
            startButton.gameObject.SetActive(RoomSession.IsHost);
            startButton.interactable = !busy && !playing && RoomSession.IsFull;
            leaveButton.interactable = !busy;
        }
    }
}

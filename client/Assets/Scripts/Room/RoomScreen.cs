using System.Collections.Generic;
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
    /// 방 화면 (docs/screens.md "방"). 방 정보와 방에 있는 사람을 보여 주고 방 나가기를 처리한다.
    /// 다른 사람이 들어오거나 나가면 알림(Ntf)을 받아 바로 반영한다.
    /// 게임 시작, 방 채팅은 패킷이 생기면 추가한다.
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
        [SerializeField] private Button leaveButton;

        private readonly List<string> members = new List<string>(); // 방에 있는 사람. 들어온 순서, 본인 포함
        private RoomInfo room;
        private bool waitingLeave; // RoomLeaveRes를 기다리는 중
        private float leaveDeadline;
        private bool timedOut;     // 응답이 없어 직접 연결을 끊었는지 (끊김 문구를 고르는 데 쓴다)

        private void Awake()
        {
            if (titleText == null || infoText == null || messageText == null || leaveButton == null)
            {
                Debug.LogError("[Room] RoomScreen의 Title Text, Info Text, Message Text, Leave Button을 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            titleText.richText = false; // 방 제목에 < > 를 쓸 수 있으므로 태그로 해석하지 않는다
        }

        private void OnEnable()
        {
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
            network.Disconnected += OnDisconnected;

            room = SceneFlow.CurrentRoom;
            members.Clear();
            members.AddRange(SceneFlow.CurrentMembers);
            if (room == null)
            {
                Debug.LogError("[Room] 방 정보가 없습니다. SceneFlow.GoToRoom으로 들어와야 합니다.", this);
            }
            Refresh();
        }

        private void OnDisable()
        {
            leaveButton.onClick.RemoveListener(OnLeaveClicked);

            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.RemoveHandler(PacketId.RoomLeaveRes);
                network.RemoveHandler(PacketId.RoomJoinNtf);
                network.RemoveHandler(PacketId.RoomLeaveNtf);
                network.RemoveHandler(PacketId.RoomCloseNtf);
                network.Disconnected -= OnDisconnected;
            }
        }

        private void Update()
        {
            if (waitingLeave && Time.unscaledTime >= leaveDeadline)
            {
                waitingLeave = false;
                timedOut = true;
                NetworkManager network = NetworkManager.Instance;
                if (network != null)
                {
                    network.Disconnect("RoomLeaveRes 응답 시간 초과"); // 화면 이동은 OnDisconnected에서 한다
                }
            }
        }

        // ---- 방 나가기 ----

        private void OnLeaveClicked()
        {
            if (waitingLeave)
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
            leaveButton.interactable = false;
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
            leaveButton.interactable = true;
            messageText.text = $"방에서 나가지 못했어요. (오류: {res.Result})";
        }

        // ---- 방 알림 ----

        private void OnRoomJoinNtf(RoomJoinNtf ntf)
        {
            members.Add(ntf.Nickname);
            Refresh();
        }

        private void OnRoomLeaveNtf(RoomLeaveNtf ntf)
        {
            if (!members.Remove(ntf.Nickname))
            {
                Debug.LogWarning($"[Room] 참가자 목록에 없는 사람이 나갔습니다: {ntf.Nickname}");
            }
            Refresh();
        }

        private void OnRoomCloseNtf(RoomCloseNtf ntf)
        {
            SceneFlow.GoToLobby(RoomClosedMessage); // 서버에서는 이미 방에서 나온 상태라 RoomLeaveReq를 보내지 않는다
        }

        // ---- 공통 ----

        private void OnDisconnected(string reason)
        {
            SceneFlow.GoToLogin(timedOut ? TimedOutMessage : DisconnectedMessage);
        }

        private void Refresh()
        {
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
                + $"인원: {members.Count}/{room.MaxPlayers}\n"
                + $"참가자: {string.Join(", ", members)}";
            messageText.text = members.Count < room.MaxPlayers
                ? "다른 사람이 들어오기를 기다리는 중이에요."
                : "모두 모였어요! 게임 시작 기능은 준비 중이에요.";
        }
    }
}

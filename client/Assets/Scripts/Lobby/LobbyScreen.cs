using System.Collections.Generic;
using Boardgame.Common;
using Boardgame.Network;
using Boardgame.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Lobby
{
    /// <summary>
    /// 로비 화면 (docs/screens.md "로비"). 방 목록을 보여 주고 방 만들기와 방 참가를 처리한다.
    /// 화면에 들어올 때와 새로고침 버튼을 누를 때 RoomListReq를 보낸다. 그 사이에 바뀐 방은 반영하지 않는다.
    /// 방 만들기 팝업(RoomCreatePanel)은 입력만 맡고, RoomCreateReq/Res는 이 화면이 보내고 받는다.
    /// </summary>
    public sealed class LobbyScreen : MonoBehaviour
    {
        private const float ResponseTimeoutSeconds = 5f;
        private const string DisconnectedMessage = "서버와 연결이 끊겼어요. 다시 입장해 주세요.";
        private const string TimedOutMessage = "서버 응답이 없어요. 잠시 후 다시 입장해 주세요.";

        [SerializeField] private Button refreshButton;
        [SerializeField] private Button createButton;
        [SerializeField] private RectTransform listContent; // 방 목록 Scroll View의 Content
        [SerializeField] private RoomListItem itemPrefab;
        [SerializeField] private TMP_Text listStatusText;   // 불러오는 중, 방 없음, 오류 문구. Content 밖에 둔다
        [SerializeField] private TMP_Text messageText;      // 참가 실패 이유, 방이 없어짐 안내
        [SerializeField] private RoomCreatePanel createPanel;

        private readonly List<RoomListItem> items = new List<RoomListItem>();
        private bool waitingList;   // RoomListRes를 기다리는 중
        private float listDeadline;
        private bool waitingCreate; // RoomCreateRes를 기다리는 중
        private float createDeadline;
        private bool waitingJoin;   // RoomJoinRes를 기다리는 중
        private float joinDeadline;
        private bool timedOut;      // 응답이 없어 직접 연결을 끊었는지 (끊김 문구를 고르는 데 쓴다)

        private void Awake()
        {
            if (refreshButton == null || createButton == null || listContent == null || itemPrefab == null
                || listStatusText == null || messageText == null || createPanel == null)
            {
                Debug.LogError("[Lobby] LobbyScreen의 Refresh Button, Create Button, List Content, Item Prefab, List Status Text, Message Text, Create Panel을 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            createPanel.Close();
        }

        private void OnEnable()
        {
            refreshButton.onClick.AddListener(OnRefreshClicked);
            createButton.onClick.AddListener(OnCreateClicked);
            createPanel.CreateRequested += OnCreateRequested;

            NetworkManager network = NetworkManager.Instance;
            if (network == null)
            {
                Debug.Log("[Lobby] NetworkManager가 없어 Login 씬으로 이동합니다. (Lobby 씬에서 바로 Play한 경우)");
                SceneFlow.GoToLogin(null);
                return;
            }
            if (!network.IsConnected)
            {
                SceneFlow.GoToLogin(DisconnectedMessage); // 로비로 넘어오는 사이에 연결이 끊겼다
                return;
            }
            network.SetHandler<RoomListRes>(PacketId.RoomListRes, OnRoomListRes);
            network.SetHandler<RoomCreateRes>(PacketId.RoomCreateRes, OnRoomCreateRes);
            network.SetHandler<RoomJoinRes>(PacketId.RoomJoinRes, OnRoomJoinRes);
            network.Disconnected += OnDisconnected;

            ShowListStatus("");
            ShowMessage(SceneFlow.TakeLobbyMessage()); // 방이 없어져 돌아온 경우
            RefreshInteractable();
            RequestRoomList();
        }

        private void OnDisable()
        {
            refreshButton.onClick.RemoveListener(OnRefreshClicked);
            createButton.onClick.RemoveListener(OnCreateClicked);
            createPanel.CreateRequested -= OnCreateRequested;

            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.RemoveHandler(PacketId.RoomListRes);
                network.RemoveHandler(PacketId.RoomCreateRes);
                network.RemoveHandler(PacketId.RoomJoinRes);
                network.Disconnected -= OnDisconnected;
            }
        }

        private void Update()
        {
            if (waitingList && Time.unscaledTime >= listDeadline)
            {
                waitingList = false;
                DisconnectByTimeout("RoomListRes");
            }
            if (waitingCreate && Time.unscaledTime >= createDeadline)
            {
                waitingCreate = false;
                DisconnectByTimeout("RoomCreateRes");
            }
            if (waitingJoin && Time.unscaledTime >= joinDeadline)
            {
                waitingJoin = false;
                DisconnectByTimeout("RoomJoinRes");
            }
        }

        // ---- 방 목록 ----

        private void OnRefreshClicked()
        {
            ShowMessage("");
            RequestRoomList();
        }

        private void RequestRoomList()
        {
            if (waitingList)
            {
                return;
            }
            NetworkManager network = NetworkManager.Instance;
            if (network == null || !network.Send(PacketId.RoomListReq, new RoomListReq()))
            {
                return; // 연결이 끊겼으면 OnDisconnected에서 로그인 화면으로 돌아간다
            }
            waitingList = true;
            listDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            if (items.Count == 0)
            {
                ShowListStatus("방 목록을 불러오는 중...");
            }
            RefreshInteractable();
        }

        private void OnRoomListRes(RoomListRes res)
        {
            if (!waitingList)
            {
                return; // 기다리지 않던 응답은 무시한다
            }
            waitingList = false;
            RefreshInteractable();
            ClearItems();

            if (res.Result != ErrorCode.None)
            {
                Debug.LogWarning($"[Lobby] 방 목록 실패: {res.Result}");
                ShowListStatus($"방 목록을 받지 못했어요. (오류: {res.Result})");
                return;
            }

            // 서버가 최근에 만든 방부터 보내므로 받은 순서대로 쌓는다.
            foreach (RoomInfo room in res.Rooms)
            {
                RoomListItem item = Instantiate(itemPrefab, listContent);
                item.Show(room, OnJoinRequested);
                items.Add(item);
            }
            ShowListStatus(items.Count == 0 ? "아직 만들어진 방이 없어요.\n방을 만들어 보세요!" : "");
        }

        private void ClearItems()
        {
            foreach (RoomListItem item in items)
            {
                if (item != null)
                {
                    Destroy(item.gameObject);
                }
            }
            items.Clear();
        }

        private void ShowListStatus(string text)
        {
            listStatusText.text = text;
            listStatusText.gameObject.SetActive(!string.IsNullOrEmpty(text));
        }

        // ---- 방 만들기 ----

        private void OnCreateClicked()
        {
            createPanel.Open();
        }

        private void OnCreateRequested(string title, GameType gameType)
        {
            if (waitingCreate)
            {
                return;
            }
            NetworkManager network = NetworkManager.Instance;
            var req = new RoomCreateReq { Title = title, GameType = gameType };
            if (network == null || !network.Send(PacketId.RoomCreateReq, req))
            {
                return; // 연결이 끊겼으면 OnDisconnected에서 로그인 화면으로 돌아간다
            }
            waitingCreate = true;
            createDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            createPanel.SetBusy(true);
            createPanel.ShowMessage("방을 만드는 중...");
            RefreshInteractable();
        }

        private void OnRoomCreateRes(RoomCreateRes res)
        {
            if (!waitingCreate)
            {
                return; // 기다리지 않던 응답은 무시한다
            }
            waitingCreate = false;
            RefreshInteractable();

            if (res.Result == ErrorCode.None && res.Room != null)
            {
                Debug.Log($"[Lobby] 방 만들기 성공: room={res.Room.RoomId}, title={res.Room.Title}, game={res.Room.GameType}");
                // 씬이 바뀔 때까지 팝업은 막아 둔 채로 둔다. 방금 만든 방에는 방장(본인)만 있다.
                SceneFlow.GoToRoom(res.Room, new[] { res.Room.HostNickname });
                return;
            }

            createPanel.SetBusy(false);
            switch (res.Result)
            {
                case ErrorCode.None: // 성공인데 방 정보가 없다 (PROTOCOL.md상 오지 않는다)
                    Debug.LogError("[Lobby] RoomCreateRes가 성공인데 room이 비어 있습니다.");
                    createPanel.ShowMessage("방 정보를 받지 못했어요.");
                    break;
                case ErrorCode.RoomTitleInvalid:
                    createPanel.ShowMessage("사용할 수 없는 방 제목이에요.");
                    break;
                case ErrorCode.GameTypeInvalid:
                    createPanel.ShowMessage("고를 수 없는 게임이에요.");
                    break;
                case ErrorCode.AlreadyInRoom:
                    createPanel.ShowMessage("이미 방에 들어가 있어요.");
                    break;
                default:
                    createPanel.ShowMessage($"방을 만들지 못했어요. (오류: {res.Result})");
                    break;
            }
        }

        // ---- 방 참가 ----

        private void OnJoinRequested(uint roomId)
        {
            if (waitingJoin || waitingCreate)
            {
                return;
            }
            NetworkManager network = NetworkManager.Instance;
            if (network == null || !network.Send(PacketId.RoomJoinReq, new RoomJoinReq { RoomId = roomId }))
            {
                return; // 연결이 끊겼으면 OnDisconnected에서 로그인 화면으로 돌아간다
            }
            waitingJoin = true;
            joinDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            ShowMessage("방에 들어가는 중...");
            RefreshInteractable();
        }

        private void OnRoomJoinRes(RoomJoinRes res)
        {
            if (!waitingJoin)
            {
                return; // 기다리지 않던 응답은 무시한다
            }
            waitingJoin = false;

            if (res.Result == ErrorCode.None && res.Room != null)
            {
                Debug.Log($"[Lobby] 방 참가 성공: room={res.Room.RoomId}, title={res.Room.Title}");
                SceneFlow.GoToRoom(res.Room, res.MemberNicknames); // 씬이 바뀔 때까지 버튼은 막아 둔 채로 둔다
                return;
            }

            Debug.LogWarning($"[Lobby] 방 참가 실패: {res.Result}");
            RefreshInteractable();
            ShowMessage(JoinFailureMessage(res.Result));
            RequestRoomList(); // 목록을 받은 뒤에 방이 바뀐 것이므로 새로 받는다
        }

        private static string JoinFailureMessage(ErrorCode result)
        {
            switch (result)
            {
                case ErrorCode.RoomNotFound:
                    return "이미 없어진 방이에요.";
                case ErrorCode.RoomPlaying:
                    return "게임 중인 방에는 들어갈 수 없어요.";
                case ErrorCode.RoomFull:
                    return "인원이 가득 찬 방이에요.";
                case ErrorCode.AlreadyInRoom:
                    return "이미 방에 들어가 있어요.";
                default:
                    return $"방에 들어가지 못했어요. (오류: {result})";
            }
        }

        // ---- 공통 ----

        private void ShowMessage(string text)
        {
            messageText.text = text ?? "";
        }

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

        private void RefreshInteractable()
        {
            refreshButton.interactable = !waitingList && !waitingJoin;
            createButton.interactable = !waitingCreate && !waitingJoin;
        }
    }
}

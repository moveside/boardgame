using Boardgame.Common;
using Boardgame.Games;
using Boardgame.Network;
using Boardgame.Protocol;
using TMPro;
using UnityEngine;

namespace Boardgame.Room
{
    /// <summary>
    /// 방 화면 (docs/screens.md "방"). 지금은 들어간 방의 정보만 보여 준다.
    /// 방 나가기, 참가 알림, 방 채팅은 패킷이 생기면 추가한다.
    /// </summary>
    public sealed class RoomScreen : MonoBehaviour
    {
        private const string DisconnectedMessage = "서버와 연결이 끊겼어요. 다시 입장해 주세요.";

        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text infoText;    // 방 번호, 게임, 방장, 인원 (여러 줄)
        [SerializeField] private TMP_Text messageText; // 안내 문구

        private void Awake()
        {
            if (titleText == null || infoText == null || messageText == null)
            {
                Debug.LogError("[Room] RoomScreen의 Title Text, Info Text, Message Text를 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            titleText.richText = false; // 방 제목에 < > 를 쓸 수 있으므로 태그로 해석하지 않는다
        }

        private void OnEnable()
        {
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
            network.Disconnected += OnDisconnected;

            Show(SceneFlow.CurrentRoom);
        }

        private void OnDisable()
        {
            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.Disconnected -= OnDisconnected;
            }
        }

        private void Show(RoomInfo room)
        {
            if (room == null)
            {
                Debug.LogError("[Room] 방 정보가 없습니다. SceneFlow.GoToRoom으로 들어와야 합니다.", this);
                titleText.text = "";
                infoText.text = "";
                messageText.text = "방 정보가 없어요.";
                return;
            }
            titleText.text = room.Title;
            infoText.text = $"방 번호: {room.RoomId}\n"
                + $"게임: {GameCatalog.DisplayName(room.GameType)}\n"
                + $"방장: {room.HostNickname}\n"
                + $"인원: {room.PlayerCount}/{room.MaxPlayers}";
            messageText.text = room.State == RoomState.Playing
                ? "게임 중이에요."
                : "다른 사람이 들어오기를 기다리는 중이에요.";
        }

        private void OnDisconnected(string reason)
        {
            SceneFlow.GoToLogin(DisconnectedMessage);
        }
    }
}

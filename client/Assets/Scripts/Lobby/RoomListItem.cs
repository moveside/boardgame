using System;
using Boardgame.Games;
using Boardgame.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Lobby
{
    /// <summary>
    /// 방 목록 한 줄 (docs/screens.md "로비"). 프리팹 루트에 붙이고, LobbyScreen이 방마다 하나씩 만든다.
    /// 줄 전체가 버튼이며, 누르면 그 방에 참가한다.
    /// </summary>
    public sealed class RoomListItem : MonoBehaviour
    {
        [SerializeField] private Button joinButton;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text gameText;
        [SerializeField] private TMP_Text hostText;
        [SerializeField] private TMP_Text playersText;
        [SerializeField] private TMP_Text stateText;

        /// <summary>방 정보를 보여 준다. 줄을 누르면 onJoin을 방 번호와 함께 부른다.</summary>
        public void Show(RoomInfo room, Action<uint> onJoin)
        {
            if (joinButton == null || titleText == null || gameText == null || hostText == null
                || playersText == null || stateText == null)
            {
                Debug.LogError("[Lobby] RoomListItem의 Join Button, Title, Game, Host, Players, State Text를 모두 연결해야 합니다.", this);
                return;
            }
            titleText.richText = false; // 방 제목에 < > 를 쓸 수 있으므로 태그로 해석하지 않는다
            titleText.text = room.Title;
            gameText.text = GameCatalog.DisplayName(room.GameType);
            hostText.text = room.HostNickname;
            playersText.text = $"{room.PlayerCount}/{room.MaxPlayers}";
            stateText.text = StateText(room.State);

            uint roomId = room.RoomId;
            joinButton.onClick.RemoveAllListeners();
            joinButton.onClick.AddListener(() => onJoin(roomId));
        }

        private static string StateText(RoomState state)
        {
            switch (state)
            {
                case RoomState.Waiting:
                    return "대기 중";
                case RoomState.Playing:
                    return "게임 중";
                default:
                    return "알 수 없음";
            }
        }
    }
}

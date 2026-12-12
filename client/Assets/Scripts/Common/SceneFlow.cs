using System;
using System.Collections.Generic;
using System.Linq;
using Boardgame.Network;
using Boardgame.Protocol;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Boardgame.Common
{
    /// <summary>
    /// 화면(씬) 이동과, 씬을 넘어갈 때 함께 넘기는 값.
    /// 씬 이름은 Build Profiles의 Scene List에 넣은 씬 파일 이름과 같아야 한다.
    /// </summary>
    public static class SceneFlow
    {
        public const string LoginScene = "Login";
        public const string LobbyScene = "Lobby";
        public const string RoomScene = "Room";

        private static string loginMessage;
        private static string lobbyMessage;

        /// <summary>지금 들어가 있는 방. 방에 들어갈 때의 정보이며 그 뒤에 바뀐 인원은 반영하지 않는다. 방 밖이면 null.</summary>
        public static RoomInfo CurrentRoom { get; private set; }

        /// <summary>방에 들어갈 때 방에 있던 사람의 닉네임. 들어온 순서, 본인 포함. 방 밖이면 비어 있다.</summary>
        public static IReadOnlyList<string> CurrentMembers { get; private set; } = Array.Empty<string>();

        // 도메인 리로드를 끈 상태에서는 static 값이 이전 Play에서 남아 있으므로 Play를 시작할 때 비운다.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            loginMessage = null;
            lobbyMessage = null;
            ClearRoom();
        }

        /// <summary>로그인 화면으로 간다. message가 있으면 로그인 화면이 처음에 보여 준다 (연결 끊김 안내 등).</summary>
        public static void GoToLogin(string message)
        {
            loginMessage = message;
            lobbyMessage = null;
            ClearRoom();
            Load(LoginScene);
        }

        /// <summary>로비로 간다. message가 있으면 로비가 처음에 보여 준다 (방이 없어짐 안내 등).</summary>
        public static void GoToLobby(string message = null)
        {
            lobbyMessage = message;
            ClearRoom();
            Load(LobbyScene);
        }

        /// <summary>방 화면으로 간다. members는 방에 있는 사람의 닉네임 (들어온 순서, 본인 포함).</summary>
        public static void GoToRoom(RoomInfo room, IEnumerable<string> members)
        {
            CurrentRoom = room;
            CurrentMembers = members.ToArray();
            Load(RoomScene);
        }

        /// <summary>GoToLogin으로 넘긴 문구를 꺼낸다. 한 번 꺼내면 비운다. 없으면 null.</summary>
        public static string TakeLoginMessage()
        {
            string message = loginMessage;
            loginMessage = null;
            return message;
        }

        /// <summary>GoToLobby로 넘긴 문구를 꺼낸다. 한 번 꺼내면 비운다. 없으면 null.</summary>
        public static string TakeLobbyMessage()
        {
            string message = lobbyMessage;
            lobbyMessage = null;
            return message;
        }

        private static void ClearRoom()
        {
            CurrentRoom = null;
            CurrentMembers = Array.Empty<string>();
        }

        private static void Load(string sceneName)
        {
            if (!Application.CanStreamedLevelBeLoaded(sceneName))
            {
                Debug.LogError($"[SceneFlow] '{sceneName}' 씬을 불러올 수 없습니다. Build Profiles의 Scene List에 추가했는지 확인하세요.");
                return;
            }
            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.PauseDispatchUntilSceneLoaded(); // 씬이 바뀌는 사이에 온 패킷은 새 화면이 처리한다
            }
            SceneManager.LoadScene(sceneName);
        }
    }
}

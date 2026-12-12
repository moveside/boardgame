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

        /// <summary>지금 들어가 있는 방. 방 화면이 읽는다. 방 밖이면 null.</summary>
        public static RoomInfo CurrentRoom { get; private set; }

        // 도메인 리로드를 끈 상태에서는 static 값이 이전 Play에서 남아 있으므로 Play를 시작할 때 비운다.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            loginMessage = null;
            CurrentRoom = null;
        }

        /// <summary>로그인 화면으로 간다. message가 있으면 로그인 화면이 처음에 보여 준다 (연결 끊김 안내 등).</summary>
        public static void GoToLogin(string message)
        {
            loginMessage = message;
            CurrentRoom = null;
            Load(LoginScene);
        }

        public static void GoToLobby()
        {
            CurrentRoom = null;
            Load(LobbyScene);
        }

        public static void GoToRoom(RoomInfo room)
        {
            CurrentRoom = room;
            Load(RoomScene);
        }

        /// <summary>GoToLogin으로 넘긴 문구를 꺼낸다. 한 번 꺼내면 비운다. 없으면 null.</summary>
        public static string TakeLoginMessage()
        {
            string message = loginMessage;
            loginMessage = null;
            return message;
        }

        private static void Load(string sceneName)
        {
            if (!Application.CanStreamedLevelBeLoaded(sceneName))
            {
                Debug.LogError($"[SceneFlow] '{sceneName}' 씬을 불러올 수 없습니다. Build Profiles의 Scene List에 추가했는지 확인하세요.");
                return;
            }
            SceneManager.LoadScene(sceneName);
        }
    }
}

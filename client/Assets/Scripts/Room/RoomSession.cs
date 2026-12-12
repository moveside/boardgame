using System.Collections.Generic;
using Boardgame.Protocol;
using UnityEngine;

namespace Boardgame.Room
{
    /// <summary>
    /// 내 닉네임과 지금 들어가 있는 방의 상태. 방 알림은 게임 화면에서도 올 수 있으므로 화면과 따로 둔다.
    /// 방에 들어가고 나오는 처리는 SceneFlow가 부르고, 방에 있는 사람은 알림을 받은 화면이 고친다.
    /// </summary>
    public static class RoomSession
    {
        private static readonly List<string> members = new List<string>();

        /// <summary>로그인한 닉네임. 로그인 전이면 빈 문자열.</summary>
        public static string MyNickname { get; private set; } = "";

        /// <summary>
        /// 지금 들어가 있는 방. 방 밖이면 null.
        /// 방에 들어갈 때 받은 정보이므로 인원과 상태는 그 뒤에 바뀌어도 반영되지 않는다. 인원은 Members를 쓴다.
        /// </summary>
        public static RoomInfo Room { get; private set; }

        /// <summary>방에 있는 사람의 닉네임. 들어온 순서, 본인 포함. 방 밖이면 비어 있다.</summary>
        public static IReadOnlyList<string> Members => members;

        /// <summary>내가 방장인지. 방장이 나가면 방이 없어지므로 방에 있는 동안 바뀌지 않는다.</summary>
        public static bool IsHost => Room != null && Room.HostNickname == MyNickname;

        /// <summary>방 인원이 가득 찼는지. 방 밖이면 false.</summary>
        public static bool IsFull => Room != null && members.Count >= Room.MaxPlayers;

        // 도메인 리로드를 끈 상태에서는 static 값이 이전 Play에서 남아 있으므로 Play를 시작할 때 비운다.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            MyNickname = "";
            Leave();
        }

        public static void SetMyNickname(string nickname)
        {
            MyNickname = nickname;
        }

        /// <summary>방에 들어갔다. memberNicknames는 들어온 순서이며 본인을 포함한다.</summary>
        public static void Enter(RoomInfo room, IEnumerable<string> memberNicknames)
        {
            Room = room;
            members.Clear();
            members.AddRange(memberNicknames);
        }

        /// <summary>방에서 나왔다 (방이 없어진 경우 포함).</summary>
        public static void Leave()
        {
            Room = null;
            members.Clear();
        }

        /// <summary>다른 사람이 들어왔다 (RoomJoinNtf).</summary>
        public static void AddMember(string nickname)
        {
            members.Add(nickname);
        }

        /// <summary>다른 사람이 나갔다 (RoomLeaveNtf).</summary>
        public static void RemoveMember(string nickname)
        {
            if (!members.Remove(nickname))
            {
                Debug.LogWarning($"[Room] 참가자 목록에 없는 사람이 나갔습니다: {nickname}");
            }
        }
    }
}

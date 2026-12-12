using System.Collections.Generic;
using Boardgame.Protocol;

namespace Boardgame.Games
{
    /// <summary>
    /// 게임 종류(GameType)별 정보. 새 게임을 추가하면 README "게임 목록", PROTOCOL.md 6장과 함께 여기를 고친다.
    /// </summary>
    public static class GameCatalog
    {
        /// <summary>방 만들기에서 고를 수 있는 게임. 이 순서대로 목록에 나온다.</summary>
        public static readonly IReadOnlyList<GameType> Selectable = new[] { GameType.PointOmok };

        /// <summary>화면에 보여 줄 게임 이름. 모르는 값이면 (서버가 더 새 버전일 때 등) "알 수 없는 게임".</summary>
        public static string DisplayName(GameType type)
        {
            switch (type)
            {
                case GameType.PointOmok:
                    return "포인트오목";
                default:
                    return "알 수 없는 게임";
            }
        }
    }
}

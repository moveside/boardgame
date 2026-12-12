namespace Boardgame.Lobby
{
    /// <summary>
    /// 방 제목 규칙 (docs/screens.md "방 제목 규칙"). 서버(server/src/room.cpp isValidRoomTitle)와 같은 기준으로 판정한다.
    /// 규칙이 바뀌면 문서, 서버, 이 파일을 함께 고친다.
    /// </summary>
    public static class RoomTitleRule
    {
        public const int MinLength = 2;  // 최소 글자 수
        public const int MaxLength = 15; // 최대 글자 수 (한글, 영문, 숫자, 공백, 특수문자 모두 1글자로 센다)

        public enum Result
        {
            Ok,
            InvalidCharacter, // 허용하지 않는 문자가 있음 (이모지, 전각 문자 등)
            EdgeSpace,        // 맨 앞이나 맨 뒤가 공백 (Normalize를 거친 제목에서는 나오지 않는다)
            TooLong,          // MaxLength보다 글자가 많음
            TooShort,         // MinLength보다 글자가 적음 (빈 문자열 포함)
        }

        /// <summary>보내기 전에 앞뒤 공백을 지운다. 판정(Check)과 전송은 이 결과로 한다.</summary>
        public static string Normalize(string title)
        {
            return title == null ? "" : title.Trim(' ');
        }

        public static Result Check(string title)
        {
            if (string.IsNullOrEmpty(title))
            {
                return Result.TooShort;
            }
            foreach (char c in title)
            {
                if (!IsAllowed(c))
                {
                    return Result.InvalidCharacter;
                }
            }
            if (title[0] == ' ' || title[title.Length - 1] == ' ')
            {
                return Result.EdgeSpace;
            }
            // 허용 문자는 모두 BMP 안에 있어 char 하나가 한 글자다 (서로게이트는 위에서 걸러진다).
            if (title.Length > MaxLength)
            {
                return Result.TooLong;
            }
            if (title.Length < MinLength)
            {
                return Result.TooShort;
            }
            return Result.Ok;
        }

        private static bool IsAllowed(char c)
        {
            return (c >= ' ' && c <= '~')    // ASCII 출력 가능 문자 U+0020–U+007E (공백 포함)
                || (c >= '가' && c <= '힣')  // 한글 완성형 가~힣
                || (c >= 'ㄱ' && c <= 'ㅣ'); // 한글 자음·모음 ㄱ~ㅎ, ㅏ~ㅣ (닉네임과 같은 범위)
        }
    }
}

namespace Boardgame.Login
{
    /// <summary>
    /// 닉네임 규칙 (docs/screens.md "닉네임 입력"). 서버(server/src/nickname.cpp)와 같은 기준으로 판정한다.
    /// 규칙이 바뀌면 문서, 서버, 이 파일을 함께 고친다.
    /// </summary>
    public static class NicknameRule
    {
        public const int MaxWidth = 12; // 한글(자음·모음 포함) 2, 영문·숫자 1로 센 폭의 최대값
        public const int MinLength = 2; // 최소 글자 수 (폭이 아니라 글자 수)

        public enum Result
        {
            Ok,
            InvalidCharacter, // 허용하지 않는 문자가 있음 (공백, 특수문자, 이모지 등)
            TooWide,          // 폭 합계가 MaxWidth를 넘음
            TooShort,         // MinLength보다 글자가 적음 (빈 문자열 포함)
        }

        public static Result Check(string nickname)
        {
            if (nickname == null)
            {
                return Result.TooShort;
            }

            int width = 0;
            foreach (char c in nickname)
            {
                int w = CharWidth(c);
                if (w == 0)
                {
                    return Result.InvalidCharacter;
                }
                width += w;
            }
            if (width > MaxWidth)
            {
                return Result.TooWide;
            }
            // 허용 문자는 모두 BMP 안에 있어 char 하나가 한 글자다 (서로게이트는 위에서 걸러진다).
            if (nickname.Length < MinLength)
            {
                return Result.TooShort;
            }
            return Result.Ok;
        }

        // 허용 문자의 폭. 허용하지 않는 문자면 0.
        private static int CharWidth(char c)
        {
            if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
            {
                return 1;
            }
            if ((c >= '가' && c <= '힣')    // 한글 완성형 가~힣
                || (c >= 'ㄱ' && c <= 'ㅣ')) // 한글 자음·모음 ㄱ~ㅎ, ㅏ~ㅣ (쌍자음·겹받침·복합 모음 포함)
            {
                return 2;
            }
            return 0;
        }
    }
}

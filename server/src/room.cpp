#include "room.h"

#include "utf8.h"

#include <cstddef>

namespace {

// 방 제목 허용 문자: ASCII 출력 가능 문자(공백 포함), 한글 (docs/screens.md 방 제목 규칙)
bool isAllowedTitleChar(char32_t cp) { return (U' ' <= cp && cp <= U'~') || isHangul(cp); }

} // namespace

bool isValidRoomTitle(std::string_view title) {
    // UTF-8에서 0x20 바이트는 공백 글자로만 나오므로 바이트로 앞뒤를 봐도 된다.
    if (title.empty() || title.front() == ' ' || title.back() == ' ') {
        return false;
    }

    int length = 0;
    std::size_t pos = 0;
    while (pos < title.size()) {
        const auto cp = decodeUtf8(title, pos);
        if (!cp || !isAllowedTitleChar(*cp)) {
            return false;
        }
        if (++length > kRoomTitleMaxLength) {
            return false;
        }
    }
    return length >= kRoomTitleMinLength;
}

std::uint32_t minPlayers(boardgame::GameType gameType) {
    switch (gameType) {
    case boardgame::GAME_TYPE_POINT_OMOK:
        return 2;
    default:
        return 0;
    }
}

std::uint32_t maxPlayers(boardgame::GameType gameType) {
    switch (gameType) {
    case boardgame::GAME_TYPE_POINT_OMOK:
        return 2;
    default:
        return 0;
    }
}

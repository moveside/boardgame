#include "nickname.h"

#include "utf8.h"

#include <cstddef>

namespace {

// 허용 문자의 폭을 돌려준다. 허용하지 않는 문자면 0. (docs/screens.md 닉네임 규칙)
int charWidth(char32_t cp) {
    const auto inRange = [cp](char32_t first, char32_t last) { return first <= cp && cp <= last; };

    if (inRange(U'A', U'Z') || inRange(U'a', U'z') || inRange(U'0', U'9')) {
        return 1;
    }
    if (isHangul(cp)) {
        return 2;
    }
    return 0;
}

} // namespace

bool isValidNickname(std::string_view nickname) {
    int length = 0;
    int width = 0;
    std::size_t pos = 0;
    while (pos < nickname.size()) {
        const auto cp = decodeUtf8(nickname, pos);
        if (!cp) {
            return false;
        }
        const int w = charWidth(*cp);
        if (w == 0) {
            return false;
        }
        width += w;
        if (width > kNicknameMaxWidth) {
            return false;
        }
        ++length;
    }
    return length >= kNicknameMinLength;
}

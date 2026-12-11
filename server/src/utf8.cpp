#include "utf8.h"

#include <array>

namespace {

constexpr char32_t kHangulSyllableFirst = 0xAC00; // 가
constexpr char32_t kHangulSyllableLast = 0xD7A3;  // 힣
constexpr char32_t kHangulJamoFirst = 0x3131;     // ㄱ (자음 ㄱ~ㅎ: U+3131–U+314E)
constexpr char32_t kHangulJamoLast = 0x3163;      // ㅣ (모음 ㅏ~ㅣ: U+314F–U+3163)

} // namespace

std::optional<char32_t> decodeUtf8(std::string_view s, std::size_t &pos) {
    const auto byteAt = [s](std::size_t i) { return static_cast<unsigned char>(s[i]); };

    const unsigned char lead = byteAt(pos);
    std::size_t length = 0;
    char32_t cp = 0;
    if (lead < 0x80) {
        ++pos;
        return static_cast<char32_t>(lead);
    } else if ((lead & 0xE0) == 0xC0) {
        length = 2;
        cp = lead & 0x1F;
    } else if ((lead & 0xF0) == 0xE0) {
        length = 3;
        cp = lead & 0x0F;
    } else if ((lead & 0xF8) == 0xF0) {
        length = 4;
        cp = lead & 0x07;
    } else {
        return std::nullopt; // 이어지는 바이트(10xxxxxx)로 시작하거나 0xF8 이상
    }

    if (length > s.size() - pos) {
        return std::nullopt;
    }
    for (std::size_t i = 1; i < length; ++i) {
        const unsigned char b = byteAt(pos + i);
        if ((b & 0xC0) != 0x80) {
            return std::nullopt;
        }
        cp = (cp << 6) | (b & 0x3F);
    }

    // 바이트 수별 최소 코드 포인트. 이보다 작으면 같은 글자를 더 길게 쓴 것이다.
    constexpr std::array<char32_t, 5> kMinForLength = {0, 0, 0x80, 0x800, 0x10000};
    if (cp < kMinForLength[length] || cp > 0x10FFFF || (cp >= 0xD800 && cp <= 0xDFFF)) {
        return std::nullopt;
    }

    pos += length;
    return cp;
}

bool isHangul(char32_t cp) {
    return (kHangulSyllableFirst <= cp && cp <= kHangulSyllableLast) ||
           (kHangulJamoFirst <= cp && cp <= kHangulJamoLast);
}

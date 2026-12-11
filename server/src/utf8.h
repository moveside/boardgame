#pragma once

#include <cstddef>
#include <optional>
#include <string_view>

// s[pos]부터 UTF-8 한 글자를 읽어 코드 포인트를 돌려주고, pos를 다음 글자로 옮긴다.
// 잘린 글자, 같은 글자를 더 긴 바이트로 쓴 경우, 서로게이트, U+10FFFF 초과는 std::nullopt.
// pos는 s.size()보다 작아야 한다.
std::optional<char32_t> decodeUtf8(std::string_view s, std::size_t &pos);

// 닉네임·방 제목에 허용하는 한글이면 true (docs/screens.md).
// 완성형 가~힣(U+AC00–U+D7A3), 자음·모음 ㄱ~ㅣ(U+3131–U+3163).
bool isHangul(char32_t cp);

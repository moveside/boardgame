#pragma once

#include <string_view>

// 닉네임 규칙: docs/screens.md "1. 닉네임 입력"
inline constexpr int kNicknameMaxWidth = 12; // 한글 2, 영문·숫자 1로 센 폭의 최대값
inline constexpr int kNicknameMinLength = 2; // 최소 글자 수 (폭이 아니라 글자 수)

// 닉네임 규칙(허용 문자, 폭, 최소 글자 수)을 만족하면 true. nickname은 UTF-8.
// 중복 검사는 하지 않는다 (접속 중인 닉네임은 Server가 관리한다).
bool isValidNickname(std::string_view nickname);

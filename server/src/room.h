#pragma once

#include "common.pb.h"
#include "lobby.pb.h"

#include <cstdint>
#include <memory>
#include <string>
#include <string_view>
#include <vector>

// 방 제목 규칙: docs/screens.md "방 제목 규칙"
inline constexpr int kRoomTitleMinLength = 2;  // 최소 글자 수
inline constexpr int kRoomTitleMaxLength = 15; // 최대 글자 수 (한글, 영문 모두 1글자)

class PointOmokGame;

// 방 하나. Server가 방 번호 → Room으로 관리한다.
struct Room {
    std::uint32_t id = 0; // 1부터 매긴다. 0은 "방 없음"(Session::roomId)에 쓴다
    std::string title;
    boardgame::GameType gameType = boardgame::GAME_TYPE_NONE;
    std::uint64_t hostSessionId = 0;
    std::vector<std::uint64_t> memberSessionIds; // 방장 포함, 들어온 순서
    boardgame::RoomState state = boardgame::ROOM_STATE_WAITING;
    std::shared_ptr<PointOmokGame> pointOmok = nullptr; // 진행 중인 포인트오목. 없으면 nullptr
};

// 방 제목 규칙(허용 문자, 앞뒤 공백, 글자 수)을 만족하면 true. title은 UTF-8.
bool isValidRoomTitle(std::string_view title);

// 게임을 시작하는 데 필요한 인원 (PROTOCOL.md 6장). NONE이거나 정의되지 않은 게임 종류면 0.
std::uint32_t minPlayers(boardgame::GameType gameType);

// 게임 종류의 최대 인원 (PROTOCOL.md 6장). NONE이거나 정의되지 않은 게임 종류면 0.
std::uint32_t maxPlayers(boardgame::GameType gameType);

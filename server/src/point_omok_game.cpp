#include "point_omok_game.h"

#include <algorithm>
#include <cstddef>
#include <print>
#include <string_view>
#include <utility>

namespace {

constexpr std::chrono::seconds kSelectTimeLimit{30};
constexpr std::chrono::seconds kBidTimeLimit{30};
// 제한 시간 끝에 보낸 요청이 오는 동안 더 기다린다. 클라이언트에는 알리지 않는다.
constexpr std::chrono::seconds kTimeLimitGrace{1};

// 포인트 제시 시간이 지나면 거는 포인트
constexpr omok::Points kTimeoutBid{1, 1, 1};

std::string_view stoneName(omok::Stone stone) {
    switch (stone) {
    case omok::Stone::Black:
        return "흑";
    case omok::Stone::White:
        return "백";
    default:
        return "없음";
    }
}

boardgame::PointOmokStone toProto(omok::Stone stone) {
    switch (stone) {
    case omok::Stone::Black:
        return boardgame::POINT_OMOK_STONE_BLACK;
    case omok::Stone::White:
        return boardgame::POINT_OMOK_STONE_WHITE;
    default:
        return boardgame::POINT_OMOK_STONE_NONE;
    }
}

void fillCell(omok::Cell cell, boardgame::PointOmokCell &out) {
    out.set_x(static_cast<std::uint32_t>(cell.x));
    out.set_y(static_cast<std::uint32_t>(cell.y));
}

// cells가 3개일 때만 부른다. 아주 큰 값은 음수가 되어 판 밖으로 판정된다.
omok::Cells toCells(const boardgame::PointOmokSelectReq &req) {
    omok::Cells cells;
    for (std::size_t i = 0; i < cells.size(); ++i) {
        const auto &cell = req.cells(static_cast<int>(i));
        cells[i] = {static_cast<int>(cell.x()), static_cast<int>(cell.y())};
    }
    return cells;
}

// points가 3개일 때만 부른다.
omok::Points toPoints(const boardgame::PointOmokBidReq &req) {
    omok::Points points;
    std::ranges::copy(req.points(), points.begin());
    return points;
}

} // namespace

PointOmokGame::PointOmokGame(const asio::any_io_executor &executor, std::uint32_t roomId,
                             std::array<Member, 2> members, SendHandler send, EndHandler onEnd)
    : roomId_(roomId), send_(std::move(send)), onEnd_(std::move(onEnd)), timer_(executor) {
    std::ranges::shuffle(members, rng_);
    players_[0].member = std::move(members[0]);
    players_[0].stone = omok::Stone::Black;
    players_[1].member = std::move(members[1]);
    players_[1].stone = omok::Stone::White;
}

void PointOmokGame::start() {
    std::println("[방 {}] 포인트오목 시작: 흑={:?}, 백={:?}", roomId_, players_[0].member.nickname,
                 players_[1].member.nickname);
    for (std::size_t i = 0; i < players_.size(); ++i) {
        boardgame::PointOmokStartNtf ntf;
        ntf.set_my_stone(toProto(players_[i].stone));
        ntf.set_opponent_nickname(players_[1 - i].member.nickname);
        send_(players_[i].member.sessionId, boardgame::PACKET_ID_POINT_OMOK_START_NTF, ntf);
    }
    beginTurn(1, omok::Stone::Black);
}

// 게임 중에는 방에 들어올 수 없으므로 방에 있는 사람은 모두 이 게임의 플레이어다.
PointOmokGame::Player &PointOmokGame::playerOf(std::uint64_t sessionId) {
    return players_[0].member.sessionId == sessionId ? players_[0] : players_[1];
}

void PointOmokGame::sendToAll(boardgame::PacketId id, const google::protobuf::MessageLite &msg) {
    for (const auto &player : players_) {
        if (!player.left) {
            send_(player.member.sessionId, id, msg);
        }
    }
}

// ===== 요청 처리 =====

void PointOmokGame::handleSelectReq(std::uint64_t sessionId,
                                    const boardgame::PointOmokSelectReq &req) {
    const auto &player = playerOf(sessionId);
    const auto result = checkSelect(player, req);
    if (result != boardgame::ERROR_CODE_NONE) {
        std::println("[방 {}] 칸 선택 실패: {}, turn={}, result={}", roomId_,
                     stoneName(player.stone), req.turn(), boardgame::ErrorCode_Name(result));
    }

    // 요청한 사람이 알림보다 응답을 먼저 받게 한다.
    boardgame::PointOmokSelectRes res;
    res.set_result(result);
    send_(sessionId, boardgame::PACKET_ID_POINT_OMOK_SELECT_RES, res);

    if (result == boardgame::ERROR_CODE_NONE) {
        openCells(toCells(req));
    }
}

// PROTOCOL.md 4장 PointOmokSelectReq "서버 처리 순서" 4~6. 앞부분은 Server가 판정한다.
boardgame::ErrorCode PointOmokGame::checkSelect(const Player &player,
                                                const boardgame::PointOmokSelectReq &req) const {
    if (phase_ != Phase::Select || req.turn() != turn_) {
        return boardgame::ERROR_CODE_GAME_PHASE_INVALID;
    }
    if (player.stone != selector_) {
        return boardgame::ERROR_CODE_NOT_SELECTOR;
    }
    if (req.cells_size() != static_cast<int>(omok::kCellsPerTurn) ||
        !board_.isSelectable(toCells(req))) {
        return boardgame::ERROR_CODE_CELL_INVALID;
    }
    return boardgame::ERROR_CODE_NONE;
}

void PointOmokGame::handleBidReq(std::uint64_t sessionId, const boardgame::PointOmokBidReq &req) {
    auto &player = playerOf(sessionId);
    const auto result = checkBid(player, req);
    if (result != boardgame::ERROR_CODE_NONE) {
        std::println("[방 {}] 포인트 제시 실패: {}, turn={}, result={}", roomId_,
                     stoneName(player.stone), req.turn(), boardgame::ErrorCode_Name(result));
    }

    boardgame::PointOmokBidRes res;
    res.set_result(result);
    send_(sessionId, boardgame::PACKET_ID_POINT_OMOK_BID_RES, res);

    if (result == boardgame::ERROR_CODE_NONE) {
        player.bid = toPoints(req);
        if (std::ranges::all_of(players_, [](const Player &p) { return p.bid.has_value(); })) {
            resolveTurn();
        }
    }
}

// PROTOCOL.md 4장 PointOmokBidReq "서버 처리 순서" 4~5. 앞부분은 Server가 판정한다.
boardgame::ErrorCode PointOmokGame::checkBid(const Player &player,
                                             const boardgame::PointOmokBidReq &req) const {
    if (phase_ != Phase::Bid || req.turn() != turn_ || player.bid) {
        return boardgame::ERROR_CODE_GAME_PHASE_INVALID;
    }
    if (req.points_size() != static_cast<int>(omok::kCellsPerTurn) ||
        !omok::isValidBid(toPoints(req), player.points)) {
        return boardgame::ERROR_CODE_POINT_INVALID;
    }
    return boardgame::ERROR_CODE_NONE;
}

void PointOmokGame::leave(std::uint64_t sessionId) {
    if (phase_ == Phase::Ended) {
        return;
    }
    auto &player = playerOf(sessionId);
    player.left = true;
    finish(boardgame::POINT_OMOK_END_REASON_OPPONENT_LEFT, omok::opponentOf(player.stone), {});
}

// ===== 진행 =====

void PointOmokGame::beginTurn(std::uint32_t turn, omok::Stone selector) {
    phase_ = Phase::Select;
    turn_ = turn;
    selector_ = selector;
    startTimer();

    std::println("[방 {}] 턴 {} 시작: 선={}, 포인트 흑 {}, 백 {}", roomId_, turn_,
                 stoneName(selector_), players_[0].points, players_[1].points);
    // 상대의 포인트는 알려 주지 않으므로 사람마다 따로 만든다.
    for (const auto &player : players_) {
        boardgame::PointOmokTurnNtf ntf;
        ntf.set_turn(turn_);
        ntf.set_selector(toProto(selector_));
        ntf.set_my_points(player.points);
        ntf.set_time_limit_seconds(static_cast<std::uint32_t>(kSelectTimeLimit.count()));
        send_(player.member.sessionId, boardgame::PACKET_ID_POINT_OMOK_TURN_NTF, ntf);
    }
}

void PointOmokGame::openCells(const omok::Cells &cells) {
    phase_ = Phase::Bid;
    cells_ = cells;
    startTimer();

    std::println("[방 {}] 턴 {} 칸 공개: ({}, {}) ({}, {}) ({}, {})", roomId_, turn_, cells[0].x,
                 cells[0].y, cells[1].x, cells[1].y, cells[2].x, cells[2].y);
    boardgame::PointOmokSelectNtf ntf;
    ntf.set_turn(turn_);
    for (const auto cell : cells_) {
        fillCell(cell, *ntf.add_cells());
    }
    ntf.set_time_limit_seconds(static_cast<std::uint32_t>(kBidTimeLimit.count()));
    sendToAll(boardgame::PACKET_ID_POINT_OMOK_SELECT_NTF, ntf);
}

// 두 사람이 모두 포인트를 건 뒤에 부른다.
void PointOmokGame::resolveTurn() {
    const omok::Points black = *players_[0].bid;
    const omok::Points white = *players_[1].bid;

    boardgame::PointOmokResultNtf ntf;
    ntf.set_turn(turn_);
    std::array<omok::Stone, omok::kCellsPerTurn> stones;
    for (std::size_t i = 0; i < cells_.size(); ++i) {
        stones[i] = omok::stoneFor(black[i], white[i], selector_);
        board_.place(cells_[i], stones[i]);
        ntf.add_stones(toProto(stones[i]));
    }
    for (auto &player : players_) {
        player.points = omok::nextPoints(player.points, *player.bid);
        player.bid.reset();
    }
    std::println("[방 {}] 턴 {} 결과: 흑 {}+{}+{}, 백 {}+{}+{} → {} {} {}", roomId_, turn_,
                 black[0], black[1], black[2], white[0], white[1], white[2], stoneName(stones[0]),
                 stoneName(stones[1]), stoneName(stones[2]));
    sendToAll(boardgame::PACKET_ID_POINT_OMOK_RESULT_NTF, ntf);

    const auto judgement = omok::judge(board_, selector_);
    switch (judgement.result) {
    case omok::Judgement::Result::Continue:
        beginTurn(turn_ + 1, omok::opponentOf(selector_));
        break;
    case omok::Judgement::Result::Five:
        finish(boardgame::POINT_OMOK_END_REASON_FIVE, judgement.winner, judgement.lines);
        break;
    case omok::Judgement::Result::NoSpace:
        finish(boardgame::POINT_OMOK_END_REASON_NO_SPACE, omok::Stone::None, {});
        break;
    }
}

void PointOmokGame::finish(boardgame::PointOmokEndReason reason, omok::Stone winner,
                           const std::vector<omok::Line> &lines) {
    phase_ = Phase::Ended;
    stopTimer();

    std::println("[방 {}] 포인트오목 종료: 턴 {}, 승자={}, reason={}", roomId_, turn_,
                 stoneName(winner), boardgame::PointOmokEndReason_Name(reason));
    boardgame::PointOmokEndNtf ntf;
    ntf.set_winner(toProto(winner));
    ntf.set_reason(reason);
    for (const auto &line : lines) {
        auto &out = *ntf.add_lines();
        for (const auto cell : line) {
            fillCell(cell, *out.add_cells());
        }
    }
    sendToAll(boardgame::PACKET_ID_POINT_OMOK_END_NTF, ntf);

    onEnd_();
}

// ===== 제한 시간 =====

void PointOmokGame::startTimer() {
    const auto serial = ++timerSerial_;
    timer_.expires_after((phase_ == Phase::Select ? kSelectTimeLimit : kBidTimeLimit) +
                         kTimeLimitGrace);
    // 게임이 끝나 없어진 뒤에 불릴 수 있으므로 this 대신 weak_ptr를 넘긴다.
    timer_.async_wait([weak = weak_from_this(), serial](const asio::error_code &ec) {
        if (ec) {
            return; // 취소됨
        }
        if (const auto self = weak.lock(); self && self->timerSerial_ == serial) {
            self->handleTimeout();
        }
    });
}

void PointOmokGame::stopTimer() {
    ++timerSerial_;
    timer_.cancel();
}

// 요청이 있었을 때와 같은 알림을 보낸다. 시간 초과였는지는 알리지 않는다.
void PointOmokGame::handleTimeout() {
    if (phase_ == Phase::Select) {
        std::println("[방 {}] 턴 {} 칸 선택 시간 초과: {}", roomId_, turn_, stoneName(selector_));
        // 고를 칸이 없으면 이전 턴에서 무승부로 끝났으므로 비어 있지 않다.
        const auto candidates = board_.selectableCells();
        std::uniform_int_distribution<std::size_t> pick(0, candidates.size() - 1);
        openCells(candidates[pick(rng_)]);
        return;
    }

    for (auto &player : players_) {
        if (!player.bid) {
            std::println("[방 {}] 턴 {} 포인트 제시 시간 초과: {}", roomId_, turn_,
                         stoneName(player.stone));
            player.bid = kTimeoutBid;
        }
    }
    resolveTurn();
}

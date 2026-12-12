#pragma once

#include "common.pb.h"
#include "point_omok.h"
#include "point_omok.pb.h"

#include <asio.hpp>
#include <google/protobuf/message_lite.h>

#include <array>
#include <chrono>
#include <cstdint>
#include <functional>
#include <memory>
#include <optional>
#include <random>
#include <string>
#include <vector>

// 포인트오목 한 판의 진행. 턴과 단계, 제한 시간을 관리하고 응답과 알림을 보낸다.
// (PROTOCOL.md 4장 "포인트오목 진행") 규칙 판정은 point_omok이 맡는다.
// 타이머가 weak_ptr로 자신을 가리키므로 shared_ptr로 만들어야 한다.
class PointOmokGame : public std::enable_shared_from_this<PointOmokGame> {
  public:
    struct Member {
        std::uint64_t sessionId = 0;
        std::string nickname;
    };
    using SendHandler = std::function<void(std::uint64_t sessionId, boardgame::PacketId id,
                                           const google::protobuf::MessageLite &msg)>;
    // 종료 알림을 보낸 뒤 한 번 불린다. 안에서 이 게임의 shared_ptr를 놓아도 된다.
    using EndHandler = std::function<void()>;

    // 첫 선(흑)은 members 중에서 무작위로 정한다. roomId는 로그에만 쓴다.
    PointOmokGame(const asio::any_io_executor &executor, std::uint32_t roomId,
                  std::array<Member, 2> members, SendHandler send, EndHandler onEnd);

    // 시작 알림과 첫 턴 알림을 보낸다.
    void start();

    // 아래 함수는 이 게임의 두 사람에게서 온 것만 넘겨야 한다.
    // 부르는 쪽은 함수가 끝날 때까지 이 게임의 shared_ptr를 들고 있어야 한다.
    void handleSelectReq(std::uint64_t sessionId, const boardgame::PointOmokSelectReq &req);
    void handleBidReq(std::uint64_t sessionId, const boardgame::PointOmokBidReq &req);
    // 방에서 나가거나 연결이 끊겼다. 상대가 이기고, 종료 알림은 상대만 받는다.
    void leave(std::uint64_t sessionId);

  private:
    enum class Phase { Select, Bid, Ended };

    struct Player {
        Member member;
        omok::Stone stone = omok::Stone::None;
        std::uint32_t points = omok::kPointsPerTurn;
        std::optional<omok::Points> bid; // 이번 턴에 건 포인트. 아직 걸지 않았으면 비어 있다
        bool left = false;
    };

    Player &playerOf(std::uint64_t sessionId);
    void sendToAll(boardgame::PacketId id, const google::protobuf::MessageLite &msg);

    // ===== 판정 =====
    boardgame::ErrorCode checkSelect(const Player &player,
                                     const boardgame::PointOmokSelectReq &req) const;
    boardgame::ErrorCode checkBid(const Player &player,
                                  const boardgame::PointOmokBidReq &req) const;

    // ===== 진행 =====
    void beginTurn(std::uint32_t turn, omok::Stone selector);
    void openCells(const omok::Cells &cells); // 고른 칸을 공개하고 포인트 제시 단계로 넘어간다
    void resolveTurn();                       // 돌을 놓고 판정한 뒤 다음 턴으로 가거나 끝낸다
    void finish(boardgame::PointOmokEndReason reason, omok::Stone winner,
                const std::vector<omok::Line> &lines);

    // ===== 제한 시간 =====
    void startTimer();
    void stopTimer();
    void handleTimeout();

    std::uint32_t roomId_;
    SendHandler send_;
    EndHandler onEnd_;
    std::mt19937 rng_{std::random_device{}()};

    std::array<Player, 2> players_; // [0] 흑, [1] 백
    omok::Board board_;
    Phase phase_ = Phase::Select;
    std::uint32_t turn_ = 0;
    omok::Stone selector_ = omok::Stone::None;
    omok::Cells cells_{}; // 이번 턴에 공개된 칸. Bid 단계에서만 쓴다

    asio::steady_timer timer_;
    // 단계마다 바뀌는 번호. 이미 실행 대기 중이라 취소되지 않은 지난 단계의 타이머를 걸러 낸다.
    std::uint64_t timerSerial_ = 0;
};

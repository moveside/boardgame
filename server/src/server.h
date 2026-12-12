#pragma once

#include "lobby.pb.h"
#include "login.pb.h"
#include "packet_dispatcher.h"
#include "point_omok.pb.h"
#include "point_omok_game.h"
#include "room.h"
#include "room.pb.h"
#include "session.h"

#include <asio.hpp>
#include <google/protobuf/message_lite.h>

#include <cstdint>
#include <expected>
#include <map>
#include <memory>
#include <string>
#include <unordered_map>

// 포트에서 접속을 받아 연결마다 Session을 만들고 목록으로 관리한다.
class Server {
  public:
    // 포트를 열지 못하면 asio::system_error를 던진다.
    Server(asio::io_context &io, std::uint16_t port);

    void start();

  private:
    asio::awaitable<void> acceptLoop();
    void removeSession(std::uint64_t id);

    // ===== 패킷 처리 =====
    void registerHandlers();
    void handleLoginReq(Session &session, const boardgame::LoginReq &req);
    boardgame::ErrorCode checkLogin(const Session &session, const std::string &nickname) const;
    void handleRoomListReq(Session &session, const boardgame::RoomListReq &req);
    void handleRoomCreateReq(Session &session, const boardgame::RoomCreateReq &req);
    boardgame::ErrorCode checkRoomCreate(const Session &session,
                                         const boardgame::RoomCreateReq &req) const;
    void handleRoomJoinReq(Session &session, const boardgame::RoomJoinReq &req);
    boardgame::ErrorCode checkRoomJoin(const Session &session, std::uint32_t roomId) const;
    void handleRoomLeaveReq(Session &session, const boardgame::RoomLeaveReq &req);
    void handleGameStartReq(Session &session, const boardgame::GameStartReq &req);
    boardgame::ErrorCode checkGameStart(const Session &session) const;
    void handlePointOmokSelectReq(Session &session, const boardgame::PointOmokSelectReq &req);
    void handlePointOmokBidReq(Session &session, const boardgame::PointOmokBidReq &req);
    // 세션이 하고 있는 포인트오목. 없으면 응답에 넣을 이유를 돌려준다.
    std::expected<std::shared_ptr<PointOmokGame>, boardgame::ErrorCode>
    findPointOmok(const Session &session) const;

    // ===== 방 =====
    void fillRoomInfo(const Room &room, boardgame::RoomInfo &info) const;
    // 방에 있는 모든 사람에게 같은 패킷을 보낸다.
    void sendToMembers(const Room &room, boardgame::PacketId id,
                       const google::protobuf::MessageLite &msg);
    // 방에 있는 두 사람으로 포인트오목을 만든다. 시작 알림은 PointOmokGame::start가 보낸다.
    std::shared_ptr<PointOmokGame> createPointOmok(const Room &room);
    // 게임이 끝난 방을 대기 중으로 되돌린다.
    void finishGame(std::uint32_t roomId);
    // 세션을 방에서 빼고 남은 사람에게 알린다. 방장이면 방을 없애고 남은 사람은 로비로 돌린다.
    // 방 나가기 요청과 연결 끊김이 함께 쓴다. 방에 없으면 무시한다.
    void leaveRoom(Session &session);

    asio::ip::tcp::acceptor acceptor_;
    PacketDispatcher dispatcher_;
    std::unordered_map<std::uint64_t, std::shared_ptr<Session>> sessions_;
    // 로그인 중인 닉네임 → 세션 id. 중복 검사에 쓰고, 연결이 끊기면 지운다.
    std::unordered_map<std::string, std::uint64_t> nicknames_;
    std::uint64_t nextSessionId_ = 1;
    // 방 번호 → 방. 번호 순으로 정렬되어 있어 목록은 거꾸로 돌면 최근 방부터 나온다.
    std::map<std::uint32_t, Room> rooms_;
    std::uint32_t nextRoomId_ = 1;
};

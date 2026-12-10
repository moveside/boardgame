#pragma once

#include "login.pb.h"
#include "packet_dispatcher.h"
#include "session.h"

#include <asio.hpp>

#include <cstdint>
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

    asio::ip::tcp::acceptor acceptor_;
    PacketDispatcher dispatcher_;
    std::unordered_map<std::uint64_t, std::shared_ptr<Session>> sessions_;
    // 로그인 중인 닉네임 → 세션 id. 중복 검사에 쓰고, 연결이 끊기면 지운다.
    std::unordered_map<std::string, std::uint64_t> nicknames_;
    std::uint64_t nextSessionId_ = 1;
};

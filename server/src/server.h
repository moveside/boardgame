#pragma once

#include "session.h"

#include <asio.hpp>

#include <cstddef>
#include <cstdint>
#include <memory>
#include <span>
#include <unordered_map>

// 포트에서 접속을 받아 연결마다 Session을 만들고 목록으로 관리한다.
class Server {
  public:
    // 포트를 열지 못하면 asio::system_error를 던진다.
    Server(asio::io_context &io, std::uint16_t port);

    void start();

  private:
    asio::awaitable<void> acceptLoop();
    void handlePacket(Session &session, std::uint16_t packetId, std::span<const std::byte> body);
    void removeSession(std::uint64_t id);

    asio::ip::tcp::acceptor acceptor_;
    std::unordered_map<std::uint64_t, std::shared_ptr<Session>> sessions_;
    std::uint64_t nextSessionId_ = 1;
};

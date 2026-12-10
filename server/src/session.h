#pragma once

#include <asio.hpp>

#include <array>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <memory>

// 클라이언트 연결 하나. 소켓을 소유하고 수신 루프를 돌린다.
// 1단계: 받은 byte 수만 로그로 남긴다 (패킷 해석은 2단계).
class Session : public std::enable_shared_from_this<Session> {
  public:
    // 연결이 끊겼을 때 한 번 호출된다. Server가 세션 목록에서 지우는 데 쓴다.
    using CloseHandler = std::function<void(std::uint64_t id)>;

    Session(std::uint64_t id, asio::ip::tcp::socket socket, CloseHandler onClose);

    // shared_ptr로 만든 뒤에 호출해야 한다 (shared_from_this 사용).
    void start();

    std::uint64_t id() const { return id_; }

  private:
    asio::awaitable<void> readLoop();
    void close();

    std::uint64_t id_;
    asio::ip::tcp::socket socket_;
    CloseHandler onClose_;
    std::array<std::byte, 4096> readBuffer_{};
    bool closed_ = false;
};

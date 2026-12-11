#pragma once

#include "packet.h"

#include <asio.hpp>
#include <google/protobuf/message_lite.h>

#include <array>
#include <cstddef>
#include <cstdint>
#include <deque>
#include <functional>
#include <memory>
#include <span>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

// 클라이언트 연결 하나. 소켓을 소유하고 패킷 단위로 주고받는다.
class Session : public std::enable_shared_from_this<Session> {
  public:
    // 패킷 하나를 다 받으면 호출된다. body는 콜백 안에서만 유효하다.
    using PacketHandler = std::function<void(Session &session, std::uint16_t packetId,
                                             std::span<const std::byte> body)>;
    // 연결이 끊겼을 때 한 번 호출된다. Server가 세션 목록에서 지우는 데 쓴다.
    using CloseHandler = std::function<void(std::uint64_t id)>;

    Session(std::uint64_t id, asio::ip::tcp::socket socket, PacketHandler onPacket,
            CloseHandler onClose);

    // shared_ptr로 만든 뒤에 호출해야 한다 (shared_from_this 사용).
    void start();

    // 패킷을 송신 큐에 넣는다. 이미 닫힌 세션이면 무시한다.
    void send(boardgame::PacketId id, const google::protobuf::MessageLite &msg);

    // 소켓을 닫고 CloseHandler를 부른다. 이미 닫혔으면 아무것도 하지 않는다.
    void close(std::string_view reason);

    std::uint64_t id() const { return id_; }

    // 로그인한 닉네임. 빈 문자열이면 로그인 전이다 (닉네임은 최소 2글자라 비어 있을 수 없다).
    bool isLoggedIn() const { return !nickname_.empty(); }
    const std::string &nickname() const { return nickname_; }
    void setNickname(std::string nickname) { nickname_ = std::move(nickname); }

    // 들어가 있는 방 번호. 0이면 로비에 있다 (방 번호는 1부터 매긴다).
    bool isInRoom() const { return roomId_ != 0; }
    std::uint32_t roomId() const { return roomId_; }
    void setRoomId(std::uint32_t roomId) { roomId_ = roomId; }

  private:
    asio::awaitable<void> readLoop();
    asio::awaitable<void> writeLoop();

    std::uint64_t id_;
    std::string nickname_;
    std::uint32_t roomId_ = 0;
    asio::ip::tcp::socket socket_;
    PacketHandler onPacket_;
    CloseHandler onClose_;
    std::array<std::byte, kHeaderSize> headerBuffer_{};
    std::vector<std::byte> bodyBuffer_;
    // front()는 async_write가 끝날 때까지 살아 있어야 하므로 writeLoop만 꺼낸다.
    std::deque<std::vector<std::byte>> sendQueue_;
    bool closed_ = false;
};

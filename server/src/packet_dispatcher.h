#pragma once

#include "common.pb.h"
#include "session.h"

#include <google/protobuf/message_lite.h>

#include <concepts>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <span>
#include <unordered_map>
#include <utility>

// packetId에 맞는 메시지 타입으로 body를 파싱해 등록된 처리 함수로 넘긴다.
// (PROTOCOL.md 2장 수신 처리 규칙 4)
class PacketDispatcher {
  public:
    template <typename Msg> using Handler = std::function<void(Session &, const Msg &)>;

    // Msg 타입으로 파싱해서 handler를 부르는 함수를 등록한다. 같은 id를 다시 등록하면 덮어쓴다.
    // 서버는 C→S 패킷만 등록한다.
    template <typename Msg>
        requires std::derived_from<Msg, google::protobuf::MessageLite>
    void on(boardgame::PacketId id, Handler<Msg> handler) {
        handlers_[static_cast<std::uint16_t>(id)] =
            [handler = std::move(handler)](Session &session, std::span<const std::byte> body) {
                Msg msg;
                if (!msg.ParseFromArray(body.data(), static_cast<int>(body.size()))) {
                    return false;
                }
                handler(session, msg);
                return true;
            };
    }

    // 등록되지 않은 packetId는 로그를 남기고 무시한다. 파싱에 실패하면 연결을 끊는다.
    void dispatch(Session &session, std::uint16_t packetId, std::span<const std::byte> body) const;

  private:
    // 파싱에 성공하면 true.
    using RawHandler = std::function<bool(Session &, std::span<const std::byte>)>;

    std::unordered_map<std::uint16_t, RawHandler> handlers_;
};

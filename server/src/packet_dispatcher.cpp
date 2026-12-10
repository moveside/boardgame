#include "packet_dispatcher.h"

#include <format>
#include <print>

void PacketDispatcher::dispatch(Session &session, std::uint16_t packetId,
                                std::span<const std::byte> body) const {
    const auto it = handlers_.find(packetId);
    if (it == handlers_.end()) {
        // 버전 차이로 바로 끊기지 않도록 모르는 패킷은 무시한다.
        std::println("[세션 {}] 모르는 packetId 무시: id=0x{:04X}, body={}byte", session.id(),
                     packetId, body.size());
        return;
    }

    if (!it->second(session, body)) {
        session.close(std::format("파싱 실패: id=0x{:04X}, body={}byte", packetId, body.size()));
    }
}

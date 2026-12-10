#pragma once

#include "common.pb.h"

#include <google/protobuf/message_lite.h>

#include <cstddef>
#include <cstdint>
#include <optional>
#include <span>
#include <vector>

// 패킷 형식: [uint32 bodyLen][uint16 packetId][body], 리틀엔디언 (PROTOCOL.md 2장)

inline constexpr std::size_t kHeaderSize = 6;
inline constexpr std::uint32_t kMaxBodySize = 65536;

struct PacketHeader {
    std::uint32_t bodyLen;
    std::uint16_t packetId;
};

// 헤더 6byte를 필드별로 읽는다.
PacketHeader parseHeader(std::span<const std::byte, kHeaderSize> bytes);

// 메시지를 직렬화해 [헤더][body] 바이트열을 만든다.
// body가 kMaxBodySize를 넘거나 직렬화에 실패하면 std::nullopt.
std::optional<std::vector<std::byte>> makePacket(boardgame::PacketId id,
                                                 const google::protobuf::MessageLite &msg);

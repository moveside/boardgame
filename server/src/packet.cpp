#include "packet.h"

PacketHeader parseHeader(std::span<const std::byte, kHeaderSize> bytes) {
    const auto at = [bytes](std::size_t i) { return std::to_integer<std::uint32_t>(bytes[i]); };

    PacketHeader header{};
    header.bodyLen = at(0) | (at(1) << 8) | (at(2) << 16) | (at(3) << 24);
    header.packetId = static_cast<std::uint16_t>(at(4) | (at(5) << 8));
    return header;
}

std::optional<std::vector<std::byte>> makePacket(boardgame::PacketId id,
                                                 const google::protobuf::MessageLite &msg) {
    const std::size_t bodySize = msg.ByteSizeLong();
    if (bodySize > kMaxBodySize) {
        return std::nullopt;
    }

    const auto bodyLen = static_cast<std::uint32_t>(bodySize);
    const auto packetId = static_cast<std::uint16_t>(id);

    std::vector<std::byte> packet(kHeaderSize + bodySize);
    packet[0] = static_cast<std::byte>(bodyLen & 0xFF);
    packet[1] = static_cast<std::byte>((bodyLen >> 8) & 0xFF);
    packet[2] = static_cast<std::byte>((bodyLen >> 16) & 0xFF);
    packet[3] = static_cast<std::byte>((bodyLen >> 24) & 0xFF);
    packet[4] = static_cast<std::byte>(packetId & 0xFF);
    packet[5] = static_cast<std::byte>((packetId >> 8) & 0xFF);

    if (!msg.SerializeToArray(packet.data() + kHeaderSize, static_cast<int>(bodySize))) {
        return std::nullopt;
    }
    return packet;
}

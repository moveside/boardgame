using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Boardgame.Protocol;
using Google.Protobuf;

namespace Boardgame.Network
{
    /// <summary>
    /// 패킷 형식 [uint32 bodyLen][uint16 packetId][body] (리틀엔디언)을 읽고 쓴다. shared/PROTOCOL.md 2장 참고.
    /// </summary>
    public static class PacketCodec
    {
        public const int HeaderSize = 6;
        public const int MaxBodySize = 65536;

        // 서버에서 받는(S→C) 패킷의 메시지 파서. 새 S→C 패킷을 추가하면 여기에 한 줄 추가한다.
        private static readonly Dictionary<PacketId, MessageParser> Parsers = new Dictionary<PacketId, MessageParser>
        {
            [PacketId.LoginRes] = LoginRes.Parser,
            [PacketId.RoomListRes] = RoomListRes.Parser,
            [PacketId.RoomCreateRes] = RoomCreateRes.Parser,
            [PacketId.RoomJoinRes] = RoomJoinRes.Parser,
            [PacketId.RoomLeaveRes] = RoomLeaveRes.Parser,
            [PacketId.RoomJoinNtf] = RoomJoinNtf.Parser,
            [PacketId.RoomLeaveNtf] = RoomLeaveNtf.Parser,
            [PacketId.RoomCloseNtf] = RoomCloseNtf.Parser,
            [PacketId.GameStartRes] = GameStartRes.Parser,
            [PacketId.PointOmokStartNtf] = PointOmokStartNtf.Parser,
            [PacketId.PointOmokTurnNtf] = PointOmokTurnNtf.Parser,
            [PacketId.PointOmokSelectRes] = PointOmokSelectRes.Parser,
            [PacketId.PointOmokSelectNtf] = PointOmokSelectNtf.Parser,
            [PacketId.PointOmokBidRes] = PointOmokBidRes.Parser,
            [PacketId.PointOmokResultNtf] = PointOmokResultNtf.Parser,
            [PacketId.PointOmokEndNtf] = PointOmokEndNtf.Parser,
        };

        /// <summary>헤더 6byte를 필드별로 읽는다.</summary>
        public static (uint BodyLength, ushort PacketId) ReadHeader(ReadOnlySpan<byte> header)
        {
            return (BinaryPrimitives.ReadUInt32LittleEndian(header),
                    BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(4)));
        }

        /// <summary>메시지를 직렬화해 [헤더][body] 바이트열을 만든다.</summary>
        public static byte[] Encode(PacketId id, IMessage message)
        {
            int bodySize = message.CalculateSize();
            if (bodySize > MaxBodySize)
            {
                throw new ArgumentException($"{id} 본문이 최대 크기({MaxBodySize}byte)를 넘습니다: {bodySize}byte");
            }

            var packet = new byte[HeaderSize + bodySize];
            BinaryPrimitives.WriteUInt32LittleEndian(packet, (uint)bodySize);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), (ushort)id);
            message.WriteTo(packet.AsSpan(HeaderSize));
            return packet;
        }

        /// <summary>packetId에 맞는 메시지 파서를 찾는다. 모르는 packetId면 false.</summary>
        public static bool TryGetParser(ushort packetId, out MessageParser parser)
        {
            return Parsers.TryGetValue((PacketId)packetId, out parser);
        }
    }
}

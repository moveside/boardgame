#include "session.h"

#include <format>
#include <print>
#include <utility>

Session::Session(std::uint64_t id, asio::ip::tcp::socket socket, PacketHandler onPacket,
                 CloseHandler onClose)
    : id_(id), socket_(std::move(socket)), onPacket_(std::move(onPacket)),
      onClose_(std::move(onClose)) {}

void Session::start() {
    // 람다가 self를 들고 있어서 readLoop가 도는 동안 세션이 살아 있다.
    asio::co_spawn(
        socket_.get_executor(), [self = shared_from_this()] { return self->readLoop(); },
        asio::detached);
}

void Session::send(boardgame::PacketId id, const google::protobuf::MessageLite &msg) {
    if (closed_) {
        return;
    }

    auto packet = makePacket(id, msg);
    if (!packet) {
        std::println("[세션 {}] 패킷 생성 실패: id=0x{:04X} (body {}byte 초과 또는 직렬화 실패)",
                     id_, static_cast<std::uint16_t>(id), kMaxBodySize);
        return;
    }

    // 큐가 비어 있었으면 writeLoop가 돌고 있지 않으므로 새로 시작한다.
    const bool idle = sendQueue_.empty();
    sendQueue_.push_back(std::move(*packet));
    if (idle) {
        asio::co_spawn(
            socket_.get_executor(), [self = shared_from_this()] { return self->writeLoop(); },
            asio::detached);
    }
}

asio::awaitable<void> Session::readLoop() {
    while (!closed_) {
        // async_read는 버퍼를 다 채울 때까지 기다린다 (조각나서 와도 이어 받음).
        auto [headerEc, headerRead] = co_await asio::async_read(
            socket_, asio::buffer(headerBuffer_), asio::as_tuple(asio::use_awaitable));
        if (headerEc) {
            close(headerEc.message());
            co_return;
        }

        const auto header = parseHeader(headerBuffer_);
        if (header.bodyLen > kMaxBodySize) {
            close(std::format("body 길이 초과: {}byte > {}byte", header.bodyLen, kMaxBodySize));
            co_return;
        }

        bodyBuffer_.resize(header.bodyLen);
        if (header.bodyLen > 0) {
            auto [bodyEc, bodyRead] = co_await asio::async_read(
                socket_, asio::buffer(bodyBuffer_), asio::as_tuple(asio::use_awaitable));
            if (bodyEc) {
                close(bodyEc.message());
                co_return;
            }
        }

        if (onPacket_) {
            onPacket_(*this, header.packetId, bodyBuffer_);
        }
    }
}

asio::awaitable<void> Session::writeLoop() {
    while (!sendQueue_.empty() && !closed_) {
        auto [ec, written] = co_await asio::async_write(socket_, asio::buffer(sendQueue_.front()),
                                                        asio::as_tuple(asio::use_awaitable));
        if (ec) {
            close(ec.message());
            co_return;
        }
        sendQueue_.pop_front();
    }
}

void Session::close(std::string_view reason) {
    if (closed_) {
        return;
    }
    closed_ = true;
    std::println("[세션 {}] 연결 종료 ({})", id_, reason);

    asio::error_code ignored;
    socket_.shutdown(asio::ip::tcp::socket::shutdown_both, ignored);
    socket_.close(ignored);

    if (onClose_) {
        onClose_(id_);
    }
}

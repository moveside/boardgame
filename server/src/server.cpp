#include "server.h"

#include <print>
#include <utility>

Server::Server(asio::io_context &io, std::uint16_t port)
    : acceptor_(io, asio::ip::tcp::endpoint(asio::ip::tcp::v4(), port)) {}

void Server::start() { asio::co_spawn(acceptor_.get_executor(), acceptLoop(), asio::detached); }

asio::awaitable<void> Server::acceptLoop() {
    while (true) {
        auto [ec, socket] = co_await acceptor_.async_accept(asio::as_tuple(asio::use_awaitable));
        if (ec) {
            if (ec == asio::error::operation_aborted) {
                co_return; // acceptor가 닫힘
            }
            std::println("accept 실패: {}", ec.message());
            continue;
        }

        const auto id = nextSessionId_++;

        asio::error_code endpointEc;
        const auto remote = socket.remote_endpoint(endpointEc);
        if (endpointEc) {
            std::println("[세션 {}] 접속 (주소 확인 실패: {})", id, endpointEc.message());
        } else {
            std::println("[세션 {}] 접속: {}:{}", id, remote.address().to_string(), remote.port());
        }

        auto session = std::make_shared<Session>(
            id, std::move(socket),
            [this](Session &s, std::uint16_t packetId, std::span<const std::byte> body) {
                handlePacket(s, packetId, body);
            },
            [this](std::uint64_t closedId) { removeSession(closedId); });
        sessions_.emplace(id, session);
        session->start();
    }
}

// 2단계: 받은 패킷을 로그로만 남긴다. 3단계에서 packetId별 분배로 바꾼다.
void Server::handlePacket(Session &session, std::uint16_t packetId,
                          std::span<const std::byte> body) {
    std::println("[세션 {}] 패킷 수신: id=0x{:04X}, body={}byte", session.id(), packetId,
                 body.size());
}

void Server::removeSession(std::uint64_t id) {
    sessions_.erase(id);
    std::println("[세션 {}] 정리 완료 (접속 중 {}명)", id, sessions_.size());
}

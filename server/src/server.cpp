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
            id, std::move(socket), [this](std::uint64_t closedId) { removeSession(closedId); });
        sessions_.emplace(id, session);
        session->start();
    }
}

void Server::removeSession(std::uint64_t id) {
    sessions_.erase(id);
    std::println("[세션 {}] 정리 완료 (접속 중 {}명)", id, sessions_.size());
}

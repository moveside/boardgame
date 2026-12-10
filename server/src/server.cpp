#include "server.h"

#include <cstddef>
#include <print>
#include <span>
#include <utility>

Server::Server(asio::io_context &io, std::uint16_t port)
    : acceptor_(io, asio::ip::tcp::endpoint(asio::ip::tcp::v4(), port)) {
    registerHandlers();
}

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
                dispatcher_.dispatch(s, packetId, body);
            },
            [this](std::uint64_t closedId) { removeSession(closedId); });
        sessions_.emplace(id, session);
        session->start();
    }
}

void Server::removeSession(std::uint64_t id) {
    sessions_.erase(id);
    std::println("[세션 {}] 정리 완료 (접속 중 {}명)", id, sessions_.size());
}

// ===== 패킷 처리 =====

// C→S 패킷의 처리 함수를 등록한다. 새 패킷을 추가하면 여기에 한 줄 추가한다.
void Server::registerHandlers() {
    dispatcher_.on<boardgame::LoginReq>(
        boardgame::PACKET_ID_LOGIN_REQ,
        [this](Session &session, const boardgame::LoginReq &req) { handleLoginReq(session, req); });
}

// 3단계: 닉네임만 로그로 남긴다. 4단계에서 로그인 처리(검사 + LoginRes 응답)로 바꾼다.
void Server::handleLoginReq(Session &session, const boardgame::LoginReq &req) {
    std::println("[세션 {}] LoginReq 수신: nickname={}", session.id(), req.nickname());
}

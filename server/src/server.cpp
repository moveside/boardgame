#include "server.h"

#include "nickname.h"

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
    if (const auto it = sessions_.find(id); it != sessions_.end()) {
        // 로그인했던 세션이면 닉네임을 풀어서 다른 사람이 쓸 수 있게 한다.
        const Session &session = *it->second;
        if (session.isLoggedIn()) {
            const auto nick = nicknames_.find(session.nickname());
            if (nick != nicknames_.end() && nick->second == id) {
                nicknames_.erase(nick);
            }
        }
        sessions_.erase(it);
    }
    std::println("[세션 {}] 정리 완료 (접속 중 {}명, 로그인 {}명)", id, sessions_.size(),
                 nicknames_.size());
}

// ===== 패킷 처리 =====

// C→S 패킷의 처리 함수를 등록한다. 새 패킷을 추가하면 여기에 한 줄 추가한다.
void Server::registerHandlers() {
    dispatcher_.on<boardgame::LoginReq>(
        boardgame::PACKET_ID_LOGIN_REQ,
        [this](Session &session, const boardgame::LoginReq &req) { handleLoginReq(session, req); });
}

// 판정 결과를 LoginRes로 보낸다. 실패해도 연결은 유지된다 (다시 LoginReq 가능).
void Server::handleLoginReq(Session &session, const boardgame::LoginReq &req) {
    const auto result = checkLogin(session, req.nickname());

    if (result == boardgame::ERROR_CODE_NONE) {
        session.setNickname(req.nickname());
        nicknames_.emplace(req.nickname(), session.id());
        std::println("[세션 {}] 로그인 성공: nickname={:?} (로그인 {}명)", session.id(),
                     req.nickname(), nicknames_.size());
    } else {
        std::println("[세션 {}] 로그인 실패: nickname={:?}, result={}", session.id(),
                     req.nickname(), boardgame::ErrorCode_Name(result));
    }

    boardgame::LoginRes res;
    res.set_result(result);
    session.send(boardgame::PACKET_ID_LOGIN_RES, res);
}

// PROTOCOL.md 4장 LoginReq "서버 처리 순서"대로 판정한다.
boardgame::ErrorCode Server::checkLogin(const Session &session, const std::string &nickname) const {
    if (session.isLoggedIn()) {
        return boardgame::ERROR_CODE_ALREADY_LOGGED_IN;
    }
    if (!isValidNickname(nickname)) {
        return boardgame::ERROR_CODE_NICKNAME_INVALID;
    }
    if (nicknames_.contains(nickname)) { // 바이트 그대로 비교 (대소문자 구분)
        return boardgame::ERROR_CODE_NICKNAME_DUPLICATE;
    }
    return boardgame::ERROR_CODE_NONE;
}

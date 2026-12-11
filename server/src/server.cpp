#include "server.h"

#include "nickname.h"

#include <algorithm>
#include <cstddef>
#include <print>
#include <ranges>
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
        Session &session = *it->second;
        // 방장이었으면 방도 없어진다. 방 정보에 닉네임을 쓰므로 세션을 지우기 전에 한다.
        leaveRoom(session);
        // 로그인했던 세션이면 닉네임을 풀어서 다른 사람이 쓸 수 있게 한다.
        if (session.isLoggedIn()) {
            const auto nick = nicknames_.find(session.nickname());
            if (nick != nicknames_.end() && nick->second == id) {
                nicknames_.erase(nick);
            }
        }
        sessions_.erase(it);
    }
    std::println("[세션 {}] 정리 완료 (접속 중 {}명, 로그인 {}명, 방 {}개)", id, sessions_.size(),
                 nicknames_.size(), rooms_.size());
}

// ===== 패킷 처리 =====

// C→S 패킷의 처리 함수를 등록한다. 새 패킷을 추가하면 여기에 한 줄 추가한다.
void Server::registerHandlers() {
    dispatcher_.on<boardgame::LoginReq>(
        boardgame::PACKET_ID_LOGIN_REQ,
        [this](Session &session, const boardgame::LoginReq &req) { handleLoginReq(session, req); });
    dispatcher_.on<boardgame::RoomListReq>(
        boardgame::PACKET_ID_ROOM_LIST_REQ,
        [this](Session &session, const boardgame::RoomListReq &req) {
            handleRoomListReq(session, req);
        });
    dispatcher_.on<boardgame::RoomCreateReq>(
        boardgame::PACKET_ID_ROOM_CREATE_REQ,
        [this](Session &session, const boardgame::RoomCreateReq &req) {
            handleRoomCreateReq(session, req);
        });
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

// 지금 있는 방을 최근에 만든 방부터 보낸다. 방 안에 있는 연결도 받을 수 있다.
void Server::handleRoomListReq(Session &session, const boardgame::RoomListReq & /*req*/) {
    boardgame::RoomListRes res;
    if (!session.isLoggedIn()) {
        res.set_result(boardgame::ERROR_CODE_NOT_LOGGED_IN);
    } else {
        for (const auto &room : rooms_ | std::views::values | std::views::reverse) {
            fillRoomInfo(room, *res.add_rooms());
        }
    }

    std::println("[세션 {}] 방 목록: result={}, rooms={}", session.id(),
                 boardgame::ErrorCode_Name(res.result()), res.rooms_size());
    session.send(boardgame::PACKET_ID_ROOM_LIST_RES, res);
}

// 성공하면 방을 만들고 요청한 연결을 방장으로 넣는다. 실패해도 연결은 유지된다.
void Server::handleRoomCreateReq(Session &session, const boardgame::RoomCreateReq &req) {
    boardgame::RoomCreateRes res;
    const auto result = checkRoomCreate(session, req);
    res.set_result(result);

    if (result == boardgame::ERROR_CODE_NONE) {
        const auto id = nextRoomId_++;
        Room room{
            .id = id,
            .title = req.title(),
            .gameType = req.game_type(),
            .hostSessionId = session.id(),
            .memberSessionIds = {session.id()},
        };
        const Room &created = rooms_.emplace(id, std::move(room)).first->second;
        session.setRoomId(id);
        fillRoomInfo(created, *res.mutable_room());
        std::println("[세션 {}] 방 만들기 성공: room={}, title={:?}, game={} (방 {}개)",
                     session.id(), id, req.title(), boardgame::GameType_Name(req.game_type()),
                     rooms_.size());
    } else {
        std::println("[세션 {}] 방 만들기 실패: title={:?}, game_type={}, result={}", session.id(),
                     req.title(), static_cast<int>(req.game_type()),
                     boardgame::ErrorCode_Name(result));
    }

    session.send(boardgame::PACKET_ID_ROOM_CREATE_RES, res);
}

// PROTOCOL.md 4장 RoomCreateReq "서버 처리 순서"대로 판정한다.
boardgame::ErrorCode Server::checkRoomCreate(const Session &session,
                                             const boardgame::RoomCreateReq &req) const {
    if (!session.isLoggedIn()) {
        return boardgame::ERROR_CODE_NOT_LOGGED_IN;
    }
    if (session.isInRoom()) {
        return boardgame::ERROR_CODE_ALREADY_IN_ROOM;
    }
    if (!isValidRoomTitle(req.title())) {
        return boardgame::ERROR_CODE_ROOM_TITLE_INVALID;
    }
    if (maxPlayers(req.game_type()) == 0) { // NONE, 정의되지 않은 값
        return boardgame::ERROR_CODE_GAME_TYPE_INVALID;
    }
    return boardgame::ERROR_CODE_NONE;
}

// ===== 방 =====

void Server::fillRoomInfo(const Room &room, boardgame::RoomInfo &info) const {
    info.set_room_id(room.id);
    info.set_title(room.title);
    info.set_game_type(room.gameType);
    if (const auto it = sessions_.find(room.hostSessionId); it != sessions_.end()) {
        info.set_host_nickname(it->second->nickname());
    }
    info.set_player_count(static_cast<std::uint32_t>(room.memberSessionIds.size()));
    info.set_max_players(maxPlayers(room.gameType));
    info.set_state(room.state);
}

void Server::leaveRoom(Session &session) {
    if (!session.isInRoom()) {
        return;
    }
    const auto roomId = session.roomId();
    session.setRoomId(0);

    const auto it = rooms_.find(roomId);
    if (it == rooms_.end()) {
        return;
    }
    Room &room = it->second;
    std::erase(room.memberSessionIds, session.id());

    if (room.hostSessionId == session.id()) {
        // 방장이 나가면 방이 없어진다 (docs/screens.md 3장). 남은 사람은 로비로 돌린다.
        // 남은 사람에게 보내는 알림은 방 참가 기능과 함께 추가한다.
        for (const auto memberId : room.memberSessionIds) {
            if (const auto member = sessions_.find(memberId); member != sessions_.end()) {
                member->second->setRoomId(0);
            }
        }
        rooms_.erase(it);
        std::println("[세션 {}] 방장이 나가 방 {} 삭제 (방 {}개)", session.id(), roomId,
                     rooms_.size());
    }
}

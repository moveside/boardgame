#include "session.h"

#include <print>
#include <utility>

Session::Session(std::uint64_t id, asio::ip::tcp::socket socket, CloseHandler onClose)
    : id_(id), socket_(std::move(socket)), onClose_(std::move(onClose)) {}

void Session::start() {
    // 람다가 self를 들고 있어서 readLoop가 도는 동안 세션이 살아 있다.
    asio::co_spawn(
        socket_.get_executor(), [self = shared_from_this()] { return self->readLoop(); },
        asio::detached);
}

asio::awaitable<void> Session::readLoop() {
    while (true) {
        auto [ec, n] = co_await socket_.async_read_some(asio::buffer(readBuffer_),
                                                        asio::as_tuple(asio::use_awaitable));
        if (ec) {
            std::println("[세션 {}] 연결 종료 ({})", id_, ec.message());
            close();
            co_return;
        }
        std::println("[세션 {}] {}byte 수신", id_, n);
    }
}

void Session::close() {
    if (closed_) {
        return;
    }
    closed_ = true;

    asio::error_code ignored;
    socket_.shutdown(asio::ip::tcp::socket::shutdown_both, ignored);
    socket_.close(ignored);

    if (onClose_) {
        onClose_(id_);
    }
}

#include "server.h"

#include <asio.hpp>
#include <google/protobuf/stubs/common.h>

#include <csignal>
#include <cstdint>
#include <exception>
#include <print>


constexpr std::uint16_t kPort = 18010;


int main() {
    try {
        asio::io_context io;

        Server server(io, kPort);
        server.start();

        // Ctrl+C(SIGINT) 또는 SIGTERM을 받으면 이벤트 루프를 멈춘다.
        asio::signal_set signals(io, SIGINT, SIGTERM);
        signals.async_wait([&io](const asio::error_code &, int signo) {
            std::println("시그널 {} 수신, 서버 종료", signo);
            io.stop();
        });

        std::println("boardgame-server 시작! (포트 {}, Asio {}, Protobuf {})", kPort, ASIO_VERSION,
                     GOOGLE_PROTOBUF_VERSION);
        io.run();
        std::println("boardgame-server 종료");
    } catch (const std::exception &e) {
        std::println(stderr, "서버 오류: {}", e.what());
        return 1;
    }
    return 0;
}

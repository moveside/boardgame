#include <asio.hpp>
#include <google/protobuf/stubs/common.h>
#include <print>

int main() {
    asio::io_context io;
    std::println("boardgame-server 시작! (Asio {}, Protobuf {})", ASIO_VERSION,
                 GOOGLE_PROTOBUF_VERSION);
    return 0;
}

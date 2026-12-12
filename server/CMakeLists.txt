cmake_minimum_required(VERSION 3.20)
project(boardgame-server CXX)

set(CMAKE_CXX_STANDARD 23)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)

# ===== 의존성 =====
find_package(Threads REQUIRED)
find_package(Protobuf REQUIRED)

# Asio (standalone, 헤더 전용)
find_path(ASIO_INCLUDE_DIR asio.hpp REQUIRED)

# ===== Protobuf 코드 생성 =====
# .proto 원본은 레포 최상위 proto/ 에만 둔다. 생성물은 build/ 안에 생긴다.
set(PROTO_DIR ${CMAKE_CURRENT_SOURCE_DIR}/../proto)
file(GLOB PROTO_FILES CONFIGURE_DEPENDS ${PROTO_DIR}/*.proto)

# ===== 서버 실행 파일 =====
add_executable(boardgame-server
    src/main.cpp
    src/nickname.cpp
    src/packet.cpp
    src/packet_dispatcher.cpp
    src/point_omok.cpp
    src/point_omok_game.cpp
    src/room.cpp
    src/server.cpp
    src/session.cpp
    src/utf8.cpp
)
target_compile_options(boardgame-server PRIVATE -Wall -Wextra -Wpedantic)
target_include_directories(boardgame-server SYSTEM PRIVATE ${ASIO_INCLUDE_DIR})
target_link_libraries(boardgame-server PRIVATE Threads::Threads protobuf::libprotobuf)

if(PROTO_FILES)
    target_sources(boardgame-server PRIVATE ${PROTO_FILES})
    protobuf_generate(TARGET boardgame-server LANGUAGE cpp
                      IMPORT_DIRS ${PROTO_DIR}
                      PROTOC_OUT_DIR ${CMAKE_CURRENT_BINARY_DIR}/proto)
    target_include_directories(boardgame-server PRIVATE ${CMAKE_CURRENT_BINARY_DIR}/proto)
endif()

# ===== 단위 테스트 =====
# 네트워크와 proto를 쓰지 않는 규칙만 시험한다. 실행: ctest --test-dir server/build
enable_testing()
add_executable(point-omok-test
    tests/point_omok_test.cpp
    src/point_omok.cpp
)
target_compile_options(point-omok-test PRIVATE -Wall -Wextra -Wpedantic)
target_include_directories(point-omok-test PRIVATE src)
add_test(NAME point-omok COMMAND point-omok-test)

#!/usr/bin/env bash
# 서버를 빌드한 뒤 실행한다. 어느 폴더에서 실행해도 된다. 종료는 Ctrl+C.
set -euo pipefail

SERVER_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BUILD_DIR="$SERVER_DIR/build"

# 빌드 폴더가 아직 구성되지 않았으면 처음 한 번 구성한다 (Clang 기본)
if [[ ! -f "$BUILD_DIR/build.ninja" ]]; then
    cmake -S "$SERVER_DIR" -B "$BUILD_DIR" -G Ninja -DCMAKE_CXX_COMPILER=clang++
fi

# 바뀐 소스와 .proto만 다시 빌드한다. 빌드가 실패하면 여기서 멈춘다
cmake --build "$BUILD_DIR"

# exec로 실행해 Ctrl+C(SIGINT)가 서버로 바로 전달되게 한다
exec "$BUILD_DIR/boardgame-server"

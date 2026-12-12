# server (C++ 게임 서버)

## 환경

| 항목 | 내용 |
|---|---|
| 언어 | C++23 (`CMAKE_CXX_STANDARD 23`) |
| 컴파일러 | Clang 21 (기본). GCC 15에서도 빌드되도록 유지 |
| 표준 라이브러리 | libstdc++ 15 |
| 빌드 | CMake + Ninja, 빌드 폴더 `server/build` |
| 네트워크 | Asio 1.30 (standalone, 헤더 전용, `libasio-dev`) |
| 직렬화 | Protobuf 3.21 (`libprotobuf-dev`, `protobuf-compiler`). 클라이언트는 protoc 21.12 / Google.Protobuf 3.21.12 |
| OS | Linux (개발은 WSL2 Ubuntu) |

패키지 설치(apt)는 sudo가 필요하므로 사용자가 직접 한다. 필요한 패키지와 명령어만 안내한다.

## 빌드 / 실행

레포 최상위(`~/boardgame`)에서:

```bash
cmake -S server -B server/build -G Ninja -DCMAKE_CXX_COMPILER=clang++
cmake --build server/build
./server/build/boardgame-server
```

빌드와 실행을 한 번에 하려면 (어느 폴더에서든, 종료는 Ctrl+C):

```bash
./server/tools/run_server.sh
```

VS Code에서는 CMake Tools가 `.vscode/settings.json` 설정대로 `server/`를 사용한다.

GCC 15 빌드 확인 (빌드 폴더 `server/build-gcc`, 커밋하지 않음):

```bash
cmake -S server -B server/build-gcc -G Ninja -DCMAKE_CXX_COMPILER=g++-15
cmake --build server/build-gcc
```

## 테스트

게임 규칙 단위 테스트 (서버를 띄우지 않고 실행, 소스는 `server/tests/`):

```bash
ctest --test-dir server/build --output-on-failure
```

서버를 실행해 둔 상태에서 레포 최상위에서:

```bash
python3 server/tools/test_client.py framing dispatch login room omok
```

- 묶음: `framing`(패킷 경계, 크기 제한), `dispatch`(packetId 분배, 파싱 실패), `login`(로그인, 닉네임 규칙),
  `room`(방 목록, 방 만들기, 방 제목 규칙, 방 참가·나가기와 알림),
  `omok`(게임 시작, 포인트오목 진행), `omok_timeout`(포인트오목 제한 시간). 하나만 골라 실행해도 된다.
- `omok_timeout`은 실제 제한 시간을 기다려 1분 넘게 걸린다. 제한 시간이나 타이머를 고쳤을 때만 실행한다.
- 결과 코드와 연결 유지/끊김은 클라이언트가 PASS/FAIL로 판정한다. 서버가 어떻게 해석했는지는 출력된 "서버 로그 기대값"과 서버 로그를 비교한다.
- Python 3.10 이상, 표준 라이브러리만 쓴다. 패킷을 `.proto` 없이 직접 인코딩하므로 `.proto`를 바꾸면 테스트 클라이언트도 손으로 고친다.
- 패킷이나 처리 규칙을 추가·변경하면 시나리오도 함께 추가·수정한다.

## 코드 규칙

- 포맷: `server/.clang-format` (LLVM 기반, 들여쓰기 4, 줄 길이 100). 수정한 파일은 clang-format 적용.
- 경고: `-Wall -Wextra -Wpedantic` 경고 0개 유지.
- 소스는 `server/src/` 아래에 둔다. 새 .cpp를 추가하면 CMakeLists.txt에도 추가.
- 게임은 규칙(`point_omok`)과 진행(`point_omok_game`)으로 나눈다. 규칙은 네트워크와 proto를 쓰지 않고
  단위 테스트로 시험한다.
- 출력은 `std::print` / `std::println` 사용.

## Protobuf

- `.proto` 원본은 레포 최상위 `proto/` 에만 둔다. server/ 안에 복사하지 않는다.
- C++ 코드는 CMake가 빌드 때 생성한다 (`protobuf_generate`). 생성물은 `server/build/` 안에 생기며 커밋하지 않는다.
- protoc / libprotobuf 버전은 클라이언트의 protoc / Google.Protobuf와 메이저 버전을 맞춘다.
- `.proto`를 바꾸면 shared/PROTOCOL.md 변경 이력을 갱신하고 바로 push (클라이언트가 C# 코드를 다시 생성해야 함).

## 새 C→S 패킷 처리 추가 순서

1. `proto/*.proto`와 shared/PROTOCOL.md를 갱신한다 (변경 이력 추가 후 바로 commit + push, 루트 CLAUDE.md 규칙).
2. `Server::registerHandlers()`에 `dispatcher_.on<메시지 타입>(PacketId, 처리 함수)`를 등록하고 처리 함수를 만든다.
   - 등록하지 않은 packetId는 무시되고, 파싱에 실패하면 연결이 끊긴다 (PROTOCOL.md 2장 수신 처리 규칙).
3. `server/tools/test_client.py`에 시나리오를 추가한다.

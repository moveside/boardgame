# 서버-클라이언트 프로토콜

- 서버: `server/` (C++, WSL)
- 클라이언트: `client/` (Unity, Windows)
- 저장소: git@github.com:moveside/boardgame.git (모노레포)

이 문서가 양쪽 통신 규약의 기준이다. 코드와 문서가 다르면 문서를 기준으로 맞추고,
규약을 바꾸면 이 문서를 먼저 고친 뒤 하단 "변경 이력"에 기록한다.

## 1. 기본 규칙

| 항목 | 값 |
|---|---|
| 전송 방식 | TCP |
| 포트 | TBD |
| 바이트 순서 | TBD (헤더 결정 시 함께 결정) |
| 문자열 인코딩 | UTF-8 |
| 직렬화 방식 | Protobuf (`proto/*.proto`) |

## 2. 패킷 헤더

**미정.** 결정 전까지 어느 쪽도 헤더 구현을 확정하지 않는다.

검토 중인 후보:

| 후보 | 구조 | 비고 |
|---|---|---|
| A | `[uint32 bodyLen][uint16 packetId][body]` | 본문 최대 4GB, 헤더 6byte |
| B | `[uint16 size(헤더 포함 전체)][uint16 packetId][body]` | 패킷 최대 64KB, 헤더 4byte |

## 2-1. Protobuf 코드 생성

| | 서버 (C++) | 클라이언트 (C#) |
|---|---|---|
| 원본 | `proto/*.proto` | `proto/*.proto` |
| 생성 방법 | CMake 빌드 시 자동 생성 | `client/Tools/gen_proto.ps1` 수동 실행 |
| 생성 위치 | `server/build/` (커밋 안 함) | `client/Assets/Scripts/Protocol/Generated/` (커밋함) |

- `.proto`를 바꾸면 이 문서 변경 이력에 기록하고 바로 push한다. 클라이언트는 pull 후 C# 코드를 다시 생성한다.
- 양쪽 protoc / 런타임(libprotobuf, Google.Protobuf) 메이저 버전을 맞춘다.

## 3. 패킷 ID 목록

방향: `C→S` 클라이언트에서 서버로, `S→C` 서버에서 클라이언트로

| ID | 이름 | 방향 | 설명 |
|---|---|---|---|
| | | | |

## 4. 패킷 상세

패킷마다 아래 형식으로 추가한다.

### (예시) C_LOGIN — ID 0x0001, C→S

| 필드 | 타입 | 설명 |
|---|---|---|
| | | |

응답: S_LOGIN

## 5. 에러 코드

| 코드 | 이름 | 설명 |
|---|---|---|
| 0 | OK | 성공 |

## 변경 이력

최신 항목을 위에 추가한다.

| 날짜 | 변경 내용 | 영향 받는 쪽 |
|---|---|---|
| 2026-12-08 | 전송 방식 TCP, 직렬화 Protobuf 확정 (README 기준과 일치). 패킷 헤더는 미정으로 변경하고 후보 A/B 기록. Protobuf 코드 생성 방식(2-1장) 추가 | 서버, 클라이언트 |
| 2026-12-08 | 모노레포(boardgame)로 이전, 문서 위치 `shared/PROTOCOL.md`로 통일. 프로토콜 내용 변경 없음 | - |
| 2026-12-06 | 문서 생성 (틀만 작성, 패킷 정의 없음) | - |

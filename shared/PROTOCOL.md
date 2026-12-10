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
| 포트 | 18010 |
| 바이트 순서 | 리틀엔디언 |
| 문자열 인코딩 | UTF-8 |
| 직렬화 방식 | Protobuf (`proto/*.proto`) |
| 암호화 | 없음 (출시 전 TLS 검토. 도입해도 패킷 구조는 변경 없음) |

## 2. 패킷 헤더

```
[uint32 bodyLen][uint16 packetId][body]
```

| 필드 | 크기 | 설명 |
|---|---|---|
| bodyLen | 4byte | body 길이 (헤더 제외). 본문이 없으면 0 |
| packetId | 2byte | 3장 패킷 ID |
| body | bodyLen | packetId에 해당하는 Protobuf 메시지 직렬화 결과 (1패킷 = 1메시지) |

- 헤더는 6byte 고정, 패딩 없음. 구조체를 통째로 복사하지 말고 필드별로 읽고 쓴다.
- 모든 정수 필드는 리틀엔디언.
- body 최대 길이는 65536byte. 넘으면 받는 쪽이 즉시 연결을 끊는다.

### 수신 처리 규칙 (양쪽 공통)

TCP는 패킷 경계를 보장하지 않는다. 한 번의 읽기에 패킷 일부나 여러 패킷이 함께 올 수 있다.

1. 헤더 6byte를 다 받을 때까지 기다린다.
2. bodyLen이 최대값을 넘으면 연결을 끊는다.
3. bodyLen만큼 다 받을 때까지 기다린다.
4. packetId로 메시지 타입을 찾아 파싱한다.
   - 모르는 packetId: 로그를 남기고 무시한다 (버전 차이로 바로 끊기지 않게).
   - 파싱 실패: 연결을 끊는다.

## 2-1. Protobuf 코드 생성

| | 서버 (C++) | 클라이언트 (C#) |
|---|---|---|
| 원본 | `proto/*.proto` | `proto/*.proto` |
| 생성 방법 | CMake 빌드 시 자동 생성 | `client/Tools/gen_proto.ps1` 수동 실행 |
| 생성 위치 | `server/build/` (커밋 안 함) | `client/Assets/Scripts/Protocol/Generated/` (커밋함) |

`.proto` 파일 구성:

| 파일 | 내용 |
|---|---|
| `proto/common.proto` | `PacketId`(3장), `ErrorCode`(5장) 등 여러 영역이 함께 쓰는 정의 |
| `proto/<영역>.proto` | 영역별 메시지 (예: `login.proto`) |

- 모든 파일은 `syntax = "proto3"`, `package boardgame`, `option csharp_namespace = "Boardgame.Protocol"`을 쓴다.
- `.proto`를 바꾸면 이 문서 변경 이력에 기록하고 바로 push한다. 클라이언트는 pull 후 C# 코드를 다시 생성한다.
- 양쪽 protoc / 런타임(libprotobuf, Google.Protobuf) 메이저 버전을 맞춘다.

## 3. 패킷 ID 목록

방향: `C→S` 클라이언트에서 서버로, `S→C` 서버에서 클라이언트로

| 규칙 | 내용 |
|---|---|
| ID 0 | 사용하지 않음 (잘못된 값 검출용) |
| 이름 | `영역 + 동작 + 종류`, PascalCase. 종류는 아래 접미사 중 하나 (예: `LoginReq`, `RoomCreateRes`, `LobbyChatNtf`) |
| 기준 | ID 번호와 이름은 이 표가 기준이다. 코드에서는 `.proto`의 `PacketId` enum으로 정의하고, 이 표와 항상 일치시킨다 |

| 접미사 | 뜻 | 방향 |
|---|---|---|
| `Req` | 요청 | C→S |
| `Res` | 요청에 대한 응답 | S→C |
| `Ntf` | 요청 없이 서버가 보내는 알림 | S→C |

`.proto` enum 값 이름 규칙:

- 모든 enum 값 앞에 그 enum 이름을 대문자 스네이크로 붙인다 (예: `PacketId` → `PACKET_ID_LOGIN_REQ`, `ErrorCode` → `ERROR_CODE_NONE`).
  같은 패키지의 enum 값 이름은 C++ 규칙상 서로 겹칠 수 없기 때문이다. C# 생성 코드에서는 접두사가 자동으로 빠진다 (`PacketId.LoginReq`).
- `PacketId` 값 이름은 패킷 이름에서 그대로 만든다: `LoginReq` → `PACKET_ID_LOGIN_REQ`.
- 0번 값은 `<접두사>_NONE`으로 둔다 (예: `PACKET_ID_NONE = 0`).

| ID 대역 | 용도 |
|---|---|
| `0x0001` ~ `0x00FF` | 접속 / 시스템 |
| `0x0100` ~ `0x01FF` | 로비 |
| `0x0200` ~ `0x02FF` | 방 |
| `0x1000` ~ | 게임별 (게임마다 `0x0100`씩 할당) |

| ID | 이름 | 방향 | 설명 |
|---|---|---|---|
| 0x0001 | LoginReq | C→S | 닉네임으로 입장 요청 |
| 0x0002 | LoginRes | S→C | 입장 결과 |

## 4. 패킷 상세

패킷마다 `### 이름 — ID, 방향` 제목 아래 필드 표와 처리 내용을 추가한다.

### LoginReq — ID 0x0001, C→S (`login.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| nickname | string | 입장할 닉네임. 규칙은 docs/screens.md "닉네임 입력" 참고 |

응답: LoginRes

서버 처리 순서:

1. 이미 로그인한 연결이면 `ALREADY_LOGGED_IN`
2. 닉네임 규칙 위반이면 `NICKNAME_INVALID`
3. 접속 중인 닉네임과 같으면 `NICKNAME_DUPLICATE` (영문 대소문자 구분)
4. 모두 통과하면 `NONE`으로 응답하고 로그인 상태가 된다

### LoginRes — ID 0x0002, S→C (`login.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| result | ErrorCode | `NONE`이면 입장 성공. 실패해도 연결은 유지되며 다시 LoginReq를 보낼 수 있다 |

## 5. 에러 코드

| 코드 | 이름 | 설명 |
|---|---|---|
| 0 | NONE | 성공 (에러 없음) |
| 1 | NICKNAME_INVALID | 닉네임 규칙 위반 |
| 2 | NICKNAME_DUPLICATE | 접속 중인 닉네임과 중복 |
| 3 | ALREADY_LOGGED_IN | 이미 로그인한 연결에서 다시 LoginReq를 보냄 |

`.proto`에서는 `ERROR_CODE_` 접두사를 붙인다 (예: `ERROR_CODE_NICKNAME_INVALID`).

## 변경 이력

최신 항목을 위에 추가한다.

| 날짜 | 변경 내용 | 영향 받는 쪽 |
|---|---|---|
| 2026-12-10 | 닉네임 규칙 참조 위치를 README에서 docs/screens.md로 수정 (common.proto 주석 포함). 프로토콜 변경 없음 | 클라이언트 (C# 재생성 시 주석만 변경) |
| 2026-12-09 | 첫 `.proto` 추가 (`common.proto`, `login.proto`): LoginReq/LoginRes, PacketId, ErrorCode. 에러 코드 0번 이름을 `OK`에서 `NONE`으로 변경 | 서버, 클라이언트 |
| 2026-12-09 | 패킷 이름 규칙을 `C_`/`S_` 접두사에서 `영역+동작+Req/Res/Ntf`(PascalCase)로 변경. 패킷 ID는 `.proto`의 `PacketId` enum으로 정의, enum 값 이름 규칙(enum 이름 접두사) 추가 | 서버, 클라이언트 |
| 2026-12-09 | 패킷 헤더 A안 확정 (`[uint32 bodyLen][uint16 packetId][body]`, 리틀엔디언, 본문 최대 64KB). 포트 18010 확정. 수신 처리 규칙, 패킷 ID 규칙/대역, 암호화 방침(현재 없음) 추가 | 서버, 클라이언트 |
| 2026-12-08 | 전송 방식 TCP, 직렬화 Protobuf 확정 (README 기준과 일치). 패킷 헤더는 미정으로 변경하고 후보 A/B 기록. Protobuf 코드 생성 방식(2-1장) 추가 | 서버, 클라이언트 |
| 2026-12-08 | 모노레포(boardgame)로 이전, 문서 위치 `shared/PROTOCOL.md`로 통일. 프로토콜 내용 변경 없음 | - |
| 2026-12-06 | 문서 생성 (틀만 작성, 패킷 정의 없음) | - |

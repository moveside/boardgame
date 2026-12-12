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
| `proto/common.proto` | `PacketId`(3장), `ErrorCode`(5장), `GameType`(6장) 등 여러 영역이 함께 쓰는 정의 |
| `proto/<영역>.proto` | 영역별 메시지 (예: `login.proto`, `lobby.proto`) |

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
| `0x1000` ~ `0x10FF` | 포인트오목 |

| ID | 이름 | 방향 | 설명 |
|---|---|---|---|
| 0x0001 | LoginReq | C→S | 닉네임으로 입장 요청 |
| 0x0002 | LoginRes | S→C | 입장 결과 |
| 0x0101 | RoomListReq | C→S | 방 목록 요청 |
| 0x0102 | RoomListRes | S→C | 방 목록 |
| 0x0103 | RoomCreateReq | C→S | 방 만들기 요청 |
| 0x0104 | RoomCreateRes | S→C | 방 만들기 결과 |
| 0x0105 | RoomJoinReq | C→S | 방 참가 요청 |
| 0x0106 | RoomJoinRes | S→C | 방 참가 결과 |
| 0x0201 | RoomLeaveReq | C→S | 방 나가기 요청 |
| 0x0202 | RoomLeaveRes | S→C | 방 나가기 결과 |
| 0x0203 | RoomJoinNtf | S→C | 다른 사람이 방에 들어옴 |
| 0x0204 | RoomLeaveNtf | S→C | 방장이 아닌 사람이 방에서 나감 |
| 0x0205 | RoomCloseNtf | S→C | 방장이 나가서 방이 없어짐 |
| 0x0206 | GameStartReq | C→S | 게임 시작 요청 (방장) |
| 0x0207 | GameStartRes | S→C | 게임 시작 결과 |
| 0x1001 | PointOmokStartNtf | S→C | 포인트오목 시작 |
| 0x1002 | PointOmokTurnNtf | S→C | 턴 시작 (칸 선택 차례) |
| 0x1003 | PointOmokSelectReq | C→S | 칸 선택 |
| 0x1004 | PointOmokSelectRes | S→C | 칸 선택 결과 |
| 0x1005 | PointOmokSelectNtf | S→C | 고른 칸 공개 (포인트 제시 차례) |
| 0x1006 | PointOmokBidReq | C→S | 포인트 제시 |
| 0x1007 | PointOmokBidRes | S→C | 포인트 제시 결과 |
| 0x1008 | PointOmokResultNtf | S→C | 턴 결과 (놓인 돌) |
| 0x1009 | PointOmokEndNtf | S→C | 포인트오목 종료 |

## 4. 패킷 상세

패킷마다 `### 이름 — ID, 방향` 제목 아래 필드 표와 처리 내용을 추가한다.
여러 패킷이 같이 쓰는 메시지는 `### 메시지 이름 (파일)` 제목으로 따로 적는다.

공통 처리 규칙:

- LoginReq 말고 모든 요청은 로그인한 연결에서만 처리한다.
  로그인 전에 보내면 그 요청의 응답(Res)을 `result = NOT_LOGGED_IN`으로 보내고, 연결은 유지한다.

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

### RoomInfo (`lobby.proto`)

방 하나의 정보. RoomListRes, RoomCreateRes, RoomJoinRes에 쓴다.

| 필드 | 타입 | 설명 |
|---|---|---|
| room_id | uint32 | 방 번호. 서버가 1부터 매기고, 서버가 켜져 있는 동안 다시 쓰지 않는다 |
| title | string | 방 제목. 규칙은 docs/screens.md "방 제목 규칙" 참고 |
| game_type | GameType | 게임 종류 (6장) |
| host_nickname | string | 방장 닉네임 |
| player_count | uint32 | 지금 방에 있는 인원 (방장 포함) |
| max_players | uint32 | 최대 인원. 게임 종류로 정해진다 (6장) |
| state | RoomState | `WAITING`(대기 중), `PLAYING`(게임 중) |

`RoomState` 값: `ROOM_STATE_NONE = 0`(쓰지 않음), `ROOM_STATE_WAITING = 1`, `ROOM_STATE_PLAYING = 2`

방이 없어지는 경우:

- 방장이 방을 나가거나 연결이 끊기면 방이 없어진다. 남은 사람은 모두 방에서 나온 상태가 되고 RoomCloseNtf를 받는다.

### RoomListReq — ID 0x0101, C→S (`lobby.proto`)

필드 없음. 로비에 들어올 때, 새로고침 버튼을 누를 때 보낸다.

응답: RoomListRes

서버 처리 순서:

1. 로그인 전이면 `NOT_LOGGED_IN`
2. 아니면 `NONE`으로 지금 있는 모든 방을 보낸다. 방 안에 있는 연결도 받을 수 있다

### RoomListRes — ID 0x0102, S→C (`lobby.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| result | ErrorCode | `NONE`이면 성공 |
| rooms | repeated RoomInfo | 방 목록. 최근에 만든 방(room_id가 큰 방)이 앞. `result`가 `NONE`이 아니면 비어 있다 |

### RoomCreateReq — ID 0x0103, C→S (`lobby.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| title | string | 방 제목. 규칙은 docs/screens.md "방 제목 규칙" 참고 |
| game_type | GameType | 플레이할 게임 종류 (6장) |

응답: RoomCreateRes

서버 처리 순서:

1. 로그인 전이면 `NOT_LOGGED_IN`
2. 이미 방에 있으면 `ALREADY_IN_ROOM`
3. 방 제목 규칙 위반이면 `ROOM_TITLE_INVALID`
4. `game_type`이 `NONE`이거나 6장에 없는 값이면 `GAME_TYPE_INVALID`
5. 모두 통과하면 방을 만들고 `NONE`으로 응답한다. 요청한 연결이 방장으로 그 방에 들어간다

### RoomCreateRes — ID 0x0104, S→C (`lobby.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| result | ErrorCode | `NONE`이면 방 만들기 성공. 실패해도 연결은 유지되며 다시 보낼 수 있다 |
| room | RoomInfo | 만든 방 정보. `result`가 `NONE`일 때만 채운다 |

### RoomJoinReq — ID 0x0105, C→S (`lobby.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| room_id | uint32 | 들어갈 방 번호 (RoomInfo의 room_id) |

응답: RoomJoinRes

서버 처리 순서:

1. 로그인 전이면 `NOT_LOGGED_IN`
2. 이미 방에 있으면 `ALREADY_IN_ROOM`
3. 방이 없으면 `ROOM_NOT_FOUND`
4. 게임 중이면 `ROOM_PLAYING` (인원도 가득 차 있을 때가 많으므로 더 정확한 이유를 먼저 판정한다)
5. 인원이 가득 찼으면 `ROOM_FULL`
6. 모두 통과하면 방에 넣고 `NONE`으로 응답한다. 이미 방에 있던 사람들에게는 RoomJoinNtf를 보낸다

### RoomJoinRes — ID 0x0106, S→C (`lobby.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| result | ErrorCode | `NONE`이면 방 참가 성공. 실패해도 연결은 유지되며 다시 보낼 수 있다 |
| room | RoomInfo | 들어간 방 정보 (본인이 들어간 뒤의 인원). `result`가 `NONE`일 때만 채운다 |
| member_nicknames | repeated string | 방에 있는 사람의 닉네임. 들어온 순서(방장이 맨 앞), 본인 포함. `result`가 `NONE`이 아니면 비어 있다 |

### RoomLeaveReq — ID 0x0201, C→S (`room.proto`)

필드 없음.

응답: RoomLeaveRes

서버 처리 순서:

1. 로그인 전이면 `NOT_LOGGED_IN`
2. 방에 없으면 `NOT_IN_ROOM`
3. 모두 통과하면 방에서 빼고 `NONE`으로 응답한다. 남은 사람에게는 아래 알림을 보낸다

| 나간 사람 | 남은 사람이 받는 알림 |
|---|---|
| 방장이 아닌 사람 | RoomLeaveNtf |
| 방장 | RoomCloseNtf (방이 없어진다) |

방에 있는 연결이 끊겼을 때도 남은 사람에게 같은 알림을 보낸다.

게임 중에 나가거나 연결이 끊기면 남은 사람은 게임별 종료 알림(예: PointOmokEndNtf)을 먼저 받고,
이어서 위 표의 알림을 받는다. 나간 본인은 종료 알림을 받지 않는다.

### RoomLeaveRes — ID 0x0202, S→C (`room.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| result | ErrorCode | `NONE`이면 방 나가기 성공 |

- 방장과 다른 사람이 거의 동시에 나가면, 다른 사람은 RoomCloseNtf를 먼저 받고 `NOT_IN_ROOM` 응답을 받을 수 있다.
  클라이언트는 `NOT_IN_ROOM`도 방에서 나온 것으로 보고 로비로 돌아간다.

### RoomJoinNtf — ID 0x0203, S→C (`room.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| nickname | string | 들어온 사람의 닉네임 |

이미 방에 있던 사람들에게 보낸다. 들어온 본인은 RoomJoinRes를 받으므로 받지 않는다.

### RoomLeaveNtf — ID 0x0204, S→C (`room.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| nickname | string | 나간 사람의 닉네임 |

방장이 아닌 사람이 나가거나 연결이 끊기면 남은 사람들에게 보낸다.

### RoomCloseNtf — ID 0x0205, S→C (`room.proto`)

필드 없음. 방장이 나가거나 연결이 끊겨 방이 없어지면 남은 사람들에게 보낸다.
받은 사람은 이미 방에서 나온 상태이므로 RoomLeaveReq를 보내지 않고 로비로 돌아간다.

### GameStartReq — ID 0x0206, C→S (`room.proto`)

필드 없음. 방장이 시작 버튼을 누를 때 보낸다. 게임이 끝난 뒤의 재대결도 같은 요청을 쓴다.

응답: GameStartRes

서버 처리 순서:

1. 로그인 전이면 `NOT_LOGGED_IN`
2. 방에 없으면 `NOT_IN_ROOM`
3. 방장이 아니면 `NOT_HOST`
4. 이미 게임 중이면 `ROOM_PLAYING`
5. 시작 인원(6장)보다 적으면 `NOT_ENOUGH_PLAYERS`
6. 모두 통과하면 방 상태를 `PLAYING`으로 바꾸고 `NONE`으로 응답한다.
   이어서 방에 있는 모든 사람에게 게임별 시작 알림을 보낸다 (포인트오목은 PointOmokStartNtf)

- 게임이 끝나면 방 상태는 바로 `WAITING`이 된다. 결과 화면을 닫았다고 알리는 패킷은 없다.
  상대가 아직 결과를 보고 있어도 방장은 다시 시작할 수 있고, 시작 알림을 받은 사람은 새 게임으로 넘어간다.

### GameStartRes — ID 0x0207, S→C (`room.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| result | ErrorCode | `NONE`이면 게임 시작 성공 |

### 포인트오목 진행 (`point_omok.proto`)

규칙은 docs/games/point-omok.md 참고. 아래 순서로 주고받는다.

| 단계 | 패킷 |
|---|---|
| 시작 | 두 사람에게 PointOmokStartNtf, 이어서 첫 PointOmokTurnNtf |
| 칸 선택 | 선이 PointOmokSelectReq → PointOmokSelectRes, 이어서 두 사람에게 PointOmokSelectNtf |
| 포인트 제시 | 두 사람이 각자 PointOmokBidReq → PointOmokBidRes |
| 턴 결과 | 둘 다 제시하면 두 사람에게 PointOmokResultNtf, 이어서 다음 PointOmokTurnNtf 또는 PointOmokEndNtf |

- 요청한 사람은 항상 응답(Res)을 먼저 받고 그다음 알림(Ntf)을 받는다.
- 제한 시간은 서버가 잰다. 시간은 TurnNtf, SelectNtf의 `time_limit_seconds`로 알리고,
  서버는 전송 지연을 고려해 1초 더 기다린 뒤 시간 초과로 처리한다.
- 시간이 지나면 서버가 대신 고르거나 걸고, 요청이 있었을 때와 같은 알림을 보낸다. Res는 보내지 않는다.
  시간 초과였는지는 알리지 않는다.
- 시간 초과와 거의 동시에 보낸 요청은 `GAME_PHASE_INVALID`를 받을 수 있다.
  클라이언트는 오류로 표시하지 않고 이어서 오는 알림을 따른다.
- 상대의 포인트(가진 것, 건 것)와 포인트가 같았는지는 어떤 패킷에도 넣지 않는다.

`PointOmokStone` 값: `POINT_OMOK_STONE_NONE = 0`, `POINT_OMOK_STONE_BLACK = 1`(첫 선), `POINT_OMOK_STONE_WHITE = 2`

`PointOmokEndReason` 값: `POINT_OMOK_END_REASON_NONE = 0`(쓰지 않음), `POINT_OMOK_END_REASON_FIVE = 1`(오목),
`POINT_OMOK_END_REASON_NO_SPACE = 2`(이어진 빈칸 3개가 없어 무승부), `POINT_OMOK_END_REASON_OPPONENT_LEFT = 3`(상대가 나가거나 연결이 끊김)

### PointOmokCell, PointOmokLine (`point_omok.proto`)

| 메시지 | 필드 | 타입 | 설명 |
|---|---|---|---|
| PointOmokCell | x | uint32 | 0~18. 왼쪽 위가 (0, 0)이고 오른쪽으로 커진다 |
| PointOmokCell | y | uint32 | 0~18. 아래쪽으로 커진다 |
| PointOmokLine | cells | repeated PointOmokCell | 오목이 된 줄의 5칸. 한쪽 끝부터 차례로 |

### PointOmokStartNtf — ID 0x1001, S→C (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| my_stone | PointOmokStone | 받는 사람의 돌 색. 서버가 무작위로 정한 첫 선이 흑이다 |
| opponent_nickname | string | 상대 닉네임 |

### PointOmokTurnNtf — ID 0x1002, S→C (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| turn | uint32 | 턴 번호. 1부터 매긴다 |
| selector | PointOmokStone | 이번 턴의 선 |
| my_points | uint32 | 받는 사람이 이번 턴에 가진 포인트 |
| time_limit_seconds | uint32 | 칸 선택 제한 시간 (초) |

### PointOmokSelectReq — ID 0x1003, C→S (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| turn | uint32 | 받은 PointOmokTurnNtf의 turn |
| cells | repeated PointOmokCell | 고른 칸 3개. 순서는 상관없다 |

응답: PointOmokSelectRes

서버 처리 순서:

1. 로그인 전이면 `NOT_LOGGED_IN`
2. 방에 없으면 `NOT_IN_ROOM`
3. 방에서 포인트오목을 하고 있지 않으면 `GAME_NOT_PLAYING`
4. `turn`이 지금 턴이 아니거나 칸 선택 단계가 아니면 `GAME_PHASE_INVALID` (이미 고른 경우 포함)
5. 이번 턴의 선이 아니면 `NOT_SELECTOR`
6. 칸이 3개가 아니거나, 판 밖이거나, 돌이 있거나, 한 방향으로 서로 붙어 있지 않으면 `CELL_INVALID`
7. 모두 통과하면 `NONE`으로 응답하고 두 사람에게 PointOmokSelectNtf를 보낸다

### PointOmokSelectRes — ID 0x1004, S→C (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| result | ErrorCode | `NONE`이면 칸 선택 성공. `CELL_INVALID`면 제한 시간 안에 다시 보낼 수 있다 |

### PointOmokSelectNtf — ID 0x1005, S→C (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| turn | uint32 | 턴 번호 |
| cells | repeated PointOmokCell | 고른 칸 3개 |
| time_limit_seconds | uint32 | 포인트 제시 제한 시간 (초) |

### PointOmokBidReq — ID 0x1006, C→S (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| turn | uint32 | 받은 PointOmokSelectNtf의 turn |
| points | repeated uint32 | 칸마다 건 포인트 3개. PointOmokSelectNtf의 cells와 같은 순서 |

응답: PointOmokBidRes

서버 처리 순서:

1. 로그인 전이면 `NOT_LOGGED_IN`
2. 방에 없으면 `NOT_IN_ROOM`
3. 방에서 포인트오목을 하고 있지 않으면 `GAME_NOT_PLAYING`
4. `turn`이 지금 턴이 아니거나, 포인트 제시 단계가 아니거나, 이미 제시했으면 `GAME_PHASE_INVALID`
5. 포인트가 3개가 아니거나, 1보다 작은 값이 있거나, 합계가 가진 포인트를 넘으면 `POINT_INVALID`
6. 모두 통과하면 `NONE`으로 응답한다. 두 사람이 모두 제시했으면 PointOmokResultNtf를 보낸다

### PointOmokBidRes — ID 0x1007, S→C (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| result | ErrorCode | `NONE`이면 포인트 제시 성공. `POINT_INVALID`면 제한 시간 안에 다시 보낼 수 있다 |

### PointOmokResultNtf — ID 0x1008, S→C (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| turn | uint32 | 턴 번호 |
| stones | repeated PointOmokStone | 놓인 돌 3개. PointOmokSelectNtf의 cells와 같은 순서 |

### PointOmokEndNtf — ID 0x1009, S→C (`point_omok.proto`)

| 필드 | 타입 | 설명 |
|---|---|---|
| winner | PointOmokStone | 이긴 돌 색. 무승부면 `NONE` |
| reason | PointOmokEndReason | 끝난 이유 |
| lines | repeated PointOmokLine | 오목이 된 모든 줄 (두 색 모두). `reason`이 `FIVE`일 때만 채운다 |

결과를 본 뒤의 화면 이동은 docs/screens.md 4장 참고. `OPPONENT_LEFT`면 이어서 RoomLeaveNtf나 RoomCloseNtf가 온다.
RoomCloseNtf가 와도 결과를 먼저 보여 준 뒤 로비로 돌아간다.

## 5. 에러 코드

0은 성공, 에러는 10001부터 차례로 매긴다.

| 코드 | 이름 | 설명 |
|---|---|---|
| 0 | NONE | 성공 (에러 없음) |
| 10001 | NICKNAME_INVALID | 닉네임 규칙 위반 |
| 10002 | NICKNAME_DUPLICATE | 접속 중인 닉네임과 중복 |
| 10003 | ALREADY_LOGGED_IN | 이미 로그인한 연결에서 다시 LoginReq를 보냄 |
| 10004 | NOT_LOGGED_IN | 로그인 전에 로그인이 필요한 요청을 보냄 |
| 10005 | ALREADY_IN_ROOM | 이미 방에 있는데 방 만들기나 방 참가를 요청함 |
| 10006 | ROOM_TITLE_INVALID | 방 제목 규칙 위반 |
| 10007 | GAME_TYPE_INVALID | 없는 게임 종류 (`NONE` 포함) |
| 10008 | ROOM_NOT_FOUND | 없는 방에 참가를 요청함 (이미 없어진 방 포함) |
| 10009 | ROOM_PLAYING | 게임 중인 방에 참가를 요청하거나, 게임 중에 다시 게임 시작을 요청함 |
| 10010 | ROOM_FULL | 인원이 가득 찬 방에 참가를 요청함 |
| 10011 | NOT_IN_ROOM | 방에 없는데 방 안에서 하는 요청(방 나가기, 게임 시작, 게임 요청)을 보냄 |
| 10012 | NOT_HOST | 방장이 아닌데 방장만 하는 요청(게임 시작)을 보냄 |
| 10013 | NOT_ENOUGH_PLAYERS | 게임을 시작할 인원이 모자람 |
| 10014 | GAME_NOT_PLAYING | 그 게임을 하고 있지 않은데 게임 요청을 보냄 |
| 10015 | GAME_PHASE_INVALID | 지금 단계에서 받지 않는 요청을 보냄 (지난 턴, 이미 제출함) |
| 10016 | NOT_SELECTOR | 이번 턴의 선이 아닌데 칸 선택을 보냄 |
| 10017 | CELL_INVALID | 고를 수 없는 칸 |
| 10018 | POINT_INVALID | 걸 수 없는 포인트 |

`.proto`에서는 `ERROR_CODE_` 접두사를 붙인다 (예: `ERROR_CODE_NICKNAME_INVALID`).

## 6. 게임 종류

`common.proto`의 `GameType`. README "게임 목록"과 맞춘다.

| 값 | 이름 | 게임 | 시작 인원 | 최대 인원 |
|---|---|---|---|---|
| 0 | NONE | 쓰지 않음 (잘못된 값 검출용) | - | - |
| 1 | POINT_OMOK | 포인트오목 | 2 | 2 |

`.proto`에서는 `GAME_TYPE_` 접두사를 붙인다 (예: `GAME_TYPE_POINT_OMOK`).

## 변경 이력

최신 항목을 위에 추가한다.

| 날짜 | 변경 내용 | 영향 받는 쪽 |
|---|---|---|
| 2026-12-12 | 게임 시작(GameStartReq/Res, 0x0206~0x0207)과 포인트오목 진행 패킷(PointOmok*, 0x1001~0x1009) 추가 (`point_omok.proto` 새 파일). 에러 코드 NOT_HOST~POINT_INVALID(10012~10018) 추가, ROOM_PLAYING을 게임 중 시작 요청에도 사용. 게임 중에 나가면 게임 종료 알림 뒤에 기존 방 알림을 보내도록 확정 | 서버, 클라이언트 (C# 재생성 필요) |
| 2026-12-12 | 방 참가(RoomJoinReq/Res, 0x0105~0x0106), 방 나가기(RoomLeaveReq/Res, 0x0201~0x0202), 방 알림(RoomJoinNtf, RoomLeaveNtf, RoomCloseNtf, 0x0203~0x0205) 추가 (`room.proto` 새 파일). 에러 코드 ROOM_NOT_FOUND·ROOM_PLAYING·ROOM_FULL·NOT_IN_ROOM(10008~10011) 추가. 방장이 나가면 남은 사람에게 RoomCloseNtf를 보내도록 확정 | 서버, 클라이언트 (C# 재생성 필요) |
| 2026-12-12 | 방 목록(RoomListReq/Res, 0x0101~0x0102), 방 만들기(RoomCreateReq/Res, 0x0103~0x0104) 추가 (`lobby.proto` 새 파일: RoomInfo, RoomState). `GameType` 추가(6장). 에러 코드 번호를 10001부터로 변경 (기존 1~3 → 10001~10003), NOT_LOGGED_IN·ALREADY_IN_ROOM·ROOM_TITLE_INVALID·GAME_TYPE_INVALID 추가. 로그인 전 요청 처리 규칙(4장 공통 처리 규칙) 추가 | 서버, 클라이언트 (C# 재생성 필요. 에러 코드는 이름으로만 비교하면 코드 수정 없음) |
| 2026-12-10 | 닉네임 규칙 참조 위치를 README에서 docs/screens.md로 수정 (common.proto 주석 포함). 프로토콜 변경 없음 | 클라이언트 (C# 재생성 시 주석만 변경) |
| 2026-12-09 | 첫 `.proto` 추가 (`common.proto`, `login.proto`): LoginReq/LoginRes, PacketId, ErrorCode. 에러 코드 0번 이름을 `OK`에서 `NONE`으로 변경 | 서버, 클라이언트 |
| 2026-12-09 | 패킷 이름 규칙을 `C_`/`S_` 접두사에서 `영역+동작+Req/Res/Ntf`(PascalCase)로 변경. 패킷 ID는 `.proto`의 `PacketId` enum으로 정의, enum 값 이름 규칙(enum 이름 접두사) 추가 | 서버, 클라이언트 |
| 2026-12-09 | 패킷 헤더 A안 확정 (`[uint32 bodyLen][uint16 packetId][body]`, 리틀엔디언, 본문 최대 64KB). 포트 18010 확정. 수신 처리 규칙, 패킷 ID 규칙/대역, 암호화 방침(현재 없음) 추가 | 서버, 클라이언트 |
| 2026-12-08 | 전송 방식 TCP, 직렬화 Protobuf 확정 (README 기준과 일치). 패킷 헤더는 미정으로 변경하고 후보 A/B 기록. Protobuf 코드 생성 방식(2-1장) 추가 | 서버, 클라이언트 |
| 2026-12-08 | 모노레포(boardgame)로 이전, 문서 위치 `shared/PROTOCOL.md`로 통일. 프로토콜 내용 변경 없음 | - |
| 2026-12-06 | 문서 생성 (틀만 작성, 패킷 정의 없음) | - |

#!/usr/bin/env python3
"""boardgame 서버 테스트 클라이언트 (표준 라이브러리만 사용).

패킷 형식은 shared/PROTOCOL.md 2장: [uint32 bodyLen][uint16 packetId][body], 리틀엔디언.

사용법 (서버를 먼저 실행한 뒤, 레포 최상위에서):
    python3 server/tools/test_client.py framing                  # 패킷 나누기/합치기, 크기 제한
    python3 server/tools/test_client.py dispatch                 # packetId별 분배, 파싱 실패
    python3 server/tools/test_client.py login                    # 로그인 처리, 닉네임 규칙
    python3 server/tools/test_client.py room                     # 방 목록, 방 만들기, 방 제목 규칙
    python3 server/tools/test_client.py framing dispatch login room   # 여러 묶음을 차례로 실행

클라이언트가 직접 확인할 수 있는 것(연결 유지/끊김, 응답 결과 코드)은 PASS/FAIL로 표시한다.
서버가 어떻게 해석했는지는 "서버 로그 기대값"과 서버 출력을 비교한다.
"""

import argparse
import socket
import struct
import sys
import time
import unicodedata
from dataclasses import dataclass

HEADER = struct.Struct("<IH")  # bodyLen(uint32), packetId(uint16)
MAX_BODY_SIZE = 65536

# PacketId. PROTOCOL.md 3장과 일치시킨다.
PACKET_ID_LOGIN_REQ = 0x0001
PACKET_ID_LOGIN_RES = 0x0002
PACKET_ID_ROOM_LIST_REQ = 0x0101
PACKET_ID_ROOM_LIST_RES = 0x0102
PACKET_ID_ROOM_CREATE_REQ = 0x0103
PACKET_ID_ROOM_CREATE_RES = 0x0104
PACKET_ID_UNUSED = 0x7FFF  # 테스트용. 정의되지 않은 ID

# ErrorCode. PROTOCOL.md 5장과 일치시킨다.
ERROR_NAMES = {
    0: "NONE",
    10001: "NICKNAME_INVALID",
    10002: "NICKNAME_DUPLICATE",
    10003: "ALREADY_LOGGED_IN",
    10004: "NOT_LOGGED_IN",
    10005: "ALREADY_IN_ROOM",
    10006: "ROOM_TITLE_INVALID",
    10007: "GAME_TYPE_INVALID",
}

# GameType. PROTOCOL.md 6장과 일치시킨다.
GAME_TYPE_NONE = 0
GAME_TYPE_POINT_OMOK = 1

# RoomState. PROTOCOL.md 4장 RoomInfo와 일치시킨다.
ROOM_STATE_NAMES = {0: "NONE", 1: "WAITING", 2: "PLAYING"}

# 형식이 깨진 LoginReq: 길이는 5라고 해 놓고 실제 내용은 2byte뿐
LOGIN_REQ_BROKEN = b"\x0a\x05hi"


# ===== 패킷 만들기 / 읽기 =====


def make_packet(packet_id: int, body: bytes = b"") -> bytes:
    return HEADER.pack(len(body), packet_id) + body


def encode_varint(value: int) -> bytes:
    out = bytearray()
    while value >= 0x80:
        out.append((value & 0x7F) | 0x80)
        value >>= 7
    out.append(value)
    return bytes(out)


def decode_varint(data: bytes, pos: int) -> tuple[int, int]:
    """data[pos]부터 varint 하나를 읽어 (값, 다음 위치)를 돌려준다."""
    value = 0
    shift = 0
    while True:
        if pos >= len(data):
            raise ValueError("varint가 중간에 끊김")
        byte = data[pos]
        pos += 1
        value |= (byte & 0x7F) << shift
        if byte < 0x80:
            return value, pos
        shift += 7


# protobuf 필드 직렬화. proto3는 기본값(0, 빈 문자열)인 필드를 보내지 않는다.


def encode_varint_field(number: int, value: int) -> bytes:
    """varint 필드(wire type 0). 태그 = 필드 번호 << 3 | 0."""
    if value == 0:
        return b""
    return encode_varint(number << 3) + encode_varint(value)


def encode_string_field(number: int, value: str | bytes) -> bytes:
    """string 필드(wire type 2). 태그 + 길이(varint) + 내용.

    bytes를 넘기면 UTF-8 인코딩 없이 그대로 넣는다 (잘못된 UTF-8 시험용).
    """
    data = value.encode("utf-8") if isinstance(value, str) else value
    if not data:
        return b""
    return encode_varint(number << 3 | 2) + encode_varint(len(data)) + data


def parse_fields(body: bytes) -> dict[int, list[int | bytes]]:
    """protobuf 메시지를 {필드 번호: 값 목록}으로 읽는다. varint(0)와 length-delimited(2)만 다룬다."""
    fields: dict[int, list[int | bytes]] = {}
    pos = 0
    while pos < len(body):
        tag, pos = decode_varint(body, pos)
        wire_type = tag & 0x07
        if wire_type == 0:
            value, pos = decode_varint(body, pos)
        elif wire_type == 2:
            length, pos = decode_varint(body, pos)
            if length > len(body) - pos:
                raise ValueError("length-delimited 필드가 중간에 끊김")
            value, pos = body[pos : pos + length], pos + length
        else:
            raise ValueError(f"예상하지 못한 wire type: {wire_type}")
        fields.setdefault(tag >> 3, []).append(value)
    return fields


def field_int(fields: dict, number: int) -> int:
    return fields.get(number, [0])[-1]  # 없으면 기본값 0


def field_str(fields: dict, number: int) -> str:
    return fields.get(number, [b""])[-1].decode("utf-8")  # 없으면 기본값 빈 문자열


def error_name(code: int) -> str:
    return ERROR_NAMES.get(code, f"알 수 없는 코드 {code}")


def login_req_body(nickname: str | bytes) -> bytes:
    """LoginReq{nickname = 1} 직렬화."""
    return encode_string_field(1, nickname)


def parse_login_res(body: bytes) -> str:
    """LoginRes body에서 result(필드 1)를 꺼내 이름으로 돌려준다."""
    return error_name(field_int(parse_fields(body), 1))


def room_create_req_body(title: str | bytes, game_type: int) -> bytes:
    """RoomCreateReq{title = 1, game_type = 2} 직렬화."""
    return encode_string_field(1, title) + encode_varint_field(2, game_type)


@dataclass
class RoomInfo:
    room_id: int
    title: str
    game_type: int
    host_nickname: str
    player_count: int
    max_players: int
    state: str


def parse_room_info(body: bytes) -> RoomInfo:
    fields = parse_fields(body)
    return RoomInfo(
        room_id=field_int(fields, 1),
        title=field_str(fields, 2),
        game_type=field_int(fields, 3),
        host_nickname=field_str(fields, 4),
        player_count=field_int(fields, 5),
        max_players=field_int(fields, 6),
        state=ROOM_STATE_NAMES.get(field_int(fields, 7), "알 수 없음"),
    )


def recv_exact(sock: socket.socket, size: int) -> bytes:
    data = bytearray()
    while len(data) < size:
        chunk = sock.recv(size - len(data))
        if not chunk:
            raise ConnectionError("응답을 받기 전에 서버가 연결을 끊음")
        data += chunk
    return bytes(data)


def recv_packet(sock: socket.socket, timeout: float = 1.0) -> tuple[int, bytes]:
    sock.settimeout(timeout)
    body_len, packet_id = HEADER.unpack(recv_exact(sock, HEADER.size))
    return packet_id, recv_exact(sock, body_len)


def recv_expected(sock: socket.socket, packet_id: int, name: str) -> bytes:
    """패킷 하나를 받아 packet_id가 맞으면 body를 돌려준다."""
    got, body = recv_packet(sock)
    if got != packet_id:
        raise RuntimeError(f"{name}가 아닌 패킷을 받음: id=0x{got:04X}")
    return body


def read_login_res(sock: socket.socket) -> str:
    return parse_login_res(recv_expected(sock, PACKET_ID_LOGIN_RES, "LoginRes"))


def login(sock: socket.socket, nickname: str | bytes) -> str:
    """LoginReq를 보내고 LoginRes의 result 이름을 돌려준다."""
    sock.sendall(make_packet(PACKET_ID_LOGIN_REQ, login_req_body(nickname)))
    return read_login_res(sock)


def room_list(sock: socket.socket) -> tuple[str, list[RoomInfo]]:
    """RoomListReq를 보내고 (result 이름, 방 목록)을 돌려준다."""
    sock.sendall(make_packet(PACKET_ID_ROOM_LIST_REQ))
    fields = parse_fields(recv_expected(sock, PACKET_ID_ROOM_LIST_RES, "RoomListRes"))
    return error_name(field_int(fields, 1)), [parse_room_info(b) for b in fields.get(2, [])]


def room_create(
    sock: socket.socket, title: str | bytes, game_type: int = GAME_TYPE_POINT_OMOK
) -> tuple[str, RoomInfo | None]:
    """RoomCreateReq를 보내고 (result 이름, 만든 방 정보 또는 None)을 돌려준다."""
    sock.sendall(make_packet(PACKET_ID_ROOM_CREATE_REQ, room_create_req_body(title, game_type)))
    fields = parse_fields(recv_expected(sock, PACKET_ID_ROOM_CREATE_RES, "RoomCreateRes"))
    room = parse_room_info(fields[2][-1]) if 2 in fields else None
    return error_name(field_int(fields, 1)), room


def connection_state(sock: socket.socket, wait: float) -> str:
    """wait초 동안 서버가 연결을 끊는지 본다. "끊김" 또는 "유지"."""
    sock.settimeout(wait)
    try:
        data = sock.recv(1)
    except socket.timeout:
        return "유지"
    except ConnectionResetError:
        return "끊김"
    if data:
        raise RuntimeError(f"예상하지 못한 수신 데이터: {data!r}")
    return "끊김"


def ignored_log(packet_id: int, body_size: int) -> str:
    return f"모르는 packetId 무시: id=0x{packet_id:04X}, body={body_size}byte"


# ===== 시나리오 실행 도구 =====


class Scenario:
    """시나리오 하나에서 연결을 열고, 결과를 비교하고, 서버 로그 기대값을 모은다."""

    def __init__(self, host: str, port: int):
        self.host = host
        self.port = port
        self.passed = True
        self.expected_logs: list[str] = []
        self._socks: list[socket.socket] = []

    def connect(self) -> socket.socket:
        sock = socket.create_connection((self.host, self.port), timeout=3)
        # 나눠 보내기 시나리오가 실제로 나뉘어 전송되도록 Nagle 알고리즘을 끈다.
        sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        self._socks.append(sock)
        return sock

    def connect_logged_in(self, nickname: str) -> socket.socket:
        """새로 연결해 로그인까지 한다. 준비 단계라 로그인이 실패하면 시나리오를 멈춘다."""
        sock = self.connect()
        result = login(sock, nickname)
        if result != "NONE":
            raise RuntimeError(f"준비 단계 로그인 실패: {nickname!r} → {result}")
        return sock

    def check(self, what: str, actual: str, expected: str) -> None:
        if actual == expected:
            print(f"    PASS  {what}: {actual}")
        else:
            self.fail(f"{what}: {actual} (기대값 {expected})")

    def fail(self, message: str) -> None:
        self.passed = False
        print(f"    FAIL  {message}")

    def expect_open(self, sock: socket.socket) -> None:
        self.check("연결", connection_state(sock, wait=0.3), "유지")

    def expect_closed(self, sock: socket.socket) -> None:
        self.check("연결", connection_state(sock, wait=1.0), "끊김")

    def expect_log(self, line: str) -> None:
        self.expected_logs.append(line)

    def close_all(self) -> None:
        for sock in self._socks:
            sock.close()


# ===== framing 시나리오 =====
# 패킷 경계 처리만 본다. 로그인 로직의 영향을 받지 않도록 정의되지 않은 ID만 쓴다.


def framing_single(s: Scenario):
    sock = s.connect()
    sock.sendall(make_packet(PACKET_ID_UNUSED, bytes(7)))
    s.expect_open(sock)
    s.expect_log(ignored_log(PACKET_ID_UNUSED, 7))


def framing_split(s: Scenario):
    sock = s.connect()
    packet = make_packet(PACKET_ID_UNUSED, bytes(7))
    for chunk in (packet[:3], packet[3:6], packet[6:]):
        sock.sendall(chunk)
        time.sleep(0.2)
    s.expect_open(sock)
    s.expect_log(ignored_log(PACKET_ID_UNUSED, 7))


def framing_concat(s: Scenario):
    sock = s.connect()
    sock.sendall(
        make_packet(PACKET_ID_UNUSED, bytes(7))
        + make_packet(PACKET_ID_UNUSED, bytes(3))
        + make_packet(PACKET_ID_UNUSED)
    )
    s.expect_open(sock)
    for size in (7, 3, 0):
        s.expect_log(ignored_log(PACKET_ID_UNUSED, size))


def framing_empty_body(s: Scenario):
    sock = s.connect()
    sock.sendall(make_packet(PACKET_ID_UNUSED))
    s.expect_open(sock)
    s.expect_log(ignored_log(PACKET_ID_UNUSED, 0))


def framing_max_body(s: Scenario):
    sock = s.connect()
    sock.sendall(make_packet(PACKET_ID_UNUSED, bytes(MAX_BODY_SIZE)))
    s.expect_open(sock)
    s.expect_log(ignored_log(PACKET_ID_UNUSED, MAX_BODY_SIZE))


def framing_too_large(s: Scenario):
    sock = s.connect()
    # 헤더만 보낸다. 서버는 body를 기다리지 않고 바로 끊어야 한다.
    sock.sendall(HEADER.pack(MAX_BODY_SIZE + 1, PACKET_ID_UNUSED))
    s.expect_closed(sock)
    s.expect_log(f"연결 종료 (body 길이 초과: {MAX_BODY_SIZE + 1}byte > {MAX_BODY_SIZE}byte)")


# ===== dispatch 시나리오 =====


def dispatch_login_req(s: Scenario):
    sock = s.connect()
    s.check("LoginRes", login(sock, "hello1"), "NONE")
    s.expect_log('로그인 성공: nickname="hello1"')


def dispatch_unknown_then_login_req(s: Scenario):
    # 모르는 패킷을 무시한 뒤에도 같은 연결에서 다음 패킷을 정상 처리해야 한다.
    sock = s.connect()
    sock.sendall(
        make_packet(PACKET_ID_UNUSED, bytes(3))
        + make_packet(PACKET_ID_LOGIN_REQ, login_req_body("hello2"))
    )
    s.check("LoginRes", read_login_res(sock), "NONE")
    s.expect_log(ignored_log(PACKET_ID_UNUSED, 3))
    s.expect_log('로그인 성공: nickname="hello2"')


def dispatch_login_res_from_client(s: Scenario):
    # LoginRes는 S→C 패킷이라 서버에 처리 함수가 없다.
    sock = s.connect()
    sock.sendall(make_packet(PACKET_ID_LOGIN_RES))
    s.expect_open(sock)
    s.expect_log(ignored_log(PACKET_ID_LOGIN_RES, 0))


def dispatch_broken_login_req(s: Scenario):
    sock = s.connect()
    sock.sendall(make_packet(PACKET_ID_LOGIN_REQ, LOGIN_REQ_BROKEN))
    s.expect_closed(sock)
    s.expect_log(f"연결 종료 (파싱 실패: id=0x0001, body={len(LOGIN_REQ_BROKEN)}byte)")


def dispatch_invalid_utf8(s: Scenario):
    # proto3 string 필드는 파싱할 때 UTF-8을 검사하므로 닉네임 검사 전에 파싱 실패가 된다.
    sock = s.connect()
    body = login_req_body(b"\xff\xfe")
    sock.sendall(make_packet(PACKET_ID_LOGIN_REQ, body))
    s.expect_closed(sock)
    s.expect_log("(stderr) [libprotobuf ERROR ...] String field 'boardgame.LoginReq.nickname' ...")
    s.expect_log(f"연결 종료 (파싱 실패: id=0x0001, body={len(body)}byte)")


# ===== login 시나리오 =====
# 닉네임 규칙은 docs/screens.md 1장. (설명, 닉네임)

VALID_NICKNAMES = [
    ("문서 예시", "김철수"),
    ("문서 예시", "ㅋㅋ용사"),
    ("문서 예시", "player1"),
    ("문서 예시, 폭 12", "가나다라마바"),
    ("최소 2글자", "ab"),
    ("영문 폭 12", "abcdefghijkl"),
    ("혼합 폭 12", "가나다라마ab"),
    ("쌍자음", "ㄲㄲ"),
    ("복합 모음", "ㅘㅘ"),
    ("겹받침", "ㄳㄺ"),
    ("범위 양 끝 가 U+AC00, 힣 U+D7A3", "가힣"),
    ("범위 양 끝 ㄱ U+3131, ㅣ U+3163", "ㄱㅣ"),
]

INVALID_NICKNAMES = [
    ("문서 예시, 한 글자", "김"),
    ("문서 예시, 폭 14", "가나다라마바사"),
    ("문서 예시, 특수문자", "철수!"),
    ("문서 예시, 공백", "철 수"),
    ("빈 값", ""),
    ("영문 한 글자", "a"),
    ("영문 폭 13", "abcdefghijklm"),
    ("혼합 폭 13", "가나다라마바a"),
    ("이모지", "철수\U0001f600"),
    ("전각 숫자", "철수１"),
    ("옛한글 자모 U+3165", "ㅥㅥ"),
    ("분해형(NFD) 한글 '김'", "김"),
]


def login_valid(s: Scenario):
    # 성공하면 그 연결은 로그인 상태가 되므로 닉네임마다 새로 연결한다.
    for note, nickname in VALID_NICKNAMES:
        s.check(f"{nickname!r} ({note})", login(s.connect(), nickname), "NONE")


def login_invalid(s: Scenario):
    # 실패해도 연결이 유지되므로 한 연결에서 차례로 보낸다.
    sock = s.connect()
    for note, nickname in INVALID_NICKNAMES:
        s.check(f"{nickname!r} ({note})", login(sock, nickname), "NICKNAME_INVALID")
    s.expect_open(sock)


def login_duplicate(s: Scenario):
    a, b = s.connect(), s.connect()
    s.check("A 'tester1'", login(a, "tester1"), "NONE")
    s.check("B 'tester1'", login(b, "tester1"), "NICKNAME_DUPLICATE")
    s.check("B 'Tester1' (대소문자만 다름)", login(b, "Tester1"), "NONE")
    a.close()
    time.sleep(0.2)  # 서버가 A의 연결 종료를 처리할 시간
    s.check("A 연결 종료 후 C 'tester1'", login(s.connect(), "tester1"), "NONE")


def login_already_logged_in(s: Scenario):
    sock = s.connect()
    s.check("'hello3'", login(sock, "hello3"), "NONE")
    s.check("같은 연결에서 'hello4'", login(sock, "hello4"), "ALREADY_LOGGED_IN")
    s.check("같은 연결에서 '김' (규칙 위반보다 먼저 판정)", login(sock, "김"), "ALREADY_LOGGED_IN")
    s.expect_open(sock)


def login_retry(s: Scenario):
    sock = s.connect()
    s.check("'김'", login(sock, "김"), "NICKNAME_INVALID")
    s.check("같은 연결에서 '김영희'", login(sock, "김영희"), "NONE")


# ===== room 시나리오 =====
# 방 제목 규칙은 docs/screens.md 2장, 처리 순서는 PROTOCOL.md 4장. (설명, 방 제목)
# 서버가 이전 시나리오의 연결 종료를 처리하기 전에 겹치지 않도록 시나리오마다 닉네임을 다르게 쓴다.

VALID_ROOM_TITLES = [
    ("문서 예시", "오목 한판"),
    ("문서 예시, 특수문자", "초보만 오세요!"),
    ("문서 예시, 최소 2글자", "ab"),
    ("문서 예시, 한글 15글자", "가나다라마바사아자차카타파하가"),
    ("영문 15글자", "abcdefghijklmno"),
    ("특수문자 15글자", "~!@#$%^&*()_+-="),
    ("가운데 연속 공백", "오목  한판"),
    ("자음·모음", "ㅋㅋ ㅎㅇ"),
    ("ASCII 양 끝 ! U+0021, ~ U+007E", "!~"),
    ("한글 범위 양 끝 가, 힣, ㄱ, ㅣ", "가힣ㄱㅣ"),
]

INVALID_ROOM_TITLES = [
    ("문서 예시, 1글자", "a"),
    ("한글 1글자", "김"),
    ("빈 값", ""),
    ("문서 예시, 앞 공백", " 오목"),
    ("뒤 공백", "오목 "),
    ("공백만", "   "),
    ("문서 예시, 이모지", "오목\U0001f600"),
    ("한글 16글자", "가나다라마바사아자차카타파하가나"),
    ("영문 16글자", "abcdefghijklmnop"),
    ("탭", "오목\t한판"),
    ("줄바꿈", "오목\n한판"),
    ("전각 느낌표 U+FF01", "오목！"),
    ("옛한글 자모 U+3165", "ㅥㅥ"),
    ("분해형(NFD) 한글 '김밥'", unicodedata.normalize("NFD", "김밥")),
]


def found(room: RoomInfo, rooms: list[RoomInfo]) -> str:
    return "있음" if any(r.room_id == room.room_id for r in rooms) else "없음"


def room_not_logged_in(s: Scenario):
    sock = s.connect()
    result, rooms = room_list(sock)
    s.check("RoomListRes", result, "NOT_LOGGED_IN")
    s.check("받은 방 개수", str(len(rooms)), "0")
    result, room = room_create(sock, "오목 한판")
    s.check("RoomCreateRes", result, "NOT_LOGGED_IN")
    s.check("받은 방 정보", str(room), "None")
    s.expect_open(sock)
    s.expect_log("방 목록: result=ERROR_CODE_NOT_LOGGED_IN, rooms=0")
    s.expect_log(
        '방 만들기 실패: title="오목 한판", game_type=1, result=ERROR_CODE_NOT_LOGGED_IN'
    )


def room_create_valid(s: Scenario):
    # 성공하면 그 연결은 방에 들어가므로 제목마다 새로 연결한다.
    for index, (note, title) in enumerate(VALID_ROOM_TITLES, start=1):
        sock = s.connect_logged_in(f"rvalid{index}")
        result, room = room_create(sock, title)
        actual = f"{result}, 제목 {room.title!r}" if room else result
        s.check(f"{title!r} ({note})", actual, f"NONE, 제목 {title!r}")


def room_create_invalid_title(s: Scenario):
    # 실패하면 방에 들어가지 않고 연결도 유지되므로 한 연결에서 차례로 보낸다.
    sock = s.connect_logged_in("rinvalid")
    for note, title in INVALID_ROOM_TITLES:
        s.check(f"{title!r} ({note})", room_create(sock, title)[0], "ROOM_TITLE_INVALID")
    s.expect_open(sock)


def room_create_game_type(s: Scenario):
    sock = s.connect_logged_in("rtype")
    s.check("game_type=0 (NONE)", room_create(sock, "오목 한판", GAME_TYPE_NONE)[0],
            "GAME_TYPE_INVALID")
    s.check("game_type=99 (정의되지 않은 값)", room_create(sock, "오목 한판", 99)[0],
            "GAME_TYPE_INVALID")
    s.check("'김' + game_type=99 (제목을 먼저 판정)", room_create(sock, "김", 99)[0],
            "ROOM_TITLE_INVALID")
    s.check("game_type=1 (POINT_OMOK)", room_create(sock, "오목 한판", GAME_TYPE_POINT_OMOK)[0],
            "NONE")
    s.expect_log('방 만들기 실패: title="오목 한판", game_type=0, result=ERROR_CODE_GAME_TYPE_INVALID')
    s.expect_log('방 만들기 실패: title="오목 한판", game_type=99, result=ERROR_CODE_GAME_TYPE_INVALID')


def room_create_info(s: Scenario):
    sock = s.connect_logged_in("rinfo")
    result, room = room_create(sock, "오목 한판")
    s.check("RoomCreateRes", result, "NONE")
    if room is None:
        s.fail("RoomCreateRes에 방 정보가 없음")
        return
    s.check("room_id", "1 이상" if room.room_id >= 1 else str(room.room_id), "1 이상")
    s.check("title", room.title, "오목 한판")
    s.check("game_type", str(room.game_type), str(GAME_TYPE_POINT_OMOK))
    s.check("host_nickname", room.host_nickname, "rinfo")
    s.check("인원", f"{room.player_count}/{room.max_players}", "1/2")
    s.check("state", room.state, "WAITING")
    s.expect_log(
        f'방 만들기 성공: room={room.room_id}, title="오목 한판", game=GAME_TYPE_POINT_OMOK'
        " (방 <개수>개)"
    )


def room_create_already_in_room(s: Scenario):
    sock = s.connect_logged_in("rtwice")
    s.check("첫 방 만들기", room_create(sock, "오목 한판")[0], "NONE")
    s.check("같은 연결에서 다시", room_create(sock, "두번째 방")[0], "ALREADY_IN_ROOM")
    s.check("같은 연결에서 '김' (제목 위반보다 먼저 판정)", room_create(sock, "김")[0],
            "ALREADY_IN_ROOM")
    s.expect_open(sock)


def room_list_order(s: Scenario):
    first, second = s.connect_logged_in("rlist1"), s.connect_logged_in("rlist2")
    viewer = s.connect_logged_in("rlist3")
    _, room_first = room_create(first, "먼저 만든 방")
    _, room_second = room_create(second, "나중에 만든 방")
    if room_first is None or room_second is None:
        s.fail("준비 단계 방 만들기 실패")
        return

    result, rooms = room_list(viewer)
    s.check("로비에서 RoomListRes", result, "NONE")
    s.check("먼저 만든 방", found(room_first, rooms), "있음")
    s.check("나중에 만든 방", found(room_second, rooms), "있음")
    ids = [r.room_id for r in rooms]
    s.check("방 번호 내림차순 (최근 방이 앞)", str(ids == sorted(ids, reverse=True)), "True")
    listed = next((r for r in rooms if r.room_id == room_first.room_id), None)
    s.check("목록의 방 정보 = 만들기 결과", str(listed == room_first), "True")

    result, rooms = room_list(first)
    s.check("방 안에서 RoomListRes", result, "NONE")
    s.check("방 안에서 받은 목록에 자기 방", found(room_first, rooms), "있음")


def room_host_disconnect(s: Scenario):
    host, viewer = s.connect_logged_in("rleave1"), s.connect_logged_in("rleave2")
    _, room = room_create(host, "곧 사라질 방")
    if room is None:
        s.fail("준비 단계 방 만들기 실패")
        return
    s.check("방장 연결 종료 전 목록", found(room, room_list(viewer)[1]), "있음")
    host.close()
    time.sleep(0.2)  # 서버가 방장의 연결 종료를 처리할 시간
    s.check("방장 연결 종료 후 목록", found(room, room_list(viewer)[1]), "없음")
    s.expect_log(f"방장이 나가 방 {room.room_id} 삭제 (방 <개수>개)")


SCENARIOS = {
    "framing": [
        ("정상 패킷 1개", framing_single),
        ("헤더를 3byte씩 나눠 보내기", framing_split),
        ("패킷 3개를 한 번에 보내기", framing_concat),
        ("body 0byte", framing_empty_body),
        (f"body 최대 크기 ({MAX_BODY_SIZE}byte)", framing_max_body),
        (f"body 최대 크기 초과 ({MAX_BODY_SIZE + 1}byte)", framing_too_large),
    ],
    "dispatch": [
        ("LoginReq", dispatch_login_req),
        ("모르는 ID 다음에 LoginReq", dispatch_unknown_then_login_req),
        ("클라이언트가 LoginRes를 보냄", dispatch_login_res_from_client),
        ("형식이 깨진 LoginReq", dispatch_broken_login_req),
        ("UTF-8이 아닌 닉네임", dispatch_invalid_utf8),
    ],
    "login": [
        ("규칙에 맞는 닉네임 (각각 새 연결)", login_valid),
        ("규칙 위반 닉네임 (한 연결에서 차례로)", login_invalid),
        ("중복 닉네임", login_duplicate),
        ("이미 로그인한 연결", login_already_logged_in),
        ("실패 후 재시도", login_retry),
    ],
    "room": [
        ("로그인 전 요청", room_not_logged_in),
        ("규칙에 맞는 방 제목 (각각 새 연결)", room_create_valid),
        ("규칙 위반 방 제목 (한 연결에서 차례로)", room_create_invalid_title),
        ("게임 종류", room_create_game_type),
        ("만든 방 정보", room_create_info),
        ("이미 방에 있는 연결", room_create_already_in_room),
        ("방 목록 순서와 내용", room_list_order),
        ("방장 연결 종료 시 방 삭제", room_host_disconnect),
    ],
}


def run_bundle(bundle: str, host: str, port: int) -> bool:
    print(f"===== {bundle} =====")
    failed = 0
    for index, (name, scenario) in enumerate(SCENARIOS[bundle], start=1):
        print(f"[{index}] {name}")
        s = Scenario(host, port)
        try:
            scenario(s)
        except (OSError, RuntimeError, ValueError) as e:
            s.fail(f"예외 발생: {e!r}")
        finally:
            s.close_all()
        for line in s.expected_logs:
            print(f"      서버 로그 기대값: {line}")
        failed += not s.passed
        time.sleep(0.1)  # 서버 로그가 시나리오별로 섞이지 않게
    total = len(SCENARIOS[bundle])
    print(f"결과: {total - failed}/{total} PASS\n")
    return failed == 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=18010)
    parser.add_argument(
        "bundles", nargs="+", choices=list(SCENARIOS), help="실행할 시나리오 묶음 (여러 개 가능)"
    )
    args = parser.parse_args()

    results = [run_bundle(bundle, args.host, args.port) for bundle in args.bundles]
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""boardgame 서버 테스트 클라이언트 (표준 라이브러리만 사용).

패킷 형식은 shared/PROTOCOL.md 2장: [uint32 bodyLen][uint16 packetId][body], 리틀엔디언.

사용법 (서버를 먼저 실행한 뒤, 레포 최상위에서):
    python3 server/tools/test_client.py framing                  # 패킷 나누기/합치기, 크기 제한
    python3 server/tools/test_client.py dispatch                 # packetId별 분배, 파싱 실패
    python3 server/tools/test_client.py login                    # 로그인 처리, 닉네임 규칙
    python3 server/tools/test_client.py framing dispatch login   # 여러 묶음을 차례로 실행

클라이언트가 직접 확인할 수 있는 것(연결 유지/끊김, 응답 결과 코드)은 PASS/FAIL로 표시한다.
서버가 어떻게 해석했는지는 "서버 로그 기대값"과 서버 출력을 비교한다.
"""

import argparse
import socket
import struct
import sys
import time

HEADER = struct.Struct("<IH")  # bodyLen(uint32), packetId(uint16)
MAX_BODY_SIZE = 65536

PACKET_ID_LOGIN_REQ = 0x0001
PACKET_ID_LOGIN_RES = 0x0002
PACKET_ID_UNUSED = 0x7FFF  # 테스트용. 정의되지 않은 ID

# ErrorCode. PROTOCOL.md 5장과 일치시킨다.
ERROR_NAMES = {0: "NONE", 1: "NICKNAME_INVALID", 2: "NICKNAME_DUPLICATE", 3: "ALREADY_LOGGED_IN"}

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


def login_req_body(nickname: str | bytes) -> bytes:
    """LoginReq{nickname} 직렬화. 필드 1(string): 태그 0x0A + 길이(varint) + 내용.

    bytes를 넘기면 UTF-8 인코딩 없이 그대로 넣는다 (잘못된 UTF-8 시험용).
    """
    data = nickname.encode("utf-8") if isinstance(nickname, str) else nickname
    if not data:
        return b""  # proto3는 기본값(빈 문자열)을 직렬화하지 않는다
    return b"\x0a" + encode_varint(len(data)) + data


def parse_login_res(body: bytes) -> str:
    """LoginRes body에서 result(필드 1, varint)를 꺼내 이름으로 돌려준다."""
    result = 0  # proto3는 기본값(NONE)이면 필드를 보내지 않는다
    pos = 0
    while pos < len(body):
        tag, pos = decode_varint(body, pos)
        if tag & 0x07 != 0:
            raise ValueError(f"LoginRes에 예상하지 못한 wire type: {tag & 0x07}")
        value, pos = decode_varint(body, pos)
        if tag >> 3 == 1:
            result = value
    return ERROR_NAMES.get(result, f"알 수 없는 코드 {result}")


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


def read_login_res(sock: socket.socket) -> str:
    packet_id, body = recv_packet(sock)
    if packet_id != PACKET_ID_LOGIN_RES:
        raise RuntimeError(f"LoginRes가 아닌 패킷을 받음: id=0x{packet_id:04X}")
    return parse_login_res(body)


def login(sock: socket.socket, nickname: str | bytes) -> str:
    """LoginReq를 보내고 LoginRes의 result 이름을 돌려준다."""
    sock.sendall(make_packet(PACKET_ID_LOGIN_REQ, login_req_body(nickname)))
    return read_login_res(sock)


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

#!/usr/bin/env python3
"""boardgame 서버 테스트 클라이언트 (표준 라이브러리만 사용).

패킷 형식은 shared/PROTOCOL.md 2장: [uint32 bodyLen][uint16 packetId][body], 리틀엔디언.

사용법 (서버를 먼저 실행한 뒤, 레포 최상위에서):
    python3 server/tools/test_client.py framing            # 패킷 나누기/합치기, 크기 제한
    python3 server/tools/test_client.py dispatch           # packetId별 분배, 파싱 실패
    python3 server/tools/test_client.py framing dispatch   # 여러 묶음을 차례로 실행

각 시나리오는 별도 연결로 보낸다. 클라이언트 쪽에서 확인할 수 있는 것(연결 유지/끊김)은
PASS/FAIL로 표시하고, 서버가 어떻게 해석했는지는 "서버 로그 기대값"과 서버 출력을 비교한다.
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

# LoginReq{nickname: "hello"} 직렬화 결과 (필드 1, string: 0x0A, 길이 5, 내용)
LOGIN_REQ_HELLO = b"\x0a\x05hello"
# 형식이 깨진 LoginReq: 길이는 5라고 해 놓고 실제 내용은 2byte뿐
LOGIN_REQ_BROKEN = b"\x0a\x05hi"


def make_packet(packet_id: int, body: bytes = b"") -> bytes:
    return HEADER.pack(len(body), packet_id) + body


def connect(host: str, port: int) -> socket.socket:
    sock = socket.create_connection((host, port), timeout=3)
    # 나눠 보내기 시나리오가 실제로 나뉘어 전송되도록 Nagle 알고리즘을 끈다.
    sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    return sock


def is_closed_by_server(sock: socket.socket, wait: float) -> bool:
    """wait초 안에 서버가 연결을 끊으면 True."""
    sock.settimeout(wait)
    try:
        data = sock.recv(1)
    except socket.timeout:
        return False
    except ConnectionResetError:
        return True
    if data:
        raise RuntimeError(f"예상하지 못한 수신 데이터: {data!r}")
    return True


def ignored_log(packet_id: int, body_size: int) -> str:
    return f"모르는 packetId 무시: id=0x{packet_id:04X}, body={body_size}byte"


# ===== framing 시나리오 =====
# 패킷 경계 처리만 본다. 로그인 로직의 영향을 받지 않도록 정의되지 않은 ID만 쓴다.
# 각 함수는 (서버 로그 기대값 목록, 서버가 연결을 끊어야 하는지)를 돌려준다.


def framing_single(sock: socket.socket):
    sock.sendall(make_packet(PACKET_ID_UNUSED, bytes(7)))
    return [ignored_log(PACKET_ID_UNUSED, 7)], False


def framing_split(sock: socket.socket):
    packet = make_packet(PACKET_ID_UNUSED, bytes(7))
    for chunk in (packet[:3], packet[3:6], packet[6:]):
        sock.sendall(chunk)
        time.sleep(0.2)
    return [ignored_log(PACKET_ID_UNUSED, 7)], False


def framing_concat(sock: socket.socket):
    sock.sendall(
        make_packet(PACKET_ID_UNUSED, bytes(7))
        + make_packet(PACKET_ID_UNUSED, bytes(3))
        + make_packet(PACKET_ID_UNUSED)
    )
    return [
        ignored_log(PACKET_ID_UNUSED, 7),
        ignored_log(PACKET_ID_UNUSED, 3),
        ignored_log(PACKET_ID_UNUSED, 0),
    ], False


def framing_empty_body(sock: socket.socket):
    sock.sendall(make_packet(PACKET_ID_UNUSED))
    return [ignored_log(PACKET_ID_UNUSED, 0)], False


def framing_max_body(sock: socket.socket):
    sock.sendall(make_packet(PACKET_ID_UNUSED, bytes(MAX_BODY_SIZE)))
    return [ignored_log(PACKET_ID_UNUSED, MAX_BODY_SIZE)], False


def framing_too_large(sock: socket.socket):
    # 헤더만 보낸다. 서버는 body를 기다리지 않고 바로 끊어야 한다.
    sock.sendall(HEADER.pack(MAX_BODY_SIZE + 1, PACKET_ID_UNUSED))
    return [f"연결 종료 (body 길이 초과: {MAX_BODY_SIZE + 1}byte > {MAX_BODY_SIZE}byte)"], True


# ===== dispatch 시나리오 =====


def dispatch_login_req(sock: socket.socket):
    sock.sendall(make_packet(PACKET_ID_LOGIN_REQ, LOGIN_REQ_HELLO))
    return ["LoginReq 수신: nickname=hello"], False


def dispatch_unknown_then_login_req(sock: socket.socket):
    # 모르는 패킷을 무시한 뒤에도 같은 연결에서 다음 패킷을 정상 처리해야 한다.
    sock.sendall(
        make_packet(PACKET_ID_UNUSED, bytes(3)) + make_packet(PACKET_ID_LOGIN_REQ, LOGIN_REQ_HELLO)
    )
    return [ignored_log(PACKET_ID_UNUSED, 3), "LoginReq 수신: nickname=hello"], False


def dispatch_login_res_from_client(sock: socket.socket):
    # LoginRes는 S→C 패킷이라 서버에 처리 함수가 없다.
    sock.sendall(make_packet(PACKET_ID_LOGIN_RES))
    return [ignored_log(PACKET_ID_LOGIN_RES, 0)], False


def dispatch_broken_login_req(sock: socket.socket):
    sock.sendall(make_packet(PACKET_ID_LOGIN_REQ, LOGIN_REQ_BROKEN))
    return [f"연결 종료 (파싱 실패: id=0x0001, body={len(LOGIN_REQ_BROKEN)}byte)"], True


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
    ],
}


def run_scenarios(bundle: str, host: str, port: int) -> bool:
    print(f"===== {bundle} =====")
    all_passed = True
    for index, (name, scenario) in enumerate(SCENARIOS[bundle], start=1):
        with connect(host, port) as sock:
            expected_logs, expect_closed = scenario(sock)
            closed = is_closed_by_server(sock, wait=1.0 if expect_closed else 0.3)

        passed = closed == expect_closed
        all_passed &= passed
        state = "끊김" if closed else "유지"
        print(f"[{index}] {name}: 연결 {state} → {'PASS' if passed else 'FAIL'}")
        for line in expected_logs:
            print(f"    서버 로그 기대값: {line}")
        time.sleep(0.1)  # 서버 로그가 시나리오별로 섞이지 않게
    return all_passed


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=18010)
    parser.add_argument(
        "bundles", nargs="+", choices=list(SCENARIOS), help="실행할 시나리오 묶음 (여러 개 가능)"
    )
    args = parser.parse_args()

    results = [run_scenarios(bundle, args.host, args.port) for bundle in args.bundles]
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())

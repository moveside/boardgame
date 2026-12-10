#!/usr/bin/env python3
"""boardgame 서버 테스트 클라이언트 (표준 라이브러리만 사용).

패킷 형식은 shared/PROTOCOL.md 2장: [uint32 bodyLen][uint16 packetId][body], 리틀엔디언.

사용법 (서버를 먼저 실행한 뒤, 레포 최상위에서):
    python3 server/tools/test_client.py framing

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
PACKET_ID_UNUSED = 0x7FFF  # 테스트용. 정의되지 않은 ID

# LoginReq{nickname: "hello"} 직렬화 결과 (필드 1, string: 0x0A, 길이 5, 내용)
LOGIN_REQ_HELLO = b"\x0a\x05hello"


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


# ===== framing 시나리오 =====
# 각 함수는 (서버 로그 기대값, 서버가 연결을 끊어야 하는지)를 돌려준다.


def scenario_single(sock: socket.socket):
    sock.sendall(make_packet(PACKET_ID_LOGIN_REQ, LOGIN_REQ_HELLO))
    return ["패킷 수신: id=0x0001, body=7byte"], False


def scenario_split(sock: socket.socket):
    packet = make_packet(PACKET_ID_LOGIN_REQ, LOGIN_REQ_HELLO)
    for chunk in (packet[:3], packet[3:6], packet[6:]):
        sock.sendall(chunk)
        time.sleep(0.2)
    return ["패킷 수신: id=0x0001, body=7byte"], False


def scenario_concat(sock: socket.socket):
    sock.sendall(
        make_packet(PACKET_ID_LOGIN_REQ, LOGIN_REQ_HELLO)
        + make_packet(PACKET_ID_UNUSED, b"\x00" * 3)
        + make_packet(PACKET_ID_LOGIN_REQ)
    )
    return [
        "패킷 수신: id=0x0001, body=7byte",
        "패킷 수신: id=0x7FFF, body=3byte",
        "패킷 수신: id=0x0001, body=0byte",
    ], False


def scenario_empty_body(sock: socket.socket):
    sock.sendall(make_packet(PACKET_ID_LOGIN_REQ))
    return ["패킷 수신: id=0x0001, body=0byte"], False


def scenario_max_body(sock: socket.socket):
    sock.sendall(make_packet(PACKET_ID_UNUSED, b"\x00" * MAX_BODY_SIZE))
    return [f"패킷 수신: id=0x7FFF, body={MAX_BODY_SIZE}byte"], False


def scenario_too_large(sock: socket.socket):
    # 헤더만 보낸다. 서버는 body를 기다리지 않고 바로 끊어야 한다.
    sock.sendall(HEADER.pack(MAX_BODY_SIZE + 1, PACKET_ID_LOGIN_REQ))
    return [f"연결 종료 (body 길이 초과: {MAX_BODY_SIZE + 1}byte > {MAX_BODY_SIZE}byte)"], True


FRAMING_SCENARIOS = [
    ("정상 패킷 1개", scenario_single),
    ("헤더를 3byte씩 나눠 보내기", scenario_split),
    ("패킷 3개를 한 번에 보내기", scenario_concat),
    ("body 0byte", scenario_empty_body),
    (f"body 최대 크기 ({MAX_BODY_SIZE}byte)", scenario_max_body),
    (f"body 최대 크기 초과 ({MAX_BODY_SIZE + 1}byte)", scenario_too_large),
]


def run_framing(host: str, port: int) -> bool:
    all_passed = True
    for index, (name, scenario) in enumerate(FRAMING_SCENARIOS, start=1):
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
    parser.add_argument("scenario", choices=["framing"], help="실행할 시나리오 묶음")
    args = parser.parse_args()

    if args.scenario == "framing":
        return 0 if run_framing(args.host, args.port) else 1
    return 1


if __name__ == "__main__":
    sys.exit(main())

# boardgame 모노레포

| 폴더 | 내용 | 작업 환경 |
|---|---|---|
| server/ | C++ 서버 (CMake) | WSL clone (`~/boardgame`) |
| client/ | Unity 클라이언트 | Windows clone |
| shared/ | 양쪽 공유 문서 (PROTOCOL.md) | 양쪽 |
| proto/ | 양쪽 공유 프로토콜 정의 | 양쪽 |

## 규칙
- 같은 레포를 WSL과 Windows에 각각 clone해서 쓴다. 각 clone은 그 환경의 git으로만 다룬다.
- 상대 쪽 코드(server 작업 중엔 client/, client 작업 중엔 server/)는 참고만 하고 수정하지 않는다.
  shared/, proto/ 는 예외로 수정 가능.
- 작업 시작 전 `git pull` 후 shared/PROTOCOL.md 하단 "변경 이력"을 먼저 확인한다.
- 패킷/프로토콜을 바꾸면 반드시 shared/PROTOCOL.md를 갱신하고 "변경 이력"에 날짜와 내용을 추가한 뒤,
  상대 쪽이 받을 수 있도록 바로 commit + push 한다.

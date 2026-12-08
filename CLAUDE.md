# boardgame 모노레포

모바일(Android) 대전 보드게임. 기획 기준 문서는 README.md, 통신 규약 기준 문서는 shared/PROTOCOL.md.

## 폴더 구조

| 폴더 | 내용 | 작업 환경 |
|---|---|---|
| server/ | C++23 서버 (CMake + Ninja, Clang 21) | WSL clone `~/boardgame` |
| client/ | Unity 6 클라이언트 | Windows clone `E:\boardgame` |
| shared/ | 양쪽 공유 문서 (PROTOCOL.md) | 양쪽 |
| proto/ | 양쪽 공유 Protobuf 정의 (`.proto` 원본만) | 양쪽 |
| docs/games/ | 게임별 규칙 문서 (`게임이름.md`) | 양쪽 |

세부 규칙은 server/CLAUDE.md, client/CLAUDE.md 참고.

## 지금 세션이 어느 쪽인지

- 작업 경로가 `/home/yeob/boardgame` (WSL) → **서버 세션**
- 작업 경로가 `E:\boardgame` 또는 `/mnt/e/boardgame` → **클라이언트 세션**

## 규칙

- 같은 레포를 WSL과 Windows에 각각 clone해서 쓴다. 각 clone은 그 환경의 git으로만 다룬다.
  (WSL git으로 /mnt/e clone을 다루지 않는다.)
- 상대 쪽 폴더(서버 세션에선 client/, 클라이언트 세션에선 server/)는 참고만 하고 수정하지 않는다.
  shared/, proto/, docs/ 는 양쪽에서 수정 가능.
- 작업 시작 전 `git pull` 후 shared/PROTOCOL.md 하단 "변경 이력"을 먼저 확인한다.
- 패킷/프로토콜(`proto/*.proto` 포함)을 바꾸면 반드시 shared/PROTOCOL.md를 갱신하고
  "변경 이력"에 날짜와 내용, 영향 받는 쪽을 추가한 뒤, 상대 쪽이 받을 수 있도록 바로 commit + push 한다.
- 기획(게임 흐름, 기능 목록, 게임 목록)이 바뀌면 README.md를 갱신한다.
  새 게임은 README "게임 목록"에 추가하고 규칙은 `docs/games/게임이름.md`에 정리한다.

## Git

- 브랜치: 당분간 `main` 하나에 직접 커밋.
- 커밋 메시지: 영어, 첫 줄은 명령형 요약 (예: `Add lobby chat packet`). 필요하면 빈 줄 뒤 본문.
- commit은 해도 되지만 **push는 사용자에게 확인받고** 한다.
- 빌드 산출물, Unity Library/Temp 등은 커밋하지 않는다 (.gitignore 참고).

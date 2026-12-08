# client (Unity 클라이언트)

## 환경

| 항목 | 내용 |
|---|---|
| 엔진 | Unity 6000.6.12f1, Universal 2D (URP) |
| 언어 | C# |
| 플랫폼 | Android (IL2CPP, ARM64), 세로 화면 |
| 입력 | 새 Input System만 사용 (Legacy Input Manager 사용 안 함) |
| UI | uGUI |
| 에디터 | VS Code + Unity 확장 |

## Unity 파일 규칙

- `.meta` 파일은 직접 만들거나 지우지 않는다. Unity 에디터가 만들게 둔다.
  파일을 옮기거나 지울 때는 대응하는 `.meta`도 같이 옮기거나 지운다.
- `Library/`, `Temp/`, `Logs/`, `UserSettings/`, `*.csproj`, `*.slnx`는 자동 생성물이다. 읽거나 수정하지 않는다.
- 씬(`.unity`), 프리팹(`.prefab`), 에셋(`.asset`) YAML은 직접 편집하지 않는다. 필요한 변경은 사용자에게 에디터 작업으로 안내한다.
- `Packages/manifest.json` 패키지 추가/변경은 사용자에게 확인받는다.

## 코드 규칙

- 스크립트는 `Assets/Scripts/` 아래에 기능별 폴더로 둔다 (예: `Network/`, `Lobby/`, `Room/`, `Games/<게임이름>/`).
- namespace는 `Boardgame` 아래로 폴더 구조를 따른다 (예: `Boardgame.Network`).
- 네트워크 수신은 별도 스레드/비동기에서 받더라도 Unity API 호출은 메인 스레드에서 한다.

## Protobuf (도입 시)

Unity는 `.proto`를 직접 처리하지 못하므로 C# 코드를 미리 생성해 커밋한다.

- `.proto` 원본은 레포 최상위 `proto/` 에만 둔다.
- 생성 스크립트: `client/Tools/gen_proto.ps1` (도입 시 작성) — `protoc --csharp_out`으로
  `Assets/Scripts/Protocol/Generated/`에 생성한다.
- `Generated/` 안의 파일은 손으로 수정하지 않는다. 생성 결과는 커밋한다.
- 서버 쪽에서 `.proto`가 바뀌면 pull 후 스크립트를 다시 실행하고 생성물을 커밋한다.
- 런타임: `Google.Protobuf.dll`을 프로젝트에 추가 (NuGetForUnity 또는 `Assets/Plugins/`).
  IL2CPP 코드 스트리핑 문제가 생기면 `link.xml`로 보존한다.
- protoc 버전과 Google.Protobuf 버전을 맞춘다. 서버의 protoc / libprotobuf와 메이저 버전도 맞춘다.

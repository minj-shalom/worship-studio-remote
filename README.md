# Worship Studio Remote

인도자가 포인터로 LED 화면(ProPresenter)과 프롬프트 화면(PowerPoint)을 함께 넘길 수 있게 해 주는 Windows 프로그램입니다.

| 프로그램 | 설치 위치 | 역할 |
|---|---|---|
| Worship Studio Remote Sender | 인도자 노트북 | 포인터의 다음 · 이전 신호를 내부망으로 전송 |
| Worship Studio Remote Receiver | 프롬프트 PC | 신호를 받아 PowerPoint 슬라이드 쇼를 넘김 |

LED 맥은 별도 프로그램 없이 ProPresenter의 Network 기능으로 신호를 받습니다.

## 구조

| 폴더 | 내용 |
|---|---|
| `core/` | 통신 약속, 자동 찾기, 송신 · 수신 로직 (Windows 없이 테스트 가능) |
| `sender/` | 송신 프로그램 (포인터 키 감지, 화면) |
| `receiver/` | 수신 프로그램 (PowerPoint 조작, 트레이, 화면) |
| `shared/` | 두 프로그램이 함께 쓰는 창 · 설정 · 스타일 |
| `assets/` | 앱 아이콘 (`.svg` 원본 · `.ico`), 랜딩 파비콘 |
| `tests/` | 송신 ↔ 수신 통신 테스트 |

## 빌드

.NET 10 SDK가 필요합니다.

```bash
./build.sh   # 테스트 후 releases/sender, releases/receiver 에 Windows 설치 파일 생성
```

WebView2 런타임이 없는 PC에는 설치 파일이 함께 설치합니다.

## 배포

| 할 일 | 결과 |
|---|---|
| `develop` 푸시 | GitHub Actions가 테스트하고 설치 파일을 만듦 (실행 화면의 Artifacts에서 내려받기) |
| `master`의 커밋에 `v0.1.0` 같은 태그 푸시 | 위 과정 후 GitHub Releases에 공개 |

태그는 `Directory.Build.props`의 `<Version>`과 같아야 합니다. 새 버전을 낼 때는 버전을 올리고 `master`에 반영한 뒤 태그를 푸시합니다.

## 버전과 업데이트

- 버전은 `Directory.Build.props`의 `<Version>`입니다.
- 설치한 앱은 GitHub Releases에서 새 버전을 확인하고, "업데이트" 버튼을 눌렀을 때만 설치합니다.
- 송신 스위치가 켜져 있거나 슬라이드 쇼가 실행 중이면 설치할 수 없습니다.
- 통신 방식이 맞지 않게 바뀌면 `core/Protocol.cs`의 `Protocol.Version`을 올립니다.

## 사용

1. 세 컴퓨터를 같은 공유기에 연결합니다.
2. 프롬프트 PC: Receiver를 실행하고, Windows 방화벽 알림이 뜨면 허용합니다. PowerPoint 슬라이드 쇼를 시작합니다.
3. LED 맥: ProPresenter의 Network를 켭니다.
4. 인도자 노트북: Sender를 실행하고, 두 컴퓨터가 "연결됨"이면 스위치를 켭니다.

## 아직 확인하지 않은 것

- ProPresenter 연동: LED 맥 실물에서 확인하지 않았습니다. 사용하는 주소는 `/version`, `/v1/presentation/slide_index`(확인용), `/v1/trigger/next`, `/v1/trigger/previous`(넘기기)이고, 기본 포트 50001은 임시 값입니다.

# 열받는 공기놀이 (Catch Five Stones)

전통 공기놀이를 3D로 옮긴 캐주얼 게임입니다. Unity 6(URP)로 만듭니다.

기획의 기준 문서는 [`docs/기획서-v11-통합본.md`](docs/기획서-v11-통합본.md) 하나입니다. 다른 문서와 내용이 다르면 이 문서가 맞습니다.

## 처음 여는 법

1. **Unity Hub**에서 **6000.3.11f1**을 설치합니다. 버전이 다르면 파일이 자동으로 바뀌어 서로 충돌하니 꼭 같은 버전을 씁니다.
2. **Git**이 설치돼 있어야 합니다. Unity가 패키지 하나를 GitHub에서 직접 받습니다. 맥에서는 터미널에 `git --version`을 쳐 보면 됩니다.
3. 저장소를 받습니다. GitHub Desktop을 쓰거나 터미널에서:

   ```bash
   git clone https://github.com/S-Soo100/AnnoyingFiveStones.git
   ```

4. Unity Hub → **Add** → 받은 폴더를 고릅니다. 첫 실행은 몇 분 걸립니다.
5. `Assets/Scenes/GameScene.unity`를 열고 **Play**를 누릅니다.

`MCP Unity` 관련 창이나 로그는 AI 도구 연결용입니다. 게임과는 상관없으니 무시해도 됩니다.

## 원하는 장면 바로 보기

Play 중에 위쪽 메뉴 **Tools**에서 고릅니다.

| 보고 싶은 것 | 메뉴 |
|---|---|
| 타이틀 건너뛰고 시작 | `테스트: 게임 시작 (타이틀 건너뛰기)` |
| 나이별 배경 | `테스트: 나이 → 10살` ~ `55살` |
| CLEAR 연출 | `테스트: CLEAR! 표시` |
| 5단 꺾기 | `테스트: 5단으로` |
| 일시정지·설정·엔딩 화면 | `테스트: 일시정지 창`, `설정 창(홈)`, `엔딩 화면` |

## 어디를 고치나

| 바꾸고 싶은 것 | 위치 |
|---|---|
| 나이별 배경 그림 | `Assets/Resources/StageBackgrounds/Life/v2/age○○_bg.png` |
| 책상·놀이판 그림 | 같은 폴더의 `age○○_board.png` |
| 나이별 설정: 어떤 그림을 쓸지, 하늘색, 돌 색, 노는 자리 | Unity에서 `Assets/Resources/StageLooks/age○○`를 누르고 인스펙터에서 ([쓰는 법](docs/디자이너-발주-스펙.md)) |
| 배경음악 | `Assets/Resources/BGM/bgm_age○○.wav` (m4a는 Unity가 읽지 못합니다) |
| 효과음 | `Assets/Resources/SFX/` |
| 화면에 나오는 글자 | `Assets/Scripts/LocalizationManager.cs` |
| UI 색·크기 | `Assets/Scripts/UISkin.cs` |
| 단 표시(1~5 동그라미), CLEAR 글자 그림 | `Assets/Resources/UI/`에 PNG 추가 ([이름과 크기](docs/디자이너-발주-스펙.md)) |
| CLEAR "쿠쿵" 움직임 | `Assets/Scripts/GameUI.cs`의 `ClearHit1` 부근 숫자 |
| 30살 방해물 모델 | `Assets/Resources/Models/Obstacles/`에 FBX 추가 ([이름과 방향](docs/디자이너-발주-스펙.md)) |
| 클리어할 때 화면 줌 | `Assets/Scripts/ScreenShake.cs`의 `ZoomRoutine` |
| 돌을 받을 때 불꽃 | `Assets/Scripts/CatchFx.cs` |

- 그림은 **같은 이름, 같은 비율(16:9)** 로 덮어쓰면 코드를 고치지 않아도 바뀝니다.
- 15살은 10살 그림을, 55살의 놀이판은 50살 것을 같이 씁니다.
- 배경을 바꾸면 게임 화면뿐 아니라 주마등, 엔딩 사진, 타이틀에도 함께 반영됩니다. `v2` 바깥의 `Life/age○○.png`는 예전 그림이고 지금은 쓰지 않습니다.
- 그림 가져오기 설정은 자동으로 맞춰집니다. 비율이 다르면 콘솔에 `[그림 확인]` 경고가 나옵니다.
- 배경은 조명을 받지 않는 그림이고, 돌과 손은 조명을 받는 3D입니다.
- 노는 자리의 모양이나 위치가 달라지는 그림이면 나이별 설정에서 노는 자리도 그림에 맞춥니다. 인스펙터에 빨간 글이 없으면 됩니다. 자세한 조건은 [`docs/디자이너-발주-스펙.md`](docs/디자이너-발주-스펙.md)에 있습니다.

## 작업 올리는 순서

`main`은 언제나 실행되는 상태로 둡니다. 작업은 따로 올리고, 확인한 뒤 합칩니다.

1. 시작하기 전에 `main`을 최신으로 받습니다(Pull).
2. 새 브랜치를 만듭니다. 예: `design/stage-dots`
3. 고치고 Play로 확인합니다. 나이별 설정을 고쳤으면 인스펙터의 **저장**을 누릅니다. 저장하지 않으면 커밋에 들어가지 않습니다.
4. 커밋합니다.
5. 올리고(Push) GitHub에서 Pull Request를 엽니다. 화면이 바뀌었으면 캡처를 붙여 주세요.

지켜야 하는 것 세 가지:

- **`.meta` 파일은 원본과 함께 커밋합니다.** 빠지면 다른 컴퓨터에서 그림이나 스크립트 연결이 끊어집니다.
- **파일 이름 변경과 이동은 Unity 안에서** 합니다. Finder에서 하면 `.meta`가 떨어집니다.
- **`GameScene.unity`를 고칠 때는 먼저 말해 주세요.** 둘이 동시에 고치면 합치기 어렵습니다.

`Assets/Resources/StageLooks/`의 `.asset`은 직접 고친 작업물이니 **꼭 커밋합니다**. Play 중에 시험 삼아 바꾼 값도 그대로 남으니, 필요 없으면 커밋하기 전에 그 파일을 되돌립니다. 그 밖에 고친 적 없는 `.asset` 파일이 바뀐 것으로 나오면 Unity가 자동으로 건드린 것이라 커밋하지 않아도 됩니다.

## 폴더

| 폴더 | 내용 |
|---|---|
| `Assets/Scripts` | 게임 코드 |
| `Assets/Resources` | 게임에 들어가는 그림·음악·폰트. **여기 있는 파일은 안 써도 빌드에 들어갑니다** |
| `Assets/Editor` | 테스트 메뉴와 작업용 참고 그림 (빌드에 안 들어감) |
| `References` | 분위기 참고 그림, 예전 음악 |
| `docs` | 기획서, 발주 스펙, 분석 문서 |
| `CLAUDE.md`, `AGENTS.md`, `.claude`, `.codex` | AI 도구용 규칙. 여기 적힌 `/Users/baek/...` 경로는 승수 컴퓨터에만 있습니다 |

빌드 파일(`proto/`)은 용량이 커서 저장소에 올리지 않습니다.

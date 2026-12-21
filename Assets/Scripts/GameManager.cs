using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

public class GameManager : MonoBehaviour
{
    public enum GamePhase
    {
        Scatter,        // 뿌리기 (게이지 조절 → 돌 산개)
        PickThrowStone, // 던질 돌 고르기 (커서로 1개 자동 줍기)
        Throw,          // 던지기 (클릭/탭 → 돌이 하늘로)
        PickStones,     // 바닥 돌 줍기 (커서 자동 줍기)
        Catch,          // 떨어지는 돌 받기
        Stage5Throw,    // 5단: 5개 돌 동시 던지기 대기 (클릭으로 시작)
        Stage5Catch,    // 5단: 5개 돌 동시 받기 (손등 또는 손바닥)
        StageComplete,  // 단계 클리어
        Failed          // 실패 → 1단 리셋
    }

    public static GameManager Instance { get; private set; }

    [Header("Game State")]
    [SerializeField] private int currentStage = 1;
    [SerializeField] private GamePhase currentPhase = GamePhase.Scatter;

    // 3단 서브라운드: 첫 줍기 결과에 따라 다음 필요 수량 결정
    // -1 = 아직 첫 줍기 안 함, 1 or 3 = 첫 줍기에서 주운 수
    // stage3FirstPickCount: "stageInLoop=3의 첫 줍기 개수" — Loop 3(Flee), Loop 4(Sequence) 모두 적용
    private int stage3FirstPickCount = -1;

    // 낙 판정 세이프존: board(X±4.8, Y[-8.3,-2.2]) + 여유분 0.5 world
    // Y상한 -2는 테이블 상단 경계 (메모리 설계). X/Y하한은 "흰 테이블 살짝만 벗어나도 낙" 유저 피드백 반영 (2026-04-18 재조정)
    public static readonly Vector2 SafeZoneMin = new Vector2(-5.3f, -8.8f);
    public static readonly Vector2 SafeZoneMax = new Vector2( 5.3f, -2f);

    [Header("References (auto-resolved at runtime)")]
    private Stone[] stones;
    private Transform boardTransform;
    private ScatterSystem scatterSystem;
    private HandController handController;
    private CatchSystem catchSystem;
    private GameSession session;

    [Header("Settings")]
    [SerializeField] private float baseHangTime = 5f; // 기본 체공 시간

    [Header("Transition Timing")]
    // v13: "준비하세요" 제거로 일반 스테이지 인트로 딜레이 단축 1.2→0.3. 씬 직렬화값도 갱신 필요.
    [SerializeField] private float stageIntroDuration = 0.3f;
    [SerializeField] private float stage5IntroDuration = 2.0f;
    [SerializeField] private float clearDuration = 1.5f;
    [SerializeField] private float failDuration = 1.5f;

    // v4: storyMents 딕셔너리 제거 → StageConfig.Get(stageNumber).StoryMent 로 대체

    // v4: 기믹 필드
    private StageGimmick currentGimmick;
    private StageConfig currentStageConfig;

    // v8-2: 배경 무드
    private BackgroundManager backgroundManager;

    private int stage5Step; // 0 = 1차(손등받기), 1 = 2차(손바닥받기)
    private bool isTransitioning;
    private bool isAllClear;
    private bool isPaused;                // [P4]
    private bool isInTitleScreen = true;
    private bool usedStageSkip;           // v13: 이번 판에 스테이지 스킵을 사용했는가 → 사용 시 랭킹 기록 업로드 제외
    private string lastFailReason = "";
    private Coroutine transitionCoroutine;
    private InputAction escAction;        // [P4]

    // ── M1-S7 낙 실패 대기 게이트 (계획서 §5-3 M1 최소 형태 — M2는 여기에 덧붙인다) ──
    // 낙이 나면 실패를 바로 걸지 않고, 낙하 연출·토스가 모두 끝난 뒤 0.3초 후(상한 cap)에 한 번만 건다.
    // Time.time(scaled)이라 일시정지 중에는 대기와 상한이 함께 멈춘다.
    private const float NakQuietSeconds = 0.30f;
    private bool isNakPending;
    private string pendingNakReason;
    private int nakBusy;
    private int nakToken;
    private float nakCapAt;
    private float nakBeganAt;
    private float nakQuietSince = -1f;   // busy가 0이 된 시각 (-1 = 아직 바쁨)
    private bool nakCuePlayed;
    private bool nakFinishing;
    private Coroutine nakRoutine;
    private NakFallPresenter nakPresenter;

    public int CurrentStage => currentStage;
    public GamePhase CurrentPhase => currentPhase;
    public Stone[] Stones => stones;
    public StageGimmick CurrentGimmick => currentGimmick;

    /// <summary>StonePool에서 활성 돌을 다시 가져와 stones 갱신</summary>
    public void RefreshStones()
    {
        stones = StonePool.Instance != null ? StonePool.Instance.ActiveStones : stones;
    }

    /// <summary>던질 돌이 공중에 올라갈 때 기믹에 알림 (ColorSelectGimmick 등 추가 돌 스폰용)</summary>
    public void NotifyThrowStart(Stone thrownStone)
    {
        currentGimmick?.OnThrowStart(thrownStone);
        RefreshStones();
    }

    /// <summary>돌을 주울 때 기믹에 알림 (FleeGimmick 등 첫 줍기 트리거용)</summary>
    public void NotifyStonePicked(Stone stone)
    {
        currentGimmick?.OnStonePicked(stone);
    }

    public Transform BoardTransform => boardTransform;
    public int Stage5Step => stage5Step;
    public bool IsTransitioning => isTransitioning;
    /// <summary>M2-S2: 플레이어 입력(던지기·줍기·뿌리기)과 세션을 바꾸는 디버그 조작을 막을지 — 전환 중이거나 낙 대기 중(D5 B).</summary>
    public bool IsInputBlocked => isTransitioning || isNakPending;
    public bool IsAllClear => isAllClear;
    public bool IsPaused => isPaused;     // [P4]
    public bool IsInTitleScreen => isInTitleScreen; // v13: DebugHUD 스킵버튼 게이팅 (타이틀/엔딩에서 숨김)
    public string LastFailReason => lastFailReason;
    public bool IsNakPending => isNakPending;
    public NakFallPresenter NakPresenter => nakPresenter;

    /// <summary>v13: 스테이지 스킵(디버그 버튼/키보드 점프) 사용 표시. 사용한 판은 랭킹 기록을 업로드하지 않는다.</summary>
    public void MarkStageSkipUsed() => usedStageSkip = true;

    /// <summary>
    /// 현재 단계에서 한 번에 주워야 할 돌 수
    /// </summary>
    public int RequiredPickCount
    {
        get
        {
            if (currentStage == 3)
            {
                // 3단: 첫 줍기 = 1 or 3 자유, 두 번째 = 나머지 (합계 4)
                if (stage3FirstPickCount < 0)
                    return -1; // 아직 미정 → HandController에서 1 또는 3 허용
                else
                    return 4 - stage3FirstPickCount; // 첫 줍기의 보수
            }
            return currentStage switch
            {
                1 => 1,
                2 => 2,
                4 => 4,
                _ => 0
            };
        }
    }

    /// <summary>3단 첫 줍기 결과 기록 (CatchSystem에서 호출)</summary>
    public void SetStage3FirstPick(int count)
    {
        stage3FirstPickCount = count;
        Debug.Log($"[GameManager] Stage 3 first pick: {count} → next required: {4 - count}");
    }

    /// <summary>
    /// 현재 단계의 체공 시간
    /// </summary>
    public float HangTime
    {
        get
        {
            return currentStage switch
            {
                1 => baseHangTime * 0.8f,  // 짧게
                2 => baseHangTime,
                3 => baseHangTime,
                4 => baseHangTime * 1.3f,  // 길게
                5 => baseHangTime,
                _ => baseHangTime
            };
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        // M1-S7: 공용 낙하 연출 (ScatterSystem과 같은 오브젝트)
        nakPresenter = gameObject.AddComponent<NakFallPresenter>();

        // v8-2: BackgroundManager 자동 생성
        backgroundManager = FindFirstObjectByType<BackgroundManager>();
        if (backgroundManager == null)
        {
            var go = new GameObject("BackgroundManager");
            backgroundManager = go.AddComponent<BackgroundManager>();
        }
    }

    private void Start()
    {
        // 런타임 참조 자동 해결
        boardTransform = GameObject.Find("Cloth")?.transform;
        scatterSystem = GetComponent<ScatterSystem>();
        handController = FindFirstObjectByType<HandController>();
        catchSystem = FindFirstObjectByType<CatchSystem>();

        // StonePool 자동 생성 + 초기화
        var existingStones = FindObjectsByType<Stone>(FindObjectsSortMode.None);
        if (StonePool.Instance == null)
            new GameObject("StonePool").AddComponent<StonePool>();
        StonePool.Instance.Initialize(existingStones);

        // 기본 5개 활성화 (인덱스 초기화는 StonePool.Initialize에서 처리됨)
        stones = StonePool.Instance.Activate(5);

        // 보드 하단 벽 생성 (돌이 아래로 굴러 떨어지는 것 방지)
        CreateBoardBottomWall();

        // [P1] GameSession 자동 생성/참조
        if (GameSession.Instance == null)
            new GameObject("GameSession").AddComponent<GameSession>();
        session = GameSession.Instance;

        // [P1] SidePanelUI 자동 생성/참조
        if (SidePanelUI.Instance == null)
            new GameObject("SidePanelUI").AddComponent<SidePanelUI>();

        // v9(260703): 로컬라이제이션 초기화 (UI 생성 전)
        LocalizationManager.Init();

        // [v4] ScreenManager 자동 생성
        if (ScreenManager.Instance == null)
            new GameObject("ScreenManager").AddComponent<ScreenManager>();

        // [P4] PauseMenuUI 자동 생성
        if (PauseMenuUI.Instance == null)
            new GameObject("PauseMenuUI").AddComponent<PauseMenuUI>();

        // [Online] Supabase / NameInputUI / GraveyardUI 자동 생성
        if (SupabaseManager.Instance == null)
            new GameObject("SupabaseManager").AddComponent<SupabaseManager>();
        if (NameInputUI.Instance == null)
            new GameObject("NameInputUI").AddComponent<NameInputUI>();
        if (GraveyardUI.Instance == null)
            new GameObject("GraveyardUI").AddComponent<GraveyardUI>();
        if (LifePanoramaUI.Instance == null)
            new GameObject("LifePanoramaUI").AddComponent<LifePanoramaUI>();

        // [Phase B] AgeSaturationController 자동 생성
        if (AgeSaturationController.Instance == null)
            new GameObject("AgeSaturationController").AddComponent<AgeSaturationController>();

        // [Phase B] StoryMentUI 자동 생성
        if (StoryMentUI.Instance == null)
            new GameObject("StoryMentUI").AddComponent<StoryMentUI>();

        // [튜토리얼] TutorialUI 자동 생성
        if (TutorialUI.Instance == null)
            new GameObject("TutorialUI").AddComponent<TutorialUI>();

        // [커서] HandCursorUI 자동 생성
        if (HandCursorUI.Instance == null)
            new GameObject("HandCursorUI").AddComponent<HandCursorUI>();

        // 타이틀 화면에서 손 숨김 (1프레임 뒤 — 다른 Start()에서 FindFirstObjectByType 완료 후)
        StartCoroutine(HideHandNextFrame());

        // 타이틀 화면 표시 — 시작 버튼 누르면 게임 시작
        if (TitleScreenUI.Instance == null)
            new GameObject("TitleScreenUI").AddComponent<TitleScreenUI>();
        TitleScreenUI.Instance?.Show();
        HandCursorUI.Instance?.SetActive(true); // 타이틀에서 손 커서 활성화
    }

    private void Update()
    {
        // [P1] 경과 시간 갱신: 전환 중이 아닐 때만
        if (session != null && !isTransitioning && !isNakPending && !isAllClear && !isInTitleScreen)   // M2: 낙 대기 중 정지
        {
            session.ElapsedTime += Time.deltaTime;
        }

        // 상시 장외 감시: PickThrowStone/PickStones 중 OnBoard 돌이 보드 밖이면 실패
        // M2: 낙 대기 중에도 계속 본다 — 대기 중에 늦게 나간 돌도 낙 연출을 받는다(BeginNakFail이 연출만 추가).
        if (!isTransitioning && !isAllClear && !isInTitleScreen && boardTransform != null)
        {
            var phase = currentPhase;
            if (phase == GamePhase.PickThrowStone || phase == GamePhase.PickStones || phase == GamePhase.Throw)
            {
                CheckOnBoardStonesOutOfBounds();
            }
        }

        // v4: 기믹 프레임 업데이트
        if (!isTransitioning && !isAllClear && !isInTitleScreen)
            currentGimmick?.OnUpdate();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugStageJump();
#endif
    }

    private void LateUpdate()
    {
        // 게임이 정상 진행 중일 때만 검사
        if (isTransitioning || isAllClear || isInTitleScreen) return;
        if (currentPhase == GamePhase.Failed || currentPhase == GamePhase.StageComplete) return;
        if (currentPhase == GamePhase.Scatter) return; // ScatterSystem 자체 판정 사용

        CheckMatBoundaryGlobal();
    }

    private void CheckMatBoundaryGlobal()
    {
        if (stones == null) return;
        foreach (var stone in stones)
        {
            if (stone == null || !stone.gameObject.activeSelf) continue;
            var s = stone.CurrentState;
            // 손/받힌 돌 제외 (의도적으로 매트 밖 가능)
            // InAir/Bouncing 제외 — 던진 돌의 상승 궤적이 매트 X 경계를 넘어가도 정상.
            //   실패 판정은 CatchSystem(catch miss / bounce-grounded)에서 처리.
            if (s == Stone.State.InHand || s == Stone.State.Caught
                || s == Stone.State.InAir || s == Stone.State.Bouncing) continue;
            if (nakPresenter != null && nakPresenter.IsPresenting(stone)) continue;   // 이미 낙 연출 중(대기 중 재감지 방지)

            Vector2 p = new Vector2(stone.transform.position.x, stone.transform.position.y);
            if (BoardBounds.IsNakInPlay(p)) // M2-S1(D9): Ledge 변 = 보이는 가장자리, Flat 변 = 유예 0.8
            {
                Debug.Log($"[GameManager] Stone {stone.name} out of mat at {p}. Triggering Fail.");
                BeginNakFail(stone, "낙!");   // M2-S2: 낙하 연출 후 실패. 다른 낙 돌도 계속 등록(대기 중 포함)
            }
        }
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private void DebugStageJump()
    {
        if (Keyboard.current == null) return;
        if (isInTitleScreen) return;
        if (isTransitioning) return;
        if (isPaused) return;
        if (StoryMentUI.Instance != null && StoryMentUI.Instance.IsShowing) return;

        // 숫자키 1~9: 스테이지 1~9, 0: 스테이지 10
        for (int i = 0; i <= 9; i++)
        {
            KeyControl key = i switch
            {
                0 => Keyboard.current.digit0Key,
                1 => Keyboard.current.digit1Key,
                2 => Keyboard.current.digit2Key,
                3 => Keyboard.current.digit3Key,
                4 => Keyboard.current.digit4Key,
                5 => Keyboard.current.digit5Key,
                6 => Keyboard.current.digit6Key,
                7 => Keyboard.current.digit7Key,
                8 => Keyboard.current.digit8Key,
                9 => Keyboard.current.digit9Key,
                _ => null
            };
            if (key != null && key.wasPressedThisFrame)
            {
                int targetLoop = i == 0 ? 10 : i;
                var config = StageConfig.Get(targetLoop);
                if (session != null)
                {
                    session.CurrentLoop = targetLoop;
                    session.CurrentAge = config.Age;
                    session.CurrentStageInLoop = 1;
                }
                Debug.Log($"[DEBUG] Jump to Loop {targetLoop} ({config.StageName}), Age={config.Age}");
                usedStageSkip = true; // 스킵 사용 판 → 랭킹 기록 업로드 제외
                StartStage(1);
                return;
            }
        }

        // +/-: 현재 루프 내 단(1~5) 변경
        bool plusPressed = Keyboard.current.equalsKey.wasPressedThisFrame ||
                           Keyboard.current.numpadPlusKey.wasPressedThisFrame;
        bool minusPressed = Keyboard.current.minusKey.wasPressedThisFrame ||
                            Keyboard.current.numpadMinusKey.wasPressedThisFrame;

        if (plusPressed)
        {
            int nextStage = Mathf.Clamp(currentStage + 1, 1, 5);
            Debug.Log($"[DEBUG] Stage jump +1 → Stage {nextStage}");
            usedStageSkip = true; // 스킵 사용 판 → 랭킹 기록 업로드 제외
            StartStage(nextStage);
        }
        else if (minusPressed)
        {
            int prevStage = Mathf.Clamp(currentStage - 1, 1, 5);
            Debug.Log($"[DEBUG] Stage jump -1 → Stage {prevStage}");
            usedStageSkip = true; // 스킵 사용 판 → 랭킹 기록 업로드 제외
            StartStage(prevStage);
        }
    }
#endif

    private void CheckOnBoardStonesOutOfBounds()
    {
        if (stones == null) return;
        foreach (var stone in stones)
        {
            if (stone.CurrentState != Stone.State.OnBoard) continue;
            if (!stone.gameObject.activeSelf) continue;
            if (nakPresenter != null && nakPresenter.IsPresenting(stone)) continue;   // 이미 낙 연출 중(대기 중 재감지 방지)

            Vector2 pos = new Vector2(stone.transform.position.x, stone.transform.position.y);
            // v14: SafeZone(±5.3 고정) → IsOutsideMat(보이는 보드 MatRect). 낙 경계를 보이는 테이블에 일치.
            // quad 스테이지는 CheckMatBoundaryGlobal이 이미 IsOutsideMat로 동일 판정 → 무변화.
            // 비-quad(age10 등)만 SafeZone(±5.3) → MatRect(±8)로 확장.
            if (BoardBounds.IsNakInPlay(pos)) // M2-S1(D9): Ledge 변 = 보이는 가장자리, Flat 변 = 유예 0.8
            {
                Debug.Log($"[GameManager] Stone {stone.StoneIndex} out of bounds during play at ({pos.x:F1},{pos.y:F1})");
                BeginNakFail(stone, "낙!");   // M2-S2: 낙하 연출 후 실패. 다른 낙 돌도 계속 등록(대기 중 포함)
            }
        }
    }

#if UNITY_EDITOR
    /// <summary>M2 검증 전용 — OnBoard 돌 하나를 그 변(보드 좌표 변 중점) 바깥으로 **화면 단위** overshoot만큼
    /// 키네마틱 텔레포트한다(가장자리에 수직, 화면 바깥 법선 방향). 감지는 기존 감시에 맡긴다.</summary>
    public Stone DebugForceInPlayNak(FiveStones.Core.BoardEdge edge, float overshoot, int nth = 0)
    {
        if (stones == null) return null;
        Stone target = DebugNthOnBoard(nth);
        if (target == null) { Debug.LogError("[GameManager] DebugForceInPlayNak: OnBoard 돌 없음"); return null; }

        float hw = BoardSpace.LogicalWidth * 0.5f, hd = BoardSpace.LogicalDepth * 0.5f;
        Vector2 a, b;   // 그 변의 두 끝(보드 좌표)
        switch (edge)
        {
            case FiveStones.Core.BoardEdge.Front: a = new Vector2(-hw, hd);  b = new Vector2(hw, hd);  break;
            case FiveStones.Core.BoardEdge.Back:  a = new Vector2(-hw, -hd); b = new Vector2(hw, -hd); break;
            case FiveStones.Core.BoardEdge.Left:  a = new Vector2(-hw, -hd); b = new Vector2(-hw, hd); break;
            default:                              a = new Vector2(hw, -hd);  b = new Vector2(hw, hd);  break;
        }
        Vector2 sa = BoardSpace.ToScreen(a, 0f), sb = BoardSpace.ToScreen(b, 0f);
        Vector2 mid = (sa + sb) * 0.5f;
        Vector2 dir = (sb - sa).normalized;
        Vector2 n = new Vector2(-dir.y, dir.x);
        Vector2 center = BoardSpace.ToScreen(Vector2.zero, 0f);
        if (Vector2.Dot(n, mid - center) < 0f) n = -n;
        Vector2 screen = mid + n * overshoot;
        DebugTeleport(target, screen, $"edge={edge} overshoot={overshoot:F2}");
        return target;
    }

    /// <summary>OnBoard 돌 중 nth번째(0부터). 없으면 null.</summary>
    public Stone DebugNthOnBoard(int nth)
    {
        if (stones == null) return null;
        int k = 0;
        foreach (var st in stones)
            if (st != null && st.gameObject.activeSelf && st.CurrentState == Stone.State.OnBoard)
                if (k++ == nth) return st;
        return null;
    }

    /// <summary>화면 좌표로 직접 텔레포트(모서리 등).</summary>
    public void DebugTeleport(Stone target, Vector2 screen, string tag = "")
    {
        if (target == null) return;
        target.Rb.isKinematic = true;   // 텔레포트: 키네마틱 → 이동 (물리 사출 방지, donts #8)
        target.SetBoardMotion(BoardSpace.ToBoard(screen), 0f);
        Debug.Log($"[GameManager] DebugForceInPlayNak stone={target.StoneIndex} {tag} screen={screen:F2} " +
                  $"nakInPlay={BoardBounds.IsNakInPlay(screen)} oldRule={BoardBounds.IsOutsideMat(screen, BoardSpace.GraceBandWidth)}");
    }
#endif

    // ── M1-S7 낙 실패 대기 게이트 ──────────────────────────────────────────────

    /// <summary>낙 실패 대기 시작. 이미 대기 중이면 상한만 앞당기고 첫 사유를 유지한다(멱등).</summary>
    public void BeginNakWait(string reason, float capAtTime)
    {
        if (isNakPending)
        {
            nakCapAt = Mathf.Min(nakCapAt, capAtTime);
            return;
        }
        isNakPending = true;
        pendingNakReason = reason;
        nakBusy = 0;
        nakQuietSince = Time.time;
        nakCuePlayed = false;
        nakCapAt = capAtTime;
        nakBeganAt = Time.time;
        Debug.Log($"[GameManager] NakWait begin reason={reason} cap={capAtTime - Time.time:F2}s");
        nakRoutine = StartCoroutine(NakWaitRoutine(++nakToken));
    }

    // ── M2-S2 플레이 중 낙 (계획서 §5-3 M2) ──────────────────────────────────
    /// <summary>D1 A: 플레이 중 낙은 낙하 끝 + 0.3초, 상한 1.1초.</summary>
    private const float InPlayNakCapSeconds = 1.1f;
    /// <summary>표류 낙 넘겨받는 속도 상한(보드 단위/s).</summary>
    private const float InPlayNakMaxSpeed = 3f;

    /// <summary>플레이 중 낙 — 실패 대기를 걸고(첫 낙에서만 규칙 정지: 받기 중단·던진 돌 판정 해제, D5 B)
    /// 경로별 연출을 등록한다. 이미 대기 중이면 연출만 추가한다(동시 낙 전부 연출).
    /// physicsFall = 손가락에 튕긴 돌(물리 그대로 지켜보기만).</summary>
    public void BeginNakFail(Stone s, string reason, bool physicsFall = false)
    {
        if (s == null) return;
        if (!isNakPending)
        {
            BeginNakWait(reason, Time.time + InPlayNakCapSeconds);
            catchSystem?.StopCatch();          // 받기 판정 중단
            handController?.DisarmThrow();     // 던진 돌은 판정 없이 원래 궤적대로 바닥에 앉는다
        }
        if (nakPresenter == null || nakPresenter.IsPresenting(s)) return;

        if (physicsFall)
        {
            nakPresenter.WatchPhysicsFall(s);
            return;
        }

        Vector2 screen = new Vector2(s.transform.position.x, s.transform.position.y);
        Vector2 board = BoardSpace.ToBoard(screen);
        var kind = FiveStones.Core.BoardEdgeMath.ClassifyOutside(board, BoardSpace.LogicalWidth * 0.5f,
            BoardSpace.LogicalDepth * 0.5f, BoardSpace.Edges, out var edge);
        if (kind == FiveStones.Core.EdgeKind.Ledge)
        {
            // 넘겨받는 속도는 측정값(키네마틱이면 0), 3 보드/s로 제한. 높이 0·수직 속도 0에서 판 아래로.
            Vector2 vB = Vector2.zero;
            if (!s.Rb.isKinematic)
            {
                Vector2 vs = new Vector2(s.Rb.linearVelocity.x, s.Rb.linearVelocity.y);
                const float dt = 0.02f;
                vB = (BoardSpace.ToBoard(screen + vs * dt) - board) / dt;
                vB = Vector2.ClampMagnitude(vB, InPlayNakMaxSpeed);
            }
            nakPresenter.FallFromBoard(s, board, vB, 0f, 0f, ScatterSystem.TossGravity, edge);
        }
        else
        {
            nakPresenter.HoldOnFlat(s);
        }
    }

    /// <summary>진행 중인 낙하 연출·토스 수.</summary>
    public void AddNakBusy()
    {
        if (!isNakPending) return;
        nakBusy++;
        nakQuietSince = -1f;
        Debug.Log($"[GameManager] NakWait busy={nakBusy} t={Time.time - nakBeganAt:F3}");
    }

    public void ReleaseNakBusy()
    {
        if (!isNakPending) return;
        nakBusy = Mathf.Max(0, nakBusy - 1);
        if (nakBusy == 0) nakQuietSince = Time.time;   // 조용해진 시각을 그 자리에서 기록(코루틴 폴링 지연 제거)
        Debug.Log($"[GameManager] NakWait busy={nakBusy} t={Time.time - nakBeganAt:F3}");
    }

    /// <summary>낙 돌 하나가 끝났다(화면 밖·판 뒤·Flat 정지). 첫 호출에만 장외음 — 교차 순간이 아니라 "끝났을 때".</summary>
    public void NotifyNakStoneEnded()
    {
        if (!isNakPending || nakCuePlayed) return;
        nakCuePlayed = true;
        AudioManager.Instance?.PlayOutOfBounds();
        Debug.Log($"[GameManager] NakWait outOfBounds cue t={Time.time - nakBeganAt:F3}");
    }

    private IEnumerator NakWaitRoutine(int token)
    {
        while (true)
        {
            if (token != nakToken) yield break;
            if (Time.time >= nakCapAt) break;
            // 0.3초 중에 busy가 다시 생기면 AddNakBusy가 nakQuietSince를 지워 다시 센다
            if (nakBusy == 0 && nakQuietSince >= 0f && Time.time - nakQuietSince >= NakQuietSeconds) break;
            yield return null;
        }
        FinishNakWait(token);
    }

    /// <summary>실패 확정 — 멱등 + 토큰 가드(F8·검수 🔴9).</summary>
    private void FinishNakWait(int token)
    {
        if (!isNakPending || token != nakToken) return;
        nakFinishing = true;
        Debug.Log($"[GameManager] NakWait finish after={Time.time - nakBeganAt:F3}s busy={nakBusy}");
        if (!nakCuePlayed) { nakCuePlayed = true; AudioManager.Instance?.PlayOutOfBounds(); } // 상한으로 끝난 경우 안전망
        scatterSystem?.ForceCompleteTosses();   // 미완료 토스를 최종 자세로 + 코루틴 정지(A8)
        handController?.ForceLandDisarmedThrow(); // M2-S2: 판정 해제된 던진 돌이 아직 공중이면 던진 자리 지면으로(A8)
        nakPresenter?.CompleteAll();            // 낙하 중인 돌 숨김
        isNakPending = false;
        nakRoutine = null;
        SetFailReason(pendingNakReason);
        SetPhase(GamePhase.Failed);
        nakFinishing = false;
    }

    /// <summary>StartStage 첫 줄 — 예약된 실패를 무효화하고 연출을 멈춘다.</summary>
    public void CancelNakWait()
    {
        bool was = isNakPending;
        nakToken++;
        if (nakRoutine != null) { StopCoroutine(nakRoutine); nakRoutine = null; }
        isNakPending = false;
        nakFinishing = false;
        nakBusy = 0;
        nakPresenter?.CancelAll();
        if (was) Debug.Log("[GameManager] NakWait cancel");
    }

    public void SetFailReason(string reason)
    {
        lastFailReason = reason;
    }

    public void StartGameFromTitle()
    {
        isInTitleScreen = false;
        usedStageSkip = false; // 새 플레이스루 시작 — 스킵 사용 플래그 리셋
        if (session != null)
        {
            session.PlayerName = "Player";
            // IsTestPlay는 TitleScreenUI.OnModeSelected에서 이미 설정됨
        }
        // [Phase B] 타이틀에서 시작 시 채도 초기화
        AgeSaturationController.Instance?.ResetSaturation();

        // 첫 플레이 튜토리얼
        if (PlayerPrefs.GetInt("TutorialSeen", 0) == 0)
        {
            isTransitioning = true;
            TutorialUI.Instance?.Show(() =>
            {
                PlayerPrefs.SetInt("TutorialSeen", 1);
                PlayerPrefs.Save();
                isTransitioning = false;
                StartGameAfterTutorial();
            });
        }
        else
        {
            StartGameAfterTutorial();
        }
    }

    private void StartGameAfterTutorial()
    {
        // v4: 첫 스테이지 StoryMent 표시 후 게임 시작
        var config = StageConfig.Get(session != null ? session.CurrentLoop : 1);
        string ment = config.LocalizedStoryMent; // v10 다국어
        if (!string.IsNullOrEmpty(ment))
        {
            isTransitioning = true;
            StoryMentUI.Instance?.Show(ment, () =>
            {
                isTransitioning = false;
                HandCursorUI.Instance?.SetActive(false);
                handController?.gameObject.SetActive(true);
                StartStage(1);
            }, showTitleSplash: true); // v10: 게임 첫 진입 시 "Catch Five Stones" 인트로
        }
        else
        {
            HandCursorUI.Instance?.SetActive(false);
            handController?.gameObject.SetActive(true);
            StartStage(1);
        }
    }

    public void StartStage(int stage)
    {
        CancelNakWait(); // M1-S7: 예약된 낙 실패가 새 스테이지에서 터지지 않게 (F8)

        // v18: 엔딩 연출이 감춰둔 HUD를 여기서 되살린다(다시 플레이 시 사라진 채 남는 걸 방지).
        GameUI.Instance?.SetHudVisible(true);
        isInTitleScreen = false; // 어떤 경로로든 스테이지 시작 시 타이틀 아님

        // Hand가 비활성이면 활성화 (타이틀 복귀 후 PauseMenu 초기화 등 경로 안전장치)
        if (handController != null && !handController.gameObject.activeSelf)
            handController.gameObject.SetActive(true);

        // 진행 중인 전환 코루틴 중단
        if (transitionCoroutine != null)
        {
            StopCoroutine(transitionCoroutine);
            transitionCoroutine = null;
        }

        currentStage = stage;
        isAllClear = false;

        // BGM: 나이 기반 트랙 선택 (같은 트랙이면 내부에서 no-op)
        AudioManager.Instance?.PlayGameplayBGM(session?.CurrentAge ?? 10);

        // v4: 스테이지 설정 로드 + 기믹 생성
        currentStageConfig = StageConfig.Get(session != null ? session.CurrentLoop : 1);
        currentGimmick?.OnStageEnd(); // 이전 기믹 정리
        // 5단 꺾기에서는 기믹 비활성화
        if (stage == 5)
            currentGimmick = null;
        else
            currentGimmick = StageGimmick.Create(currentStageConfig.Gimmick, this);

        stage3FirstPickCount = -1; // 3단 서브라운드 리셋

        // [P1] 세션 단계 갱신 + 사이드 패널 반영
        if (session != null)
            session.CurrentStageInLoop = stage;
        SidePanelUI.Instance?.Refresh();
        GameUI.Instance?.UpdateProgressDots(currentStage); // v9(260703): 단계 프로그레스 갱신

        // 게이지 강제 리셋 (스킵 등으로 Scatter 중간에 전환 시)
        scatterSystem.ResetGauge();

        // 모든 돌 활성화 + 초기 상태 복원
        ResetAllStones();
        backgroundManager?.ApplyStage(currentStageConfig); // v8-2: 배경 무드 갱신
        BootCurtain.Instance?.FadeOut(0.6f); // v10: 부드럽게 (SmoothStep + 0.6s)
        currentGimmick?.OnStageStart(stage); // ResetAllStones 이후 호출 — 색 배정이 리셋에 덮이지 않도록

        TestLogger.Instance?.LogStageChange(stage);
        TestLogger.Instance?.BeginStageAttempt(stage);

        // 시작 연출 → 딜레이 후 실제 게임 진입
        transitionCoroutine = StartCoroutine(DoStageIntro(stage));
    }

    private IEnumerator DoStageIntro(int stage)
    {
        isTransitioning = true;

        // 사운드: 단계 인트로
        if (stage == 5)
            AudioManager.Instance?.PlayStage5Intro();
        else
            AudioManager.Instance?.PlayStageIntro();

        // UI 연출 시작
        GameUI.Instance?.ShowStageIntro(stage);

        float duration = stage == 5 ? stage5IntroDuration : stageIntroDuration;
        yield return new WaitForSeconds(duration);

        isTransitioning = false;
        transitionCoroutine = null;

        // 실제 게임 시작
        if (stage != 5)
        {
            SetPhase(GamePhase.Scatter);
        }
        else if (stage == 5)
        {
            stage5Step = 0;

            foreach (var stone in stones)
            {
                stone.SetState(Stone.State.InHand);
                stone.Rb.isKinematic = true;
                stone.Rb.useGravity = false;
                stone.transform.SetParent(handController.transform);
                stone.transform.localPosition = Vector3.zero;
            }

            Debug.Log("[GameManager] Stage 5 (꺾기) started! Click to toss all 5 stones.");
            SetPhase(GamePhase.Stage5Throw);
        }

        Debug.Log($"[GameManager] Stage {stage} started. Phase: {currentPhase}");
    }

    public void SetPhase(GamePhase phase)
    {
        // M1-S7: 낙 대기 중에는 다른 페이즈 전환을 막는다(첫 사유 유지, F6). 실패 확정은 FinishNakWait만 건다.
        if (isNakPending && !nakFinishing)
        {
            Debug.Log($"[GameManager] SetPhase {phase} ignored (nak pending)");
            return;
        }
        var prevPhase = currentPhase;
        currentPhase = phase;
        TestLogger.Instance?.LogPhaseChange(prevPhase.ToString(), phase.ToString());
        Debug.Log($"[GameManager] Phase changed to: {phase}");

        // UI 가이드 텍스트 푸시
        PushGuideText(phase);

        switch (phase)
        {
            case GamePhase.Scatter:
                handController.ResetHand();
                scatterSystem.BeginScatter();
                break;
            case GamePhase.PickStones:
                currentGimmick?.OnPickPhaseStart(); // v4: 기믹 훅
                break;
            case GamePhase.Catch:
                // BeginCatch는 HandController.DoThrow에서 직접 호출
                break;
            case GamePhase.Stage5Throw:
                handController.BeginStage5Throw();
                break;
            case GamePhase.Stage5Catch:
                // 코루틴이 이미 진행 중 — 별도 처리 불필요
                break;
            case GamePhase.Failed:
                OnFailed();
                break;
            case GamePhase.StageComplete:
                OnStageComplete();
                break;
        }
    }

    private void PushGuideText(GamePhase phase)
    {
        if (GameUI.Instance == null) return;

        // v12b: 기믹이 가이드를 직접 제어하면(Sequence 순서대로 잡기) 페이즈 자동 가이드로 덮지 않는다.
        if (currentGimmick != null && currentGimmick.OverridesGuideText) return;

        // v10 다국어: 조작 가이드 자막 → 로컬라이제이션 키 (push 시점 현재 언어로 조회)
        string guide = phase switch
        {
            GamePhase.Scatter => LocalizationManager.L("guide.scatter"),
            GamePhase.PickThrowStone => LocalizationManager.L("guide.pick_throw"),
            GamePhase.Throw => LocalizationManager.L("guide.throw"),
            GamePhase.PickStones => currentStage switch
            {
                1 => LocalizationManager.L("guide.pick_1"),
                2 => LocalizationManager.L("guide.pick_2"),
                3 => LocalizationManager.L("guide.pick_3"),
                4 => LocalizationManager.L("guide.pick_4"),
                _ => LocalizationManager.L("guide.pick_stones")
            },
            GamePhase.Catch => LocalizationManager.L("guide.catch"),
            GamePhase.Stage5Throw => stage5Step switch
            {
                0 => LocalizationManager.L("guide.s5_throw_palm"),
                2 => LocalizationManager.L("guide.s5_throw_back"),
                _ => LocalizationManager.L("guide.s5_throw_default")
            },
            GamePhase.Stage5Catch => stage5Step switch
            {
                1 => LocalizationManager.L("guide.s5_catch_back"),
                3 => LocalizationManager.L("guide.s5_catch_snatch"),
                _ => LocalizationManager.L("guide.s5_catch_default")
            },
            _ => null
        };

        // v9(260703): 기본 조작 자막은 첫 삶(루프 1)에만 표시. 15살+는 이미 조작을 익혔으므로 숨김.
        // v19: 나이가 단마다 +1 되므로 (11~14살도 첫 삶) 판정 기준을 나이 → 루프로 교체.
        bool showBasicGuide = session != null && session.CurrentLoop == 1;
        if (guide != null && showBasicGuide)
            GameUI.Instance.UpdateGuideText(guide);
        else
            GameUI.Instance.HideGuideText();
    }

    private void OnFailed()
    {
        if (isAllClear) return; // ALL CLEAR 이후 실패 무시
        if (isTransitioning) return; // 이미 실패 전환 중이면 중복 실패 무시
        Debug.Log("[GameManager] FAILED! Resetting to Stage 1.");

        // [P1] 세션: 해당 루프 1단으로 리셋 (나이/루프 유지)
        session?.OnFail();
        SidePanelUI.Instance?.Refresh();

        // M1-S7: 낙하 연출이 판 뒤로 보낸 돌 복구(z·물리 플래그). 떨어져 숨은 돌은 실패 화면 동안 숨긴 채로 두고,
        // 다음 StartStage에서 다시 놓일 때 보이게 한다(사용자 결정 2026-10-28).
        nakPresenter?.RestoreAll(keepFallenHidden: true);
        ResetAllStones(revealStones: false);

        // v12b: 실패도 스테이지 종료 — 기믹 UI/오브젝트(공기구성 헤더·번호 라벨 등)를 즉시 정리한다.
        // (기존엔 StartStage(1)까지 지연돼 실패/회귀 연출 동안 잔존.) null 대입으로 StartStage 이중 OnStageEnd 방지.
        currentGimmick?.OnStageEnd();
        currentGimmick = null;

        transitionCoroutine = StartCoroutine(DoFailTransition());
    }

    private IEnumerator DoFailTransition()
    {
        isTransitioning = true;

        AudioManager.Instance?.PlayFail();
        GameUI.Instance?.ShowFail(lastFailReason);
        // v18: 실패를 몸으로 전달한다. 대기 시간(failDuration 1.5초) 안에서 끝나므로
        // 기획서 v11 §8의 "실패는 즉시 재시작"을 더 늦추지 않는다.
        ScreenShake.PlayFailImpact();

        yield return new WaitForSeconds(failDuration);

        // 회귀 연출: Fade Out → "인생을 다시 시작합니다" → Fade In
        GameUI.Instance?.ShowRegressionTransition();
        yield return new WaitForSeconds(2.5f); // 0.5 fade out + 1.5 text + 0.5 fade in

        isTransitioning = false;
        transitionCoroutine = null;

        StartStage(1);
    }

    /// <summary>보드 하단에 보이지 않는 벽 생성 (돌이 아래로 굴러 떨어지는 것만 방지)</summary>
    private void CreateBoardBottomWall()
    {
        if (boardTransform == null) return;

        float boardCenterX = boardTransform.position.x;
        float boardBottomY = boardTransform.position.y - 3.05f; // boardSize.y / 2

        var wallGo = new GameObject("BoardBottomWall");
        wallGo.transform.position = new Vector3(boardCenterX, boardBottomY - 0.25f, 0f);
        var col = wallGo.AddComponent<BoxCollider>();
        col.size = new Vector3(12f, 0.5f, 2f); // 넓고 얇은 벽
        // Rigidbody 없음 = Static Collider (움직이지 않음)
    }

    // v29: 0.3 → 0.345 (+15%) — 보드를 아트 정합(원근 0.54)으로 되돌리며 뒤쪽 돌의 절대 크기를
    // 보완(사용자 선택). 판정(돌 중심 거리)·뿌리기 간격(보드 단위)은 돌 크기와 무관.
    private static readonly Vector3 StoneOriginalScale = new Vector3(0.345f, 0.345f, 0.345f);

    /// <param name="revealStones">false = 숨긴 돌을 그대로 둔다(실패 화면). StartStage는 true — 곧바로 손에 쥐거나 배치한다.</param>
    private void ResetAllStones(bool revealStones = true)
    {
        handController.ResetHand();

        // v4: 스테이지별 돌 개수 설정 (5단 꺾기는 항상 5개)
        int stoneCount = (currentStage == 5) ? 5
            : (currentStageConfig != null ? currentStageConfig.TotalStones : 5);
        stones = StonePool.Instance != null ? StonePool.Instance.Activate(stoneCount) : stones;

        // v31: 판 색에 묻히는 스테이지는 기본 돌 색을 바꾼다(Activate가 기본색으로 되돌린 직후).
        Color? tint = currentStageConfig != null ? currentStageConfig.Look.StoneTint : null;

        foreach (var stone in stones)
        {
            if (tint.HasValue) stone.SetColorRGB(JitterTint(tint.Value));
            stone.transform.SetParent(null);
            stone.transform.localScale = StoneOriginalScale; // 5단 스케일 변동 복원
            // 리뷰 반영(안전장치): 낙하 연출이 숨긴 돌·뿌리기 회전이 RestoreAll을 거치지 않는 경로로도 남지 않게
            if (revealStones) stone.SetRendererVisible(true);
            stone.RandomizeRestPose();   // 2026-11-19: identity 대신 새 자세 — 뿌리기·5단이 이 자세를 기준으로 쓴다
            stone.SetState(Stone.State.OnBoard);
            stone.Rb.linearVelocity = Vector3.zero;
            stone.Rb.angularVelocity = Vector3.zero;
        }
    }

    /// <summary>Stone.Awake의 기본색 지터와 같은 폭 — 다섯 개가 완전히 같은 색이면 공산품처럼 보인다.</summary>
    private static Color JitterTint(Color c)
    {
        Color.RGBToHSV(c, out float hue, out float sat, out float val);
        hue = Mathf.Repeat(hue + Random.Range(-0.015f, 0.015f), 1f);
        sat = Mathf.Clamp01(sat * Random.Range(0.92f, 1.08f));
        val = Mathf.Clamp01(val * Random.Range(0.94f, 1.06f));
        return Color.HSVToRGB(hue, sat, val);
    }

    /// <summary>
    /// 5단 내부 단계 진행: 각 단계 완료 시 step++ (0→1→2→3)
    /// </summary>
    public void AdvanceStage5Step()
    {
        stage5Step++;
        Debug.Log($"[GameManager] Stage 5 step advanced to {stage5Step}.");
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// 디버그 전용: 현재 루프의 5단 클리어 처리.
    /// GameManager.OnStageComplete()와 동일한 흐름을 타도록 currentStage=5로 맞춘 뒤 호출.
    /// IsGameClear 분기 및 전환 코루틴이 정상 작동한다.
    /// v12-fix: 재진입 가드 — 전환 중 또는 ALL CLEAR 후 다중 클릭 시 코루틴 경합/age 중복 증가 방지.
    /// </summary>
    public void DebugCompleteCurrentLoop()
    {
        if (isTransitioning || isNakPending || transitionCoroutine != null || isAllClear)   // M2: 낙 대기 중 포함
        {
            Debug.Log("[GameManager] DebugCompleteCurrentLoop ignored — already transitioning or all-clear.");
            return;
        }
        currentStage = 5;
        OnStageComplete();
    }
#endif

    private void OnStageComplete()
    {
        TestLogger.Instance?.CompleteStageAttempt();

        // [P1] 세션 상태 갱신 (나이++, 5단이면 루프++)
        session?.OnStageComplete(currentStage);
        // [Phase B] 채도 갱신
        AgeSaturationController.Instance?.UpdateSaturation(session != null ? session.CurrentAge : 0);
        SidePanelUI.Instance?.Refresh();

        currentGimmick?.OnStageEnd(); // v4: 기믹 정리
        // 5단 꺾기 후에는 currentGimmick==null이므로 잔여 override 직접 정리
        handController?.ClearAllOverrides();

        int nextStage = currentStage + 1;
        if (nextStage > 5)
        {
            // v4: 60살(10스테이지 5단 완료 후) 도달 시 게임 클리어
            if (session != null && session.IsGameClear)
            {
                Debug.Log("[GameManager] GAME CLEAR! Age 60 reached!");
                transitionCoroutine = StartCoroutine(DoAllClearTransition());
                return;
            }

            // v4: 5단 클리어 + 아직 55살 미만 → 다음 스테이지 번호로 멘트 가져오기
            Debug.Log($"[GameManager] Stage {session?.CurrentLoop} started! (Age={session?.CurrentAge})");
            int nextLoopNum = session != null ? session.CurrentLoop : 1;
            var nextConfig = StageConfig.Get(nextLoopNum);
            if (nextConfig != null && !string.IsNullOrEmpty(nextConfig.LocalizedStoryMent))
            {
                transitionCoroutine = StartCoroutine(DoClearThenMent(nextConfig.LocalizedStoryMent)); // v10 다국어
            }
            else
            {
                transitionCoroutine = StartCoroutine(DoClearTransition(1));
            }
            return;
        }

        Debug.Log($"[GameManager] Stage {currentStage} complete! Moving to stage {nextStage}.");
        transitionCoroutine = StartCoroutine(DoClearTransition(nextStage));
    }

    private IEnumerator DoClearTransition(int nextStage)
    {
        isTransitioning = true;

        AudioManager.Instance?.PlayStageClear();
        GameUI.Instance?.ShowClear();

        yield return new WaitForSeconds(clearDuration);

        isTransitioning = false;
        transitionCoroutine = null;

        StartStage(nextStage);
    }

    private IEnumerator HideHandNextFrame()
    {
        yield return null; // 다른 스크립트의 Start() 완료 대기
        handController?.gameObject.SetActive(false);
    }

    private IEnumerator DoClearThenMent(string ment)
    {
        isTransitioning = true;

        AudioManager.Instance?.PlayStageClear();
        GameUI.Instance?.ShowClear();

        yield return new WaitForSeconds(clearDuration);

        // 멘트 표시 → 탭 완료 시 다음 루프
        bool mentDone = false;
        StoryMentUI.Instance?.Show(ment, () => mentDone = true);
        yield return new WaitUntil(() => mentDone);

        isTransitioning = false;
        transitionCoroutine = null;

        StartStage(1);
    }

    private IEnumerator DoAllClearTransition()
    {
        isTransitioning = true;
        isAllClear = true;
        PlayerPrefs.SetInt("EndingSeen", 1); // v9(260703): 홈화면 묘지 버튼 활성화 조건
        PlayerPrefs.Save();

        // 값을 즉시 캡처 (이후 session이 리셋되어도 안전)
        float clearTime = session != null ? session.ElapsedTime : 0f;
        int regressionCount = session != null ? session.RegressionCount : 0;

        // BGM 페이드아웃 (all_clear 징글이 깔끔하게 들리도록)
        AudioManager.Instance?.StopGameplayBGM(true);
        AudioManager.Instance?.PlayAllClear();
        GameUI.Instance?.ShowAllClear();

        // 놀림 메시지 5초 표시 후 이름 입력으로 전환
        yield return new WaitForSeconds(5f);

        // v19: 여기서부터 납골당이 뜰 때까지 **검은 막을 계속 세워 둔다**.
        // 예전엔 HideOverlay로 막을 걷어서, 주마등이 뜨기 전·연출과 연출 사이마다
        // 플레이하던 배경(55살 방 등)이 한두 프레임씩 그대로 비쳤다(2026-08-25 지적).
        GameUI.Instance?.BeginEndingBlackout();

        // v9(260703): 주마등 — 인생 스테이지 배경을 오른쪽→왼쪽으로 흘려보냄
        if (LifePanoramaUI.Instance != null)
        {
            bool panoramaDone = false;
            LifePanoramaUI.Instance.Show(() => panoramaDone = true);
            yield return new WaitUntil(() => panoramaDone);
        }

        // v18: 시안 "생 종료" 화면 (Figma 572:647) — 주마등 뒤, 크레딧 앞.
        // 생이 지나가는 걸 보고 나서 듣는 마무리라 이 자리다.
        if (GameUI.Instance != null)
        {
            bool lifeEndDone = false;
            GameUI.Instance.ShowLifeEnd(() => lifeEndDone = true);
            yield return new WaitUntil(() => lifeEndDone);
        }

        // v9(260703): Credit (역할×4)
        if (GameUI.Instance != null)
        {
            bool creditDone = false;
            GameUI.Instance.ShowCredit(() => creditDone = true);
            yield return new WaitUntil(() => creditDone);
        }

        // v18: 시안 "엔딩" 화면 (Figma 572:652) — 크레딧 뒤.
        // 크레딧을 다 보여준 다음이라야 "더 대단한 엔딩은 없다"가 농담으로 성립한다.
        if (GameUI.Instance != null)
        {
            bool jokeDone = false;
            GameUI.Instance.ShowEndingJoke(() => jokeDone = true);
            yield return new WaitUntil(() => jokeDone);
        }

        // 이름 입력 팝업 → 이름 확정 후 레코드 저장 → 묘지 파노라마
        bool nameConfirmed = false;
        NameInputUI.Instance?.Show(clearTime, (name, isTestPlay) =>
        {
            session.PlayerName = name;
            session.IsTestPlay = isTestPlay;
            nameConfirmed = true;
        });

        yield return new WaitUntil(() => nameConfirmed);

        string playerName = session != null ? session.PlayerName : "Player";
        bool testPlay = session != null && session.IsTestPlay;

        if (!testPlay)
        {
            if (!usedStageSkip)
            {
                SupabaseManager.Instance?.PostRecord(playerName, clearTime, regressionCount, success =>
                {
                    if (!success)
                        Debug.LogWarning("[GameManager] PostRecord failed — continuing without record upload.");
                });
            }
            else
            {
                Debug.Log("[GameManager] 스테이지 스킵 사용 — 기록 업로드 생략");
            }
        }

        handController?.gameObject.SetActive(false);
        HandCursorUI.Instance?.SetActive(true);
        GraveyardUI.Instance?.Show(clearTime, playerName, regressionCount, testPlay);

        // 납골당(Overlay 190)이 화면을 덮은 **다음** 프레임에 막을 걷는다.
        // 같은 프레임에 걷으면 캔버스가 아직 안 그려져 한 프레임이 새어 나간다.
        yield return null;
        GameUI.Instance?.EndEndingBlackout();

        yield return null;
        // isTransitioning은 true로 유지
    }

    private InputAction allClearClickAction;

    private void OnEnable()
    {
        allClearClickAction = new InputAction("AllClearClick", InputActionType.Button);
        allClearClickAction.AddBinding("<Mouse>/leftButton");
        allClearClickAction.AddBinding("<Touchscreen>/primaryTouch/press");
        allClearClickAction.performed += OnAllClearClick;
        allClearClickAction.Enable();

        // [P4] ESC 입력
        escAction = new InputAction("Escape", InputActionType.Button);
        escAction.AddBinding("<Keyboard>/escape");
        escAction.performed += OnEscPressed;
        escAction.Enable();
    }

    private void OnDisable()
    {
        allClearClickAction.performed -= OnAllClearClick;
        allClearClickAction.Disable();

        // [P4]
        if (escAction != null)
        {
            escAction.performed -= OnEscPressed;
            escAction.Disable();
        }
    }

    // [P4] ESC 콜백
    private void OnEscPressed(InputAction.CallbackContext ctx)
    {
        // 타이틀 화면에서는 ESC 무시
        if (isInTitleScreen) return;

        // ALL CLEAR 화면에서는 ESC 무시
        if (isAllClear) return;

        // [Online] 이름 입력 중에는 ESC 무시
        if (NameInputUI.Instance != null && NameInputUI.Instance.IsOpen) return;

        PauseMenuUI.Instance?.Toggle();
    }

    // [P4] 외부에서 isPaused 설정 (PauseMenuUI 전용)
    public void SetPaused(bool paused)
    {
        isPaused = paused;
    }

    private void OnAllClearClick(InputAction.CallbackContext ctx)
    {
        if (isInTitleScreen) return;
        if (!isAllClear) return;
        if (isPaused) return; // [P4] 일시정지 중 클릭 무시

        // v10: 엔딩 시퀀스(멘트→주마등→Credit→이름입력) 중 클릭 차단 — DoAllClearTransition이 내내 isTransitioning=true 유지
        if (isTransitioning) return;
        if (NameInputUI.Instance != null && NameInputUI.Instance.IsOpen) return;

        // [Phase B] 멘트 표시 중 클릭 무시
        if (StoryMentUI.Instance != null && StoryMentUI.Instance.IsShowing) return;

        // GraveyardUI가 활성 상태면 자체 처리
        if (GraveyardUI.Instance != null && GraveyardUI.Instance.IsShowing) return;

        RestartGame();
    }

    public void RestartGame() => RestartGame(true);

    /// <summary>게임 리셋. returnToTitle=true → 타이틀 복귀(Go Home), false → 바로 첫 스테이지 재시작(Play Again).</summary>
    public void RestartGame(bool returnToTitle)
    {
        // BGM 즉시 정지 (타이틀에서는 BGM 없음)
        AudioManager.Instance?.StopGameplayBGM(false);

        isAllClear = false;
        isTransitioning = false;
        GameUI.Instance?.HideOverlay();
        if (transitionCoroutine != null)
        {
            StopCoroutine(transitionCoroutine);
            transitionCoroutine = null;
        }

        GraveyardUI.Instance?.Hide();

        // 기믹 정리 (방해물/도망/가짜돌 등 씬 잔여물 제거)
        currentGimmick?.OnStageEnd();
        currentGimmick = null;
        handController?.ClearAllOverrides();

        // 세션 전체 초기화 (이름 입력은 엔딩 후)
        session?.ResetAll();
        usedStageSkip = false; // 다시하기/홈복귀 — 스킵 사용 플래그 리셋 (Play Again은 StartGameFromTitle에서 재리셋)
        // [Phase B] 채도 리셋
        AgeSaturationController.Instance?.ResetSaturation();
        SidePanelUI.Instance?.Refresh();

        if (returnToTitle)
        {
            isInTitleScreen = true;
            handController?.gameObject.SetActive(false);
            HandCursorUI.Instance?.SetActive(true);
            TitleScreenUI.Instance?.Show();
        }
        else
        {
            // v9(260703) Play Again: 타이틀을 거치지 않고 바로 첫 스테이지부터
            StartGameFromTitle();
        }
    }
}

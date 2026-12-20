using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 손 컨트롤러: 커서 추종 + 자동 줍기 판정
/// 기획서: 팔(검은 사각형) + 손바닥(노란 원). 커서를 따라다니며 범위 안 돌 자동 줍기.
/// 줍기 완료 시 제자리에서 받기 모드 전환 → 플레이어가 직접 이동.
/// </summary>
public partial class HandController : MonoBehaviour
{
    [Header("Board Bounds")]
    [SerializeField] private Vector2 boardMin = new Vector2(-4f, -9f);
    [SerializeField] private Vector2 boardMax = new Vector2(4f, -1f); // v11: y는 BoardBounds.SkyFloorY로 이전. x는 미사용.

    [Header("Throw Settings")]
    [SerializeField] private float throwPeakY = 8f;        // 최고점 Y (하늘 영역 상단)
    // 2026-11-16 밸런스 A2: 씬 1.0/1.5 → 0.85/1.3 (전 단 체공 −14%). 씬 직렬화값이 우선이라 씬도 같이 바꿨다.
    [SerializeField] private float throwUpDuration = 0.85f;
    [SerializeField] private float throwDownDuration = 1.3f;
    private float throwDownDurationOverride = -1f;
    // 2026-11-15 단별 체공 배율 (1~4단). "누르는 순간 집기"로 줍기 횟수 = 시간 비용이 됐으므로
    // 줍는 개수가 많은 단일수록 체공을 늘린다. 올라가기·내려오기 둘 다에 곱한다(궤적 모양 유지).
    // 기믹 오버라이드(중력·모노톤) 위에도 곱해진다 → 기믹 고유의 빠름/느림 대비는 유지.
    // 2026-11-16 밸런스 A1: 1.15/1.25/1.35 → 1.05/1.1/1.15. 같은 날 2초 쓸어담기가 들어와
    //   줍기를 푼 보정이 이 배율과 2중으로 걸려 있었다("노잼 — 너무 쉽다" 피드백).
    private static readonly float[] airtimeMultiplierPerStage = { 1.0f, 1.05f, 1.1f, 1.15f };
    // 2026-11-16 밸런스 1: 내려오기 속도를 던질 때마다 1.0~1.3배 사이로 랜덤(= 낙하 시간 ×0.77~1.0).
    //   기믹 오버라이드 위에도 곱해진다(사용자 결정 — 40살 무게 구간은 안 겹침, 55살 포함). 5단은 별도 코드라 무관.
    private const float FallSpeedRandomMax = 1.3f;
    // 2026-11-16 밸런스 A4: 던진 돌이 수직이 아니라 옆(보드 x)으로 이만큼 흘러 떨어진다. 그림자가 따라가 조준선은 유지.
    //   손바닥 반경 0.8 / 손 반경 1.6이라 가만히 있으면 0.8 넘게 흐른 판은 손가락(튕김)이 된다 → 따라가야 받는다.
    //   2026-11-16 직접 검증: 0.4~1.2면 절반쯤은 가만히 있어도 받혀서 0.6~1.4로 넓혔다(사용자 결정).
    private const float ThrowDriftMin = 0.6f, ThrowDriftMax = 1.4f;
    // 5단 꺾기는 이번 밸런스 범위 밖 — A2 이전 씬 값(1.0/1.5)에 고정해 체감을 보존한다("5단 아주 안정적").
    private const float Stage5ThrowUpDuration = 1.0f, Stage5ThrowDownDuration = 1.5f;
    /// <summary>오버라이드 없는 기본 낙하 시간(씬 직렬화값). 기믹이 배율 기준으로 쓴다.</summary>
    public float BaseThrowDownDuration => throwDownDuration;
    private static float AirtimeMultiplier(int stage)
    {
        int i = stage - 1;
        return (i >= 0 && i < airtimeMultiplierPerStage.Length) ? airtimeMultiplierPerStage[i] : 1f;
    }
    public enum ThrowDownCurveMode { EaseIn, Linear, EaseOut }
    private ThrowDownCurveMode throwDownCurveMode = ThrowDownCurveMode.EaseIn;
    private float maxMoveSpeed = -1f;      // 음수 = 무제한
    private float moveSmoothFactor = -1f;  // 음수 = 즉시 추종
    private HandGhostPool ghostPool;

    [Header("Catch Settings")]
    [SerializeField] private float catchAreaY = 2f;         // 받기 영역 Y (하늘/보드 경계)

    private Camera mainCamera;
    private HandModelBuilder handModel;
    private InputAction pointerAction;
    private InputAction clickAction;
    private Coroutine fingerFoldCoroutine;

    private List<Stone> pickedStones = new List<Stone>();
    private Stone throwStone;
    private CatchSystem catchSystemRef;
    private CatchSystem CatchSystemRef
        => catchSystemRef != null ? catchSystemRef : (catchSystemRef = FindFirstObjectByType<CatchSystem>());
    private bool isOnBoard;
    private bool isCatchMode;
    private bool isHolding;  // 클릭 Hold 상태
    // 2026-11-15 "누르는 순간 집기": 누를 때 1번만 줍기 판정한다. 누른 채 쓸고 지나가며 줍지 못하게.
    // (기존엔 Hold 중 매 프레임 판정 → 커서가 돌 위를 지나가기만 해도 다 주워져 난이도가 무너졌다)
    private bool pickArmed;
    // 2026-11-15 피드백 2차: 바닥 돌 줍기(PickStones)는 누른 순간부터 SweepWindow초 동안 쓸어담기 허용.
    //   누를 때마다 새로 시작한다(사용자 결정). 시간이 지나면 누른 채로는 더 안 주워진다 → 떼고 다시 눌러야 한다.
    //   던질 돌 고르기(PickThrowStone)는 여전히 누르는 순간 1회 — 쓸다가 2개 걸려 "너무 많이" 실패하는 사고 방지.
    private const float SweepWindow = 2f;
    private float sweepEndTime = -1f;
    private bool suppressCursorFollow; // 뿌리기 토스 중 커서추종 OFF (손 position을 코루틴이 직접 제어)
    private HandShadow handShadow;     // v18: 보드 위 손의 접지 그림자 (= 줍기 판정 원)

    // === 5단 꺾기 전용 ===
    [Header("Stage 5 Settings")]
    // v17: 5단 받기 판정을 보드 좌표 거리로 옮기면서 이 값도 **보드 단위**가 됐다.
    //   화면 단위 1.8은 보드 앞쪽에서 1.8, 뒤쪽에서 3.1에 해당해 사실상 관대함이 달랐다.
    //   사용자 테스트에서 "5단 아주 안정적"이라 체감값을 유지하는 쪽으로 1.8을 그대로 둔다.
    [SerializeField] private float stage5CatchRadius = 1.8f;    // 5개 동시 캐치 반경 (보드 단위, 손등 받기 시 2배)
    [SerializeField] private float stage5BackhandScaleMultiplier = 2f; // 5단 받기 시 **판정 반경** 배율 (받기·낚아채기)
    // 2026-10-30 기획 피드백 "꺾기 때 손이 확 커짐": 3D 손 모델엔 2배가 과했다.
    //   보이는 손만 줄이고 판정 반경은 위 2배 그대로 둔다 — 난이도 불변.
    [SerializeField] private float stage5BackhandVisualScale = 1.3f;   // 5단 받기 시 **보이는 손** 크기 배율
    // v17: 화면 단위 → **보드 단위**. 보드 반너비가 8이므로 같은 숫자라도 의미가 달라진다
    //   (구 화면 1.2 ≈ 보드 1.2 수준으로 비슷하나, 깊이에 따라 화면 폭이 달라지던 문제가 사라진다).
    // 2026-11-25 기획 피드백 "패턴이 커서 매번 비슷하고 화면 밖으로 나가 불편": 3.2 → 2.2 (씬 값도 함께)
    [SerializeField] private float stage5SpreadRange = 2.2f;     // 돌 퍼짐 범위 (보드 단위)
    [SerializeField] private float stage5MinSpacing = 0.8f;      // 돌 최소 간격 (보드 단위) — 씬 값과 맞춤
    [SerializeField] private float stage5MissThreshold = 3.5f;   // catchAreaY - 이 값 아래로 지나가면 실패 (보드 근처까지 허용)

    private bool stage5ClickPending;
    private bool stage5CatchActive;                            // 슬라이드 인 완료 후 true — LateUpdate Y 고정 + X 추종 트리거
    private Coroutine stage5Coroutine;
    private Coroutine throwCoroutine;
    private Coroutine flickCoroutine;
    private Coroutine scatterSquashCoroutine;   // M1-S3 손 펼침 스쿼시
    private bool scatterHitStopWaiting;         // M1-S3 놓은 직후 히트스톱 신호 대기 중
    private bool throwDisarmed;                 // M2-S2 낙 대기 중 — 진행 중인 던지기의 받기 판정 해제(D5 B)
    private Stone throwingStone;                // M2-S2 진행 중인 던지기의 돌·보드 좌표 (강제 착지용)
    private Vector2 throwingBoardPos;

    [Header("Stage 5 Height Settings")]
    [SerializeField] private float stage5HeightStep = 0.6f;   // 돌 간 높이 간격 (부드럽게 모임) — 2026-11-25 1.5 → 0.6

    [Header("Stage 5 Gauge")]
    [SerializeField] private float stage5GaugeSpeed = 1.5f;
    // 2026-11-25: 화면 위 끝 = 카메라 y -1.5 + 직교 7 = 5.5. 이전 5~10(+높이 간격 ±1.5)은 거의 매번 돌이 화면 위로 나갔다.
    //   3~4.2 + ±0.6. 돌 그림 윗변은 이 값보다 약 0.55 높다(반지름+원근, 검증 실측) → 가장 높은 돌 윗변 ≈5.35.
    //   5단 낙하는 시간으로 정해져 있어(Stage5 DoStage5Catch) 받을 시간은 그대로다.
    [SerializeField] private float stage5MinPeakY = 3f;
    [SerializeField] private float stage5MaxPeakY = 4.2f;
    [SerializeField] private float stage5FistGrabRadius = 0.8f;  // 한붓그리기 시 개별 돌 캐치 반경
    [SerializeField] private float stage5BounceForce = 5f;

    private float stage5GaugeValue;
    private bool stage5GaugeActive;
    private bool stage5GaugeGoingUp = true;
    private bool stage5GaugeWaiting;  // Press 대기 중 (게이지 아직 안 시작)
    private bool stage5GaugePending;  // Release로 게이지 확정됨

    public List<Stone> PickedStones => pickedStones;
    public Stone ThrowStone => throwStone;
    public bool IsOnBoard => isOnBoard;
    public bool IsHolding => isHolding;
    public bool IsCatchMode => isCatchMode;
    /// <summary>5단 시퀀스 진행 중인가. 5단은 받기 판정 규칙이 따로라 공용 처리에서 제외할 때 쓴다.</summary>
    public bool IsStage5 => stage5Coroutine != null;

    private void Awake()
    {
        mainCamera = Camera.main;

        // 3D 손 모델 생성
        var modelBuilder = gameObject.AddComponent<HandModelBuilder>();
        modelBuilder.Build();
        handModel = modelBuilder;

        // v18: 손 그림자 — 돌만 발밑이 읽히고 손은 공중에 떠 있던 문제를 없앤다.
        handShadow = gameObject.AddComponent<HandShadow>();

        // Compound collider용 Rigidbody (kinematic — 커서 추종은 transform.position으로)
        var rb = gameObject.GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;

        // 손을 AirLayer(8)에 배치 — InAir/Bouncing 돌(같은 레이어)과 충돌 가능
        // Default(0) 레이어(보드 위 돌)과는 충돌 안 함
        SetLayerRecursive(gameObject, Stone.AirLayer);

        pointerAction = new InputAction("Pointer", InputActionType.Value);
        pointerAction.AddBinding("<Mouse>/position");
        pointerAction.AddBinding("<Touchscreen>/primaryTouch/position");

        clickAction = new InputAction("Click", InputActionType.Button);
        clickAction.AddBinding("<Mouse>/leftButton");
        clickAction.AddBinding("<Touchscreen>/primaryTouch/press");
    }

    private void OnEnable()
    {
        pointerAction.Enable();
        clickAction.Enable();
        clickAction.performed += OnClick;
        clickAction.started += OnClickStarted;
        clickAction.canceled += OnClickCanceled;
    }

    private void OnDisable()
    {
        clickAction.performed -= OnClick;
        clickAction.started -= OnClickStarted;
        clickAction.canceled -= OnClickCanceled;
        pointerAction.Disable();
        clickAction.Disable();
    }

    private void Update()
    {
        if (GameManager.Instance == null) return;

        var phase = GameManager.Instance.CurrentPhase;

        // 위치 기반 모드 전환: PickStones 중 손 Y 위치로 받기/줍기 자동 전환
        if (phase == GameManager.GamePhase.PickStones)
        {
            // catch mode가 아닐 때만 위치 갱신 (catch mode는 LateUpdate에서 처리)
            if (!isCatchMode && !suppressCursorFollow) UpdatePosition();

            // v11-fix2: 하늘 경계 = BoardBounds.SkyFloorY (보드 뒷변)
            // 히스테리시스 0.2 unit: 한 번 catch 모드면 경계 - 0.2 아래로 가야 해제 → chattering 방지
            // v19(0825 피드백): 받기 허용 영역을 보드 앞변(아랫쪽 끝)까지 확장.
            // 던진 돌이 낙하 중(catch phase)이고 줍기 홀드 중이 아니면, 보드 앞변이 경계가 된다.
            // 쓸어담기 중(누른 뒤 SweepWindow초)엔 기존 경계 유지 — 보드 위 쓸기(줍기)가 받기 자세로 끊기면 안 된다.
            // 2026-11-15: 조건을 "누르고 있음" → "쓸기 시간 안"으로 좁혔다. 2초가 지나 더 못 줍는데도 누르고만 있으면
            //   받기 영역이 좁은 채로 남아, 보드 앞쪽에서 받으려다 실패했다(리뷰 지적).
            var catchSys = CatchSystemRef;
            bool sweepActive = isHolding && Time.time < sweepEndTime;
            float boundary = (catchSys != null && catchSys.IsCatchPhase && !sweepActive)
                ? BoardSpace.FrontScreenY
                : BoardBounds.SkyFloorY;
            float skyEnter = boundary;
            float skyExit  = boundary - 0.2f;
            bool inSky = isCatchMode
                ? transform.position.y > skyExit
                : transform.position.y > skyEnter;
            // M2: 낙 대기 중에는 모드를 바꾸지 않는다 — DisarmThrow가 끈 받기 모드·손 콜라이더가 다시 켜지지 않게
            bool canSwitch = !GameManager.Instance.IsNakPending;
            if (canSwitch && inSky && !isCatchMode)
            {
                SetCatchMode(true);
                handModel?.SetCollidersEnabled(true);
            }
            else if (canSwitch && !inSky && isCatchMode)
            {
                SetCatchMode(false);
                handModel?.SetCollidersEnabled(false);
            }
            TryRecatchBounced(catchSys);
        }
        else if (!isCatchMode && !suppressCursorFollow)
        {
            UpdatePosition();
        }

        UpdateRestFold();

        // v18: 위치가 확정된 뒤 한 번만 갱신한다. ApplyBoardPerspective에 두면 받기/5단처럼
        // 그게 호출되지 않는 모드에서 그림자가 마지막 위치에 얼어붙는다.
        UpdateHandShadow();

        // 보드 모드에서만 줍기 판정 (낙 대기 중에는 TryHoldPick*가 IsInputBlocked로 막는다 — D5 B)
        // 누른 직후 첫 Update에서 판정하고(pickNow), 바닥 돌은 이어서 SweepWindow초 동안 매 프레임 판정한다(sweeping).
        // 던질 돌은 pickNow 1회만. 위치 갱신·모드 전환이 끝난 뒤라 손 위치가 이번 프레임 값이다.
        bool pickNow = pickArmed;
        pickArmed = false;
        // 하늘(받기 모드)에서 누른 누름은 쓸기 시간을 주지 않는다 — 누른 채 보드로 내려와 쓸어담는 우회 차단
        if (pickNow && isCatchMode) sweepEndTime = -1f;
        bool sweeping = !pickNow && isHolding && Time.time < sweepEndTime;
        if ((pickNow || sweeping) && !isCatchMode && isHolding)
        {
            if (phase == GameManager.GamePhase.PickThrowStone)
            {
                if (pickNow) TryHoldPickThrowStone();   // 던질 돌은 누르는 순간 1회만
            }
            else if (phase == GameManager.GamePhase.PickStones)
            {
                TryHoldPickStones();
            }
        }

        // Stage 5 게이지: Press(꾹 누름)로 시작, Release(놓음)로 확정
        if (stage5GaugeWaiting)
        {
            bool isPressed = clickAction.IsPressed();

            if (isPressed && !stage5GaugeActive)
            {
                // Press 시작 → 게이지 왕복 시작
                stage5GaugeActive = true;
                stage5GaugeValue = 0f;
                stage5GaugeGoingUp = true;
                GaugeBarUI.Instance?.Show();
            }

            if (stage5GaugeActive)
            {
                // 게이지 왕복
                if (stage5GaugeGoingUp)
                {
                    stage5GaugeValue += stage5GaugeSpeed * Time.deltaTime;
                    if (stage5GaugeValue >= 1f) { stage5GaugeValue = 1f; stage5GaugeGoingUp = false; }
                }
                else
                {
                    stage5GaugeValue -= stage5GaugeSpeed * Time.deltaTime;
                    if (stage5GaugeValue <= 0f) { stage5GaugeValue = 0f; stage5GaugeGoingUp = true; }
                }
                // 5단 게이지는 **던지는 높이**다(HandController.Stage5: peakY를 Lerp).
                // 뿌리기처럼 "너무 좁으면 뭉치고 너무 넓으면 낙" 같은 구간이 없으므로
                // 위험 색을 입히지 않는다 — 없는 위험을 있는 것처럼 말하게 된다.
                GaugeBarUI.Instance?.SetValue(stage5GaugeValue, showRisk: false);
            }

            if (!isPressed && stage5GaugeActive)
            {
                // Release → 게이지 확정
                stage5GaugeActive = false;
                stage5GaugePending = true;
                GaugeBarUI.Instance?.ConfirmPunch(); // v20: 확정 펀치 후 스스로 숨는다
            }
        }
    }

    private void UpdatePosition()
    {
        Vector2 screenPos = pointerAction.ReadValue<Vector2>();
        Vector3 targetPos = mainCamera.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, 10f));
        targetPos.z = -0.5f;

        Vector3 finalPos = targetPos;
        if (moveSmoothFactor > 0f)
            finalPos = Vector3.Lerp(transform.position, targetPos, moveSmoothFactor * Time.deltaTime);
        if (maxMoveSpeed > 0f)
            finalPos = Vector3.MoveTowards(transform.position, finalPos, maxMoveSpeed * Time.deltaTime);
        finalPos.z = -0.5f;

        transform.position = finalPos;
        ApplyBoardPerspective(finalPos);
        handModel?.SyncHitboxPosition(finalPos);
        ghostPool?.OnHandMoved(finalPos);
    }

    /// <summary>보드 위 손 크기를 돌과 **같은 원근**으로 맞춘다.
    ///
    /// 손만 화면 크기로 고정돼 있으면, 뒤쪽에서 손 그림은 그대로인데 판정(보드 단위)은 좁아져
    /// "분명히 손 안인데 안 잡히는" 어긋남이 생긴다. 돌이 이미 원근을 따르므로 손도 따라야
    /// 보이는 것과 판정이 같아진다.</summary>
    private void ApplyBoardPerspective(Vector3 handPos)
    {
        if (handModel == null) return;
        Vector2 board = BoardSpace.ToBoard(new Vector2(handPos.x, handPos.y));
        // 손은 보드 밖(하늘·아래 여백)으로도 나가므로 깊이를 보드 범위로 가둔다.
        // 안 그러면 외삽으로 손이 0에 수렴하거나 과장되게 커진다.
        board.y = Mathf.Clamp(board.y, -BoardSpace.LogicalDepth * 0.5f, BoardSpace.LogicalDepth * 0.5f);
        handModel.SetPerspectiveScale(BoardSpace.Current.PerspectiveScale(board, 0f));
    }

    /// <summary>v18 — 손 그림자를 판정과 **같은 기준점·같은 반경**으로 갱신한다.
    ///
    /// 그림자가 판정보다 크거나 작으면 "보이는 것 = 판정"이 깨져 오히려 거짓 정보를 준다.
    /// 그래서 중심은 <see cref="IsStoneUnderHand"/>와 같은 손바닥 중심, 반경은 같은
    /// <see cref="PickRadiusBoard"/>를 쓴다. 여기서만 원근 배율을 곱해 화면 크기로 바꾼다.
    ///
    /// 받기/5단에서는 손이 하늘에 있어 보드 그림자가 거짓말이 된다 → 끈다.</summary>
    private void UpdateHandShadow()
    {
        if (handShadow == null || handModel == null) return;

        if (isCatchMode || stage5Coroutine != null)
        {
            handShadow.SetShadow(Vector3.zero, 0f, 0f, 0f);
            return;
        }

        Vector3 palm = handModel.GetPalmCenter();
        Vector2 palmBoard = BoardSpace.ToBoard(new Vector2(palm.x, palm.y));

        // 보드를 벗어나면 잦아든다 — 하늘로 올린 손 밑에 그림자가 붙어 있으면 깊이를 거짓으로 읽는다.
        float hw = BoardSpace.LogicalWidth * 0.5f;
        float hd = BoardSpace.LogicalDepth * 0.5f;
        float outX = Mathf.Max(0f, Mathf.Abs(palmBoard.x) - hw);
        float outY = Mathf.Max(0f, Mathf.Abs(palmBoard.y) - hd);
        const float FadeOverBoardUnits = 1.2f;
        float strength = 1f - Mathf.Clamp01(Mathf.Max(outX, outY) / FadeOverBoardUnits);

        // 판정은 **보드 공간의 원**이지만 화면에 투영하면 세로로 눌린 타원이 된다.
        //   가로: 보드 x 1칸이 화면에서 차지하는 폭 → 깊이에 따라 달라진다(원근 배율).
        //   세로: 보드 깊이 전체가 화면 세로 |Front-Back|에 매핑 → 깊이와 무관한 상수 배율.
        // 정원으로 그리면 세로 도달 범위를 2.5배쯤 과장해 오히려 거짓 정보를 준다.
        float persp = BoardSpace.Current.PerspectiveScale(BoardSpace.ClampToBoard(palmBoard), 0f);
        float depthSquash = Mathf.Abs(BoardSpace.FrontScreenY - BoardSpace.BackScreenY) / BoardSpace.LogicalDepth;
        handShadow.SetShadow(palm, PickRadiusBoard * persp, PickRadiusBoard * depthSquash, strength);
    }

    // === Hold + Bounds 줍기 입력 ===

    private void OnClickStarted(InputAction.CallbackContext ctx)
    {
        if (GameManager.Instance == null) return;
        if (GameManager.Instance.IsPaused) return;
        if (GameManager.Instance.IsInputBlocked) return;

        var phase = GameManager.Instance.CurrentPhase;
        if (phase == GameManager.GamePhase.PickThrowStone || phase == GameManager.GamePhase.PickStones)
        {
            isHolding = true;
            pickArmed = true;        // 이번 누름의 줍기 판정 1회 (Update에서 소모)
            sweepEndTime = Time.time + SweepWindow; // 바닥 돌은 지금부터 SweepWindow초 쓸어담기
            AnimateFingerFold(true); // 손가락 접힘
            // Collider는 켜지 않음 — 손바닥 중심 거리로 판정 (물리 밀어냄 방지)
        }
    }

    private void OnClickCanceled(InputAction.CallbackContext ctx)
    {
        if (!isHolding) return;
        isHolding = false;
        sweepEndTime = -1f;
        AnimateFingerFold(false); // 손가락 펼침

        if (GameManager.Instance == null) return;
        var phase = GameManager.Instance.CurrentPhase;

        // PickThrowStone: Hold 해제 시 돌 1개 잡혔으면 던지기로
        if (phase == GameManager.GamePhase.PickThrowStone)
        {
            if (throwStone != null)
            {
                // 1개 잡힘 → Throw 페이즈 전환
                GameManager.Instance.SetPhase(GameManager.GamePhase.Throw);
            }
            // 0개: 아무 일 없음 (다시 Hold 가능)
        }
        // PickStones: 받기 모드 전환은 위치 기반 (Update에서 Y 체크)
        // Hold 해제 시 별도 처리 없음 — 하늘로 올라가면 자동 전환
    }

    // === Hold + Bounds 줍기 (Phase C) ===

    /// <summary>던질 돌 1개 잡기: **누르는 순간** 돌 중심이 손바닥 안에 있으면 줍기 (빈 곳이면 다시 누른다)</summary>
    private void TryHoldPickThrowStone()
    {
        if (throwStone != null) return;
        if (GameManager.Instance.IsInputBlocked) return;
        if (handModel == null) return;

        var allStones = GameManager.Instance.Stones;
        if (allStones == null) return;

        int coveredCount = 0;
        Stone coveredStone = null;

        foreach (var stone in allStones)
        {
            if (stone.CurrentState != Stone.State.OnBoard) continue;

            // v17: 화면 Bounds → 보드 좌표 거리 (IsStoneUnderHand 주석 참고)
            if (IsStoneUnderHand(stone))
            {
                coveredCount++;
                coveredStone = stone;
            }
        }

        if (coveredCount == 1)
        {
            // v12b: 기믹이 던지는 돌을 지정하면 검증 (Stage 4 순서대로 잡기: 검정 돌만 허용)
            var throwGimmick = GameManager.Instance.CurrentGimmick;
            if (throwGimmick != null && !throwGimmick.ValidateThrowPick(coveredStone))
            {
                isHolding = false;
                AnimateFingerFold(false);
                AudioManager.Instance?.PlayPickExcess();
                TestLogger.Instance?.LogFailure("wrong_throw_stone");
                GameManager.Instance.SetFailReason("던지는 돌(검정)부터 집어야 한다!");
                GameManager.Instance.SetPhase(GameManager.GamePhase.Failed);
                return;
            }

            throwStone = coveredStone;
            throwStone.SetState(Stone.State.InHand);
            throwStone.transform.SetParent(transform);
            throwStone.transform.localPosition = Vector3.zero;
            AudioManager.Instance?.PlayStonePickThrow();
            TestLogger.Instance?.LogStoneState(throwStone.StoneIndex, "picked_as_throw", throwStone.transform.position);
            // 1개 잡기 성공 → 자동으로 던져짐
            isHolding = false;
            AnimateFingerFold(false);
            GameManager.Instance.SetPhase(GameManager.GamePhase.Throw);
        }
        else if (coveredCount >= 2)
        {
            isHolding = false;
            AnimateFingerFold(false);
            AudioManager.Instance?.PlayPickExcess();
            TestLogger.Instance?.LogFailure("pick_throw_excess");
            GameManager.Instance.SetFailReason("돌을 너무 많이 집었다!");
            GameManager.Instance.SetPhase(GameManager.GamePhase.Failed);
        }
    }

    /// <summary>바닥 돌 줍기: 손바닥 범위 안(돌 중심 기준)에 있는 돌을 줍는다.
    /// 누른 순간 + 누른 뒤 SweepWindow초 동안 매 프레임 호출된다(쓸어담기). 그 뒤엔 떼었다가 다시 눌러야 한다.</summary>
    private void TryHoldPickStones()
    {
        if (GameManager.Instance.IsInputBlocked) return;
        if (handModel == null) return;

        var allStones = GameManager.Instance.Stones;
        if (allStones == null) return;
        int required = GameManager.Instance.RequiredPickCount;

        foreach (var stone in allStones)
        {
            if (stone.CurrentState != Stone.State.OnBoard) continue;
            if (pickedStones.Contains(stone)) continue;

            // v17: 화면 Bounds → 보드 좌표 거리 (IsStoneUnderHand 주석 참고)
            if (IsStoneUnderHand(stone))
            {
                // v4: 기믹 ValidatePick — Add 전에 먼저 확인
                if (GameManager.Instance != null)
                {
                    var gimmick = GameManager.Instance.CurrentGimmick;
                    if (gimmick != null && !gimmick.ValidatePick(stone))
                    {
                        // 기믹이 거부한 돌 — 즉시 실패 (가짜 돌 줍기 등)
                        isHolding = false;
                        AnimateFingerFold(false);
                        AudioManager.Instance?.PlayPickExcess();
                        TestLogger.Instance?.LogFailure("gimmick_invalid_pick");
                        GameManager.Instance.SetFailReason("잘못된 돌을 집었다!");
                        GameManager.Instance.SetPhase(GameManager.GamePhase.Failed);
                        return;
                    }
                }

                pickedStones.Add(stone);
                stone.SetState(Stone.State.InHand);
                stone.transform.SetParent(transform);
                stone.transform.localPosition = Vector3.up * 0.3f * pickedStones.Count;
                AudioManager.Instance?.PlayStonePick(pickedStones.Count);
                TestLogger.Instance?.LogStoneState(stone.StoneIndex, "hold_picked", stone.transform.position);

                // v4: 기믹에 줍기 알림 (FleeGimmick 등 첫 줍기 트리거)
                GameManager.Instance?.NotifyStonePicked(stone);

                // 3단 첫 줍기: 1 or 3 허용 (2는 받기 시 CatchSystem이 검증)
                // 줍는 도중 2를 거쳐야 3에 도달하므로, 여기서는 4+ 초과만 차단
                if (required < 0)
                {
                    if (pickedStones.Count >= 4)
                    {
                        isHolding = false;
                        AnimateFingerFold(false);
                        AudioManager.Instance?.PlayPickExcess();
                        TestLogger.Instance?.LogFailure($"stage3_pick_excess_{pickedStones.Count}");
                        GameManager.Instance.SetFailReason("돌을 너무 많이 집었다!");
                        GameManager.Instance.SetPhase(GameManager.GamePhase.Failed);
                        return;
                    }
                }
                else
                {
                    // 초과 → 즉시 실패
                    if (pickedStones.Count > required)
                    {
                        isHolding = false;
                        AnimateFingerFold(false);
                        AudioManager.Instance?.PlayPickExcess();
                        TestLogger.Instance?.LogFailure($"pick_excess_{pickedStones.Count}_of_{required}");
                        GameManager.Instance.SetFailReason("돌을 너무 많이 집었다!");
                        GameManager.Instance.SetPhase(GameManager.GamePhase.Failed);
                        return;
                    }
                }

                // 받기 모드 전환은 위치 기반 (Update에서 Y 위치 체크)
                // count 기반 전환 제거 — 플레이어가 하늘로 올라가면 자동 전환
            }
        }
    }

    // === 던지기 ===

    private void OnClick(InputAction.CallbackContext ctx)
    {
        if (GameManager.Instance == null) return;
        if (GameManager.Instance.IsPaused) return; // [P4]
        if (GameManager.Instance.IsInputBlocked) return;
        var phase = GameManager.Instance.CurrentPhase;

        if (phase == GameManager.GamePhase.Throw && throwStone != null)
        {
            throwCoroutine = StartCoroutine(DoThrow());
        }
        else if (phase == GameManager.GamePhase.Stage5Catch)
        {
            stage5ClickPending = true;
        }
    }

    /// <summary>M2-S2 — 실패 확정 순간 아직 공중인 판정 해제 던지기를 최종 자세(던진 자리 지면)로 맞춘다.
    /// 실패 화면 동안 돌이 공중에 떠 있지 않게(A8과 같은 이유). 판정 해제 던지기가 없으면 no-op.</summary>
    public void ForceLandDisarmedThrow()
    {
        if (!throwDisarmed || throwCoroutine == null) return;
        StopCoroutine(throwCoroutine);
        LandDisarmedThrow("forced");
    }

    private void LandDisarmedThrow(string how)
    {
        throwDisarmed = false;
        SetCatchMode(false);
        handModel?.SetCollidersEnabled(false);
        var stone = throwingStone;
        if (stone != null)
        {
            stone.SetBoardMotion(throwingBoardPos, 0f);
            stone.RandomizeRestPose();   // 2026-11-19: 굴러 날던 자세 그대로 앉지 않게
            stone.SetState(Stone.State.OnBoard);
            stone.Rb.linearVelocity = Vector3.zero;
            stone.Rb.angularVelocity = Vector3.zero;
            stone.Rb.isKinematic = true;   // 키네마틱으로 앉힌다 — 물리 사출로 다시 밀려나지 않게
            Debug.Log($"[Hand] Disarmed throw landed quietly ({how}): stone {stone.StoneIndex} at {throwingBoardPos:F2}");
        }
        throwCoroutine = null;
    }

    /// <summary>M2-S2 (D5 B) — 낙 대기에 들어가면 진행 중인 던지기의 판정을 해제한다.
    /// 던진 돌은 받기 판정·실패 처리 없이 원래 궤적대로 내려와 던진 자리(h=0)에 조용히 앉는다.
    /// 집은 돌은 손에 그대로 둔다. 던지기가 진행 중이 아니면 no-op.</summary>
    public void DisarmThrow()
    {
        if (throwCoroutine == null) return;
        throwDisarmed = true;
        SetCatchMode(false);
        handModel?.SetCollidersEnabled(false);
        Debug.Log("[Hand] DisarmThrow — 받기 판정 해제 (낙 대기)");
    }

    private IEnumerator DoThrow()
    {
        throwDisarmed = false;
        var stone = throwStone;
        stone.transform.SetParent(null);

        // 물리 끄고 직접 제어
        stone.Rb.isKinematic = true;
        stone.Rb.useGravity = false;

        // 시작 위치: 보드 영역 (Caught 상태에서 하늘에 있을 수 있으므로 보정)
        var cloth = GameObject.Find("Cloth");
        float boardY = cloth != null ? cloth.transform.position.y : -5f;
        stone.transform.position = new Vector3(transform.position.x, boardY, 0f);

        float startX = stone.transform.position.x;
        float startY = stone.transform.position.y;

        // ── v17: 던진 돌은 보드 좌표 고정 + 높이(h)만 변한다 ──────────────────
        // 화면 y 하나로 "보드 위 위치"와 "높이"를 겸하던 것이 불공평의 근원이었다.
        // boardPos를 던지는 순간 확정하고, 이후 h만 애니메이션한다.
        // → 그림자(= Project(boardPos, 0))가 움직이지 않으므로 조준선이 된다.
        //
        // ⚠️ 보드 좌표는 **손의 위치**에서 뽑는다. 위에서 stone을 옮긴 Cloth의 y(boardY)는
        //    보드 전체에 공통인 고정 화면 y라, 그걸 역투영하면 손이 앞쪽에 있어도
        //    항상 같은 깊이로 해석된다(= 그림자가 엉뚱한 곳에 생김).
        // 던지는 순간 손이 이미 하늘(보드 뒷변 위)에 있을 수 있으므로 보드 안으로 클램프한다.
        // (클램프 없으면 v<0이 되어 그림자가 보드 밖 위쪽에 생긴다 — 실측 로그 y=-2.9 사례)
        Vector2 throwBoardPos = BoardSpace.ClampToBoard(
            BoardSpace.ToBoard(new Vector2(transform.position.x, transform.position.y)));
        Vector2 groundScreen  = BoardSpace.ToScreen(throwBoardPos, 0f);
        float peakHeight      = Mathf.Max(0.1f, throwPeakY - groundScreen.y);
        // 2026-11-16 A4: 떨어질 자리. 보드 x만 흐르고 깊이(y)는 같다 → 높이·원근·받기 깊이(catchDepthBoard)는 그대로.
        Vector2 landBoardPos  = PickThrowLandBoardPos(throwBoardPos);

        // 이 던지기의 받기 판정은 이 깊이에서 일어난다 → 손도 그 깊이 크기로 그린다.
        catchDepthBoard = throwBoardPos;
        if (isCatchMode) ApplyCatchVisualScale();

        // 출발점도 그 보드 좌표의 지면으로 맞춘다 (그림자와 발밑이 어긋나지 않게).
        stone.SetBoardMotion(throwBoardPos, 0f);
        throwingStone = stone; throwingBoardPos = landBoardPos;    // M2-S2 (A4: 판정 해제 착지도 떨어질 자리로)
        stone.SetTrailActive(true); // v20: 던진 돌 꼬리 — 공중의 돌을 눈이 놓치지 않게
        startX = groundScreen.x;
        startY = groundScreen.y;

        AudioManager.Instance?.PlayThrowUp();
        // v21: 비행 중 완만한 회전 — 위치만 보간하면 돌이 뻣뻣하게 수직 이동하는 것처럼 보인다.
        // 뿌리기(DoScatter)는 이미 랜덤 스핀을 주고 있어, 던지기만 비어 있었다.
        // 코루틴이 kinematic으로 위치를 모는 동안 transform 회전만 돌리므로 물리·판정 무관.
        float throwSpin = Random.Range(140f, 240f) * (Random.value < 0.5f ? -1f : 1f);
        // 2026-11-19: 화면 축(z)으로만 돌면 늘 같은 면만 보인다 → 비스듬한 축으로 돌려 입체로 구르게 한다
        Vector3 throwSpinAxis = new Vector3(Random.Range(-0.6f, 0.6f), Random.Range(-0.6f, 0.6f), 1f).normalized;
        TestLogger.Instance?.LogStoneState(stone.StoneIndex, "thrown_up", stone.transform.position);
        Debug.Log($"[Hand] Threw stone {stone.StoneIndex} from y={startY:F1} to peak y={throwPeakY}");

        // v4: 기믹에 던지기 시작 알림 (ColorSelectGimmick 등 추가 돌 스폰)
        GameManager.Instance?.NotifyThrowStart(stone);

        // 줍기 단계 시작 (올라가는 동안 바닥 돌 줍기)
        GameManager.Instance.SetPhase(GameManager.GamePhase.PickStones);

        // 2026-11-15 단별 체공 배율 — 이 던지기 동안 고정 (던지는 순간의 단 기준)
        float airMul = AirtimeMultiplier(GameManager.Instance != null ? GameManager.Instance.CurrentStage : 1);
        float upDuration = throwUpDuration * airMul;
        // 낙하 시간은 던지는 순간 확정한다. 중력 기믹의 오버라이드는 위 NotifyThrowStart에서 이미 세팅됐다.
        float baseDownDuration = (throwDownDurationOverride > 0f ? throwDownDurationOverride : throwDownDuration) * airMul;
        float fallRand = Random.Range(1f / FallSpeedRandomMax, 1f);   // 2026-11-16 밸런스 1
        float effectiveDownDuration = baseDownDuration * fallRand;

        // === 올라가기 (EaseOut) ===
        float elapsed = 0f;
        while (elapsed < upDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / upDuration);
            float eased = 1f - (1f - t) * (1f - t);
            // v17: 화면 y가 아니라 높이(h)를 보간하고, 화면 위치는 투영으로 얻는다.
            float h = Mathf.Lerp(0f, peakHeight, eased);
            // A4: 옆 흐름은 **올라가는 동안에만** — 정점에서 떨어질 자리에 도착하고 이후 수직 낙하.
            //   체공 전체에 걸쳐 흐르게 했더니, 받기 판정이 "돌이 손 높이를 지나는 순간"이라 손을 높이 들수록
            //   덜 흐른 상태에서 판정돼 높이 들고 가만히 있으면 언제나 받혔다(직접 검증 seed2 흐름 0.92 손바닥 받음).
            //   정점부터는 그림자가 최종 자리에 멈춰 있어 낙하 내내 조준할 수 있다.
            stone.SetBoardMotion(Vector2.Lerp(throwBoardPos, landBoardPos, t), h);
            stone.transform.Rotate(throwSpinAxis, throwSpin * Time.deltaTime, Space.World); // v21: 상승 회전 (11-19 비스듬한 축)
            yield return null;
        }

        // 최고점 사운드
        AudioManager.Instance?.PlayThrowPeak();

        // Catch 판정 시작 (M2-S2: 낙 대기 중이면 받기 없이 내려와 앉기만 한다)
        var catchSystem = FindFirstObjectByType<CatchSystem>();
        if (!throwDisarmed) catchSystem?.BeginCatch(stone);

        // 받기 모드 Collider 활성화는 위치 기반 (Update에서 Y 체크로 자동 전환)

        // 돌을 InAir 상태로 전환 (Collider 활성, 물리 낙하 준비)
        stone.SetState(Stone.State.InAir);
        // SetState(InAir)가 isKinematic=false로 설정하므로 다시 true로 복원
        // catchAreaY 도달 전까지는 코루틴이 위치 직접 제어
        stone.Rb.isKinematic = true;
        stone.Rb.useGravity = false;

        // 낙하 사운드
        AudioManager.Instance?.PlayThrowDown();

        // === 내려오기 (EaseIn — 가속 낙하) ===
        // catchAreaY 위: 코루틴이 위치 직접 제어 (isKinematic=true)
        // catchAreaY 도달: isKinematic=false로 전환 → 물리 엔진이 위치 관리 → Collider 판정 가능
        // v6-1: catchAreaY = 받기 모드 전환 기준선 (더 이상 물리 전환점 아님 → 실제론 여전히 물리 전환점, Collision 판정 필수)
        // down = 랜덤 전 기준값(검증 메뉴가 이 값을 본다), fall = 실제 낙하 시간
        Debug.Log($"[Hand] Airtime stage={GameManager.Instance?.CurrentStage} x{airMul:F2}: up={upDuration:F2}s down={baseDownDuration:F2}s " +
                  $"fall={effectiveDownDuration:F2}s(speed x{1f / fallRand:F2}) drift={landBoardPos.x - throwBoardPos.x:+0.00;-0.00}");

        // v6-1: 낙하 목표 Y를 boardSurfaceY 기준으로 (코루틴 타임아웃 대신 CatchSystem이 판정)
        float fallTargetY = catchSystem != null ? catchSystem.BoardSurfaceY : startY;

        elapsed = 0f;
        while (elapsed < effectiveDownDuration)
        {
            // M2-S2: 판정 해제된 던지기는 받기 페이즈가 꺼져 있어도(StopCatch) 끝까지 내려온다
            if (!throwDisarmed && catchSystem != null && !catchSystem.IsCatchPhase)
            {
                Debug.Log("[Hand] Stone caught or fell (CatchSystem handled)!");
                SetCatchMode(false);
                handModel?.SetCollidersEnabled(false);
                throwCoroutine = null;
                yield break;
            }

            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / effectiveDownDuration);
            float eased = throwDownCurveMode switch
            {
                ThrowDownCurveMode.EaseIn  => t * t,
                ThrowDownCurveMode.Linear  => t,
                ThrowDownCurveMode.EaseOut => 1f - (1f - t) * (1f - t),
                _ => t * t
            };
            // v17: 화면 y가 아니라 높이(h)를 보간한다. (A4: 옆 흐름은 정점에서 끝났다 → 떨어질 자리에서 수직 낙하)
            float h = Mathf.Lerp(peakHeight, 0f, eased);
            Vector2 curBoard = landBoardPos;
            stone.SetBoardMotion(curBoard, h);
            stone.transform.Rotate(throwSpinAxis, throwSpin * Time.deltaTime, Space.World); // v21: 낙하 회전 (11-19 비스듬한 축)
            var p = new Vector2(stone.transform.position.x, stone.transform.position.y);

            // ── v17 받기 판정 ────────────────────────────────────────────────
            // 물리 충돌(콜라이더 겹침)을 폐기하고 **보드 좌표 거리**로 판정한다.
            // 구 방식은 2.5D 평면 물리라 결국 "화면 겹침"이었고, 1px만 어긋나도
            // "분명히 손 위인데" 못 받았다(= 진단 3 불공평의 직접 원인).
            //
            // 떨어지는 돌이 손의 화면 높이를 통과하는 순간 판정한다.
            // (손이 하늘로 들려 있으므로 "특정 h"가 아니라 "손 높이 통과"가 시각적으로 맞다)
            if (!throwDisarmed && IsAtCatchMoment(p.y))
            {
                var verdict = JudgeBoardCatch(curBoard);   // A4: 떨어질 자리(= 지금 돌·그림자 자리)로 판정
                if (verdict != BoardCatchVerdict.Miss)
                {
                    if (verdict == BoardCatchVerdict.Palm)
                    {
                        catchSystem?.OnPalmCatch(stone);
                    }
                    else // Finger — 가장자리로 받아 튕김 (기획 3-5 유지)
                    {
                        // 손 중심에서 멀어지는 방향으로 튕긴다. 손이 왼쪽에 있으면 오른쪽으로.
                        float awayX = Mathf.Sign(p.x - transform.position.x);
                        if (Mathf.Approximately(awayX, 0f)) awayX = 1f;
                        catchSystem?.OnFingerBounce(stone, new Vector3(awayX, 1f, 0f).normalized);
                    }
                    throwCoroutine = null;
                    yield break;
                }
                // Miss면 계속 내려간다 → 지면 도달 시 아래 실패 처리
            }

            yield return null;
        }

        // M2-S2: 판정 해제된 던지기 — 던진 자리 지면에 조용히 앉는다 (받기·최후 판정·실패 처리 전부 건너뜀)
        if (throwDisarmed)
        {
            LandDisarmedThrow("descended");
            yield break;
        }

        // 코루틴 타임아웃: CatchSystem이 이미 처리했을 수도 있음 (중복 방지)
        if (catchSystem != null && !catchSystem.IsCatchPhase)
        {
            // CatchSystem이 이미 실패/성공 처리 완료 — 중복 호출 방지
            SetCatchMode(false);
            handModel?.SetCollidersEnabled(false);
            throwCoroutine = null;
            yield break;
        }

        // v19(0825 피드백): 최후 판정 — 손이 낮게(보드 위쪽~앞변 사이) 있으면 돌이
        // 손의 화면 높이를 '통과'하지 못한 채 지면(h=0)에 닿아 IsAtCatchMoment가
        // 영영 안 걸린다. 받기 자세로 x가 정렬돼 있으면 지면 도달 시점에 받아준다.
        if (isCatchMode)
        {
            var lastVerdict = JudgeBoardCatch(landBoardPos);   // A4: 지면에 닿은 자리
            if (lastVerdict != BoardCatchVerdict.Miss)
            {
                if (lastVerdict == BoardCatchVerdict.Palm)
                {
                    catchSystem?.OnPalmCatch(stone);
                }
                else
                {
                    float awayX = Mathf.Sign(stone.transform.position.x - transform.position.x);
                    if (Mathf.Approximately(awayX, 0f)) awayX = 1f;
                    catchSystem?.OnFingerBounce(stone, new Vector3(awayX, 1f, 0f).normalized);
                }
                throwCoroutine = null;
                yield break;
            }
        }

        // 못 받음 → 실패 (CatchSystem이 미처 감지 못한 경우 fallback)
        AudioManager.Instance?.PlayCatchFail();
        if (catchSystem != null) catchSystem.StopCatch();
        SetCatchMode(false);
        handModel?.SetCollidersEnabled(false);
        // 물리 전환 후 OnBoard 복귀 시 isKinematic 보정
        stone.Rb.isKinematic = true;
        stone.Rb.useGravity = false;
        // A4: 던진 자리가 아니라 떨어진 자리에 놓는다 (실패 화면에서 돌이 옆으로 순간이동하지 않게)
        stone.SetBoardMotion(landBoardPos, 0f);
        stone.RandomizeRestPose();   // 2026-11-19: 굴러 날던 자세 그대로 앉지 않게
        stone.SetState(Stone.State.OnBoard);
        TestLogger.Instance?.LogFailure("catch_missed_landing");
        GameManager.Instance.SetFailReason("돌을 놓쳤다!");
        throwCoroutine = null;
        GameManager.Instance.SetPhase(GameManager.GamePhase.Failed);
    }

    // === v17 보드 좌표 받기 판정 ===

    /// <summary>손 전체 판정 반경 (보드 단위, 가로). 이 밖이면 못 받는다. ⚠️ 재튜닝 대상.</summary>
    private const float CatchHandRadius = 1.6f;

    /// <summary>손바닥(안전) 반경. 결정 6-15 "손바닥 : 손가락 = 절반씩" → 전체의 1/2. ⚠️ 재튜닝 대상.</summary>
    private const float CatchPalmRadius = CatchHandRadius * 0.5f;

    /// <summary>이번 받기 판정이 일어나는 보드 깊이. 던진 돌은 수직 낙하라 던질 때 확정된다.
    /// 기본값(0,0)=보드 중앙 — 5단처럼 돌이 여러 개인 경우에 쓴다.</summary>
    private Vector2 catchDepthBoard = Vector2.zero;

    /// <summary>받기 모드에서 손을 그릴 배율 — **손끝이 판정 경계에 오도록** 맞춘다.
    ///
    /// 왜: 받기 판정은 손 중심에서의 거리(1.6 보드 단위)인데 손은 기본 크기로 그려져,
    /// 손끝 바깥으로 지나간 돌이 잡히는 순간이 있었다. 난이도(판정 숫자)는 그대로 두고
    /// **그림을 판정에 맞춘다**. 두 값 중 하나가 바뀌어도 자동으로 따라온다.
    ///
    /// ⚠️ 깊이를 곱하는 이유: 판정은 보드 단위라 같은 1.6이라도 뒤쪽 돌에서는 화면상 더 좁다
    /// (뒤가 좁은 사다리꼴). 앞쪽 기준으로만 맞추면 뒤쪽에서 "손 안인데 못 받는" 반대 어긋남이 생긴다.
    /// 돌이 떨어질 깊이의 원근 배율을 곱해야 모든 깊이에서 손끝 = 판정 경계가 된다.
    ///
    /// ⚠️ **5단은 제외한다.** 5단은 자기 판정 반경(1.8, 손등이면 3.6)과 자기 손 크기 연출(루트 2배)을
    /// 이미 짝지어 갖고 있다. 여기서 1~4단 기준(1.6)으로 다시 키우면 5단 받기 감각이 바뀐다.
    /// (사용자 테스트에서 "5단 아주 안정적" — 건드리지 않는다)</summary>
    private void ApplyCatchVisualScale()
    {
        if (handModel == null) return;
        if (stage5Coroutine != null) { handModel.SetPerspectiveScale(1f); return; }

        // v19(0825 피드백): 줍기 홀드로 손가락이 접힌(또는 접힘 애니메이션 중인) 채 재면
        // 손끝 거리가 작게 나와 배율(target/reach)이 커진다 — "간헐적으로 손이 커짐"의 원인.
        // 받기 자세는 항상 펼친 손이므로 측정 전에 접힘을 즉시 푼다.
        if (fingerFoldCoroutine != null) { StopCoroutine(fingerFoldCoroutine); fingerFoldCoroutine = null; }
        handModel.Rig?.ResetAll();
        appliedRestFold = 0f;

        // 배율 1에서 **지금 자세의** 화면 손끝 반경을 잰 뒤, 그 값이 판정 반경이 되도록 다시 건다.
        // 받기 자세는 손을 눕히므로(-60°) 정면 길이로 계산하면 실제보다 크게 나온다.
        handModel.SetPerspectiveScale(1f);
        float reach = handModel.CurrentScreenTipReach;
        if (reach < 0.01f) return;

        float target = CatchHandRadius * BoardSpace.Current.PerspectiveScale(catchDepthBoard, 0f);
        handModel.SetPerspectiveScale(target / reach);
    }

    /// <summary>디버그 표시용 — 받기 판정의 **화면 반경**(손바닥/손 전체).
    /// 판정은 보드 단위라 깊이에 따라 화면상 크기가 달라진다. 그 값을 그대로 노출한다.</summary>
    public float DebugCatchPalmScreenRadius
        => CatchPalmRadius * BoardSpace.Current.PerspectiveScale(catchDepthBoard, 0f);
    public float DebugCatchHandScreenRadius
        => CatchHandRadius * BoardSpace.Current.PerspectiveScale(catchDepthBoard, 0f);

    private enum BoardCatchVerdict { Miss, Finger, Palm }

    /// <summary>받기 판정 — **보드 가로 거리** 기준.
    ///
    /// ⚠️ 왜 2D 거리가 아니라 가로 거리인가:
    /// 이 게임은 받을 때 손을 **하늘로 들어올린다**(`inSky` = 손 y > SkyFloorY).
    /// 그래서 손의 화면 좌표를 지면으로 역투영하면 보드 뒤쪽(v&lt;0)이 나와 깊이를 알 수 없다.
    /// 반면 던진 돌은 **수직으로** 떨어지므로(boardPos 고정) 조준의 의미 있는 축은 가로다.
    /// → 손의 화면 x를 "돌과 같은 깊이"에서 해석해 보드 x를 얻고, 그 거리로 판정한다.
    ///
    /// 화면 겹침(구 물리 충돌)과 달리 **보드 단위 거리**라 돌이 앞에 있든 뒤에 있든 관대함이 같다.
    /// (깊이까지 맞추는 판정은 손을 하늘로 들지 않는 구조로 바꾼 뒤에 검토 — 미결)
    /// </summary>
    /// <summary>2026-11-16 A4 — 던진 돌이 떨어질 자리. 보드 x로 ThrowDriftMin~Max만큼 좌우 랜덤.
    /// 보드 가장자리에 막혀 덜 흐르면 반대쪽으로 보낸다(가장자리 던지기에서만 흐름이 약해지지 않게).
    /// 50살 시야 제한은 수직 낙하 유지 — 어둠 속이라 옆으로 흐르는 돌이 안 보인다("몰라서 죽음" 금지, 기획 §8).</summary>
    private Vector2 PickThrowLandBoardPos(Vector2 from)
    {
        var gm = GameManager.Instance;
        if (gm != null && gm.CurrentGimmick is SpotlightGimmick) return from;

        float d = Random.Range(ThrowDriftMin, ThrowDriftMax);
        float sign = Random.value < 0.5f ? -1f : 1f;
        Vector2 to = BoardSpace.ClampToBoard(from + new Vector2(sign * d, 0f));
        if (Mathf.Abs(to.x - from.x) < d - 0.001f)
            to = BoardSpace.ClampToBoard(from - new Vector2(sign * d, 0f));
        return to;
    }

    private BoardCatchVerdict JudgeBoardCatch(Vector2 stoneBoardPos)
    {
        float groundY = BoardSpace.ToScreen(stoneBoardPos, 0f).y;
        // 가로 기준점도 손바닥 중심 — 손 루트와 x가 어긋나면 "손바닥 한가운데로 받았는데 튕김"이 난다.
        float palmX = handModel != null ? handModel.GetPalmCenter().x : transform.position.x;
        Vector2 handBoard = BoardSpace.ToBoard(new Vector2(palmX, groundY));

        float dist = Mathf.Abs(handBoard.x - stoneBoardPos.x);
        if (dist <= CatchPalmRadius) return BoardCatchVerdict.Palm;
        if (dist <= CatchHandRadius) return BoardCatchVerdict.Finger;
        return BoardCatchVerdict.Miss;
    }

    private bool recatchWasAbove;   // 튕긴 돌이 지난 프레임에 손보다 위에 있었는가 (손 높이 통과 감지)

    /// <summary>2026-11-25 기획 피드백 — 손가락에 튕긴 돌을 손바닥으로 다시 받으면 성공.
    /// 튕긴 돌은 물리로 날아 콜라이더 접촉은 불안정하다(받기 자세 손가락 콜라이더가 먼저 닿아 돌을 밀어냄 — 검증 실측).
    /// 그래서 일반 받기와 같은 기준을 쓴다: 떨어지며 **손 높이를 지나는 순간** 보드 가로 거리로 판정(JudgeBoardCatch).
    /// 튕긴 직후 0.2초·올라가는 동안은 받지 않는다(CatchSystem.CanRecatchBounced) — 2026-11-16 "튕기는 순간 겹쳐 받기" 허점 차단 유지.</summary>
    private void TryRecatchBounced(CatchSystem cs)
    {
        if (cs == null || !cs.IsCatchPhase || IsStage5) { recatchWasAbove = false; return; }
        var s = cs.ThrownStone;
        if (s == null || s.CurrentState != Stone.State.Bouncing) { recatchWasAbove = false; return; }

        float stoneY = s.transform.position.y;
        bool crossed = recatchWasAbove && IsAtCatchMoment(stoneY);
        recatchWasAbove = stoneY > transform.position.y;
        if (!crossed || !cs.CanRecatchBounced(s)) return;

        // 튕긴 돌은 화면에서 날아다니므로 던질 때 정한 받기 깊이(catchDepthBoard)에서 보드 x로 해석한다
        float groundY = BoardSpace.ToScreen(catchDepthBoard, 0f).y;
        Vector2 stoneBoard = BoardSpace.ToBoard(new Vector2(s.transform.position.x, groundY));
        if (JudgeBoardCatch(stoneBoard) == BoardCatchVerdict.Palm)
        {
            Debug.Log($"[Hand] Re-catch bounced stone {s.StoneIndex} on palm");
            cs.OnPalmCatch(s);
        }
    }

    /// <summary>받기 판정을 시작할 시점인가 — 떨어지는 돌이 손의 화면 높이를 지나는 순간.
    /// 손이 하늘에 있으므로 "돌이 h=0.6까지 내려왔을 때"가 아니라 "손 높이를 통과할 때"가
    /// 시각적으로 맞는 순간이다.</summary>
    private bool IsAtCatchMoment(float stoneScreenY)
        => isCatchMode && stoneScreenY <= transform.position.y;

    // === v17 줍기 판정 (보드 좌표) ===

    /// <summary>손이 돌을 덮는 반경 (보드 단위) — **보이는 손바닥에서 그대로 끌어온다**.
    ///
    /// 왜 보드 단위인가: 손의 줍기 범위가 **화면 크기로 고정**돼 있으면, 원근 때문에
    /// 뒤로 갈수록 좁게 그려지는 보드에서 같은 손이 더 넓은 보드 면적을 덮는다.
    /// 실측: 앞쪽 0.85 vs 뒤쪽 1.46(1.7배). 뿌리기 최소 간격이 1.05라
    /// **뒤쪽에서만 돌 두 개가 한꺼번에 잡혀 초과 줍기로 즉사**했다.
    /// 같은 조작인데 위치에 따라 죽고 사는 건 "몰라서 죽으면 안 된다" 원칙 위반이다.
    ///
    /// 그런데 보드 단위로만 두면 이번엔 **손 그림이 원근을 안 따라서** 판정과 어긋난다.
    /// → 손도 돌과 같은 원근 스케일로 그린다(UpdatePosition). 그러면 보드 단위 반경 하나가
    ///   모든 깊이에서 "보이는 손바닥"과 정확히 일치한다.
    /// 보드 앞변에서 월드 1 = 보드 1이므로 손바닥 반경(월드)을 그대로 보드 단위로 쓴다.</summary>
    private float PickRadiusBoard => handModel != null ? handModel.PalmRadiusBase : 0.5f;

#if UNITY_EDITOR
    /// <summary>에디터 검증 전용 — 손을 지정 위치에 놓고 커서추종을 멈춘다.
    /// "판정 원이 그려진 손바닥과 겹치는가"를 스크린샷으로 확인하기 위한 것.</summary>
    public void DebugPlaceHand(Vector3 worldPos)
    {
        suppressCursorFollow = true;
        transform.position = new Vector3(worldPos.x, worldPos.y, -0.5f);
        ApplyBoardPerspective(transform.position);
        handModel?.SyncHitboxPosition(transform.position);
    }

#if UNITY_EDITOR
    /// <summary>M2 검증 전용 — 마우스 없이 던지기: 지정 돌을 던질 돌로 집고(Throw 페이즈) 바로 DoThrow를 시작한다.
    /// 실제 클릭 경로(OnClick)와 같은 코루틴을 탄다.</summary>
    public bool DebugThrowNow(Stone stone)
    {
        if (stone == null || throwCoroutine != null) return false;
        throwStone = stone;
        throwStone.SetState(Stone.State.InHand);
        throwStone.transform.SetParent(transform);
        throwStone.transform.localPosition = Vector3.zero;
        GameManager.Instance.SetPhase(GameManager.GamePhase.Throw);
        throwCoroutine = StartCoroutine(DoThrow());
        return true;
    }

    public bool DebugIsThrowing => throwCoroutine != null;

    /// <summary>2026-11-15 검증 전용 — 마우스 없이 누르기/떼기/클릭. 실제 입력 콜백(OnClickStarted/Canceled/OnClick)을
    /// 그대로 호출하므로 판정은 실제 경로(다음 Update에서 1회 줍기)를 탄다. ctx는 콜백 안에서 쓰지 않는다.</summary>
    public void DebugPress()   => OnClickStarted(default);
    public void DebugRelease() => OnClickCanceled(default);
    public void DebugClick()   => OnClick(default);

    /// <summary>2026-11-25 검증 전용 — 5단 게이지 대기 중이면 지정 게이지로 확정(손을 뗀 것과 같다).</summary>
    public bool DebugStage5Release(float gauge)
    {
        if (!stage5GaugeWaiting) return false;
        stage5GaugeValue = Mathf.Clamp01(gauge);
        stage5GaugeActive = false;
        stage5GaugePending = true;
        return true;
    }

    /// <summary>M2-S3 검증 전용 — 내려오는 중인 던진 돌을 손가락에 튕긴다. DoThrow의 Finger 분기와 같은 순서
    /// (던지기 코루틴 종료 → CatchSystem.OnFingerBounce). 받기 페이즈가 아니면 false.</summary>
    public bool DebugFingerBounceNow(Vector3 dir)
    {
        var cs = FindFirstObjectByType<CatchSystem>();
        if (cs == null || !cs.IsCatchPhase || throwingStone == null || throwCoroutine == null) return false;
        StopCoroutine(throwCoroutine);
        throwCoroutine = null;
        cs.OnFingerBounce(throwingStone, dir.normalized);
        return true;
    }
#endif

    /// <summary>에디터 검증 전용 — 줍기 판정 결과를 그대로 노출.</summary>
    public bool DebugIsStoneUnderHand(Stone stone) => IsStoneUnderHand(stone);

    /// <summary>에디터 검증 전용 — 손바닥 기준점(판정 중심).</summary>
    public Vector3 DebugPalmCenter => handModel != null ? handModel.GetPalmCenter() : transform.position;

    /// <summary>에디터 검증 전용 — 받기 모드를 강제로 켜고 손을 하늘에 세운다.
    /// "그려진 손끝이 판정 경계에 오는가"를 스크린샷으로 확인하기 위한 것.</summary>
    public void DebugForceCatchMode(Vector2 stoneBoardPos)
    {
        catchDepthBoard = stoneBoardPos;
        suppressCursorFollow = true;
        var ground = BoardSpace.ToScreen(stoneBoardPos, 0f);
        transform.position = new Vector3(ground.x, BoardBounds.SkyFloorY + 1.5f, -0.5f);
        SetCatchMode(true);
        ApplyCatchVisualScale(); // 회전이 적용된 뒤 다시 재야 자세 반영값이 나온다
        handModel?.SyncHitboxPosition(transform.position);
    }
#endif

    /// <summary>손이 이 돌을 덮고 있는가 — 보드 좌표 거리로 판정.
    /// 기준점은 손 루트가 아니라 **손바닥 중심**이다(손 루트는 손가락까지 포함한 중앙이라 위로 치우친다).</summary>
    private bool IsStoneUnderHand(Stone stone)
    {
        Vector3 palm = handModel != null ? handModel.GetPalmCenter() : transform.position;
        Vector2 handBoard = BoardSpace.ToBoard(new Vector2(palm.x, palm.y));
        // v19(0825 피드백): 판정은 **눈에 보이는 위치(transform)**로 한다.
        // OnBoard 돌은 비-kinematic이라 안착 후 물리 접촉(옆 돌 겹침 등)으로 밀릴 수 있는데,
        // 그때 BoardPos가 낡은 값으로 남아 "보이는 자리에서 안 집히는" 어긋남이 됐다.
        // (줍기 대상은 전부 OnBoard = 지면이므로 transform 역투영이 항상 유효하다)
        Vector2 stoneBoard = BoardSpace.ToBoard(new Vector2(stone.transform.position.x, stone.transform.position.y));
        return Vector2.Distance(handBoard, stoneBoard) <= PickRadiusBoard;
    }

    // === Catch 모드: 좌우 이동 ===

    private void LateUpdate()
    {
        if (!isCatchMode) return;
        if (GameManager.Instance != null && GameManager.Instance.IsPaused) return; // [P4]
        // 코루틴이 손 위치를 직접 몰고 있으면(뿌리기 토스 등) 커서 추종이 덮어쓰면 안 된다.
        if (suppressCursorFollow) return;

        // 5단 받기: stage5CatchActive일 때 XY 자유 추종
        if (stage5CatchActive)
        {
            Vector2 screenPos = pointerAction.ReadValue<Vector2>();
            Vector3 worldPos = mainCamera.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, 10f));
            transform.position = new Vector3(worldPos.x, worldPos.y, -0.5f);
            handModel?.SyncHitboxPosition(transform.position);
            return;
        }

        // 1~4단 받기: X/Y 모두 커서 추종, Y 하한 = boardMin.y
        Vector2 screenPos2 = pointerAction.ReadValue<Vector2>();
        Vector3 targetPos2 = mainCamera.ScreenToWorldPoint(new Vector3(screenPos2.x, screenPos2.y, 10f));
        float clampedY = Mathf.Max(targetPos2.y, boardMin.y);
        Vector3 targetCatch = new Vector3(targetPos2.x, clampedY, -0.5f);

        Vector3 finalCatch = targetCatch;
        if (moveSmoothFactor > 0f)
            finalCatch = Vector3.Lerp(transform.position, targetCatch, moveSmoothFactor * Time.deltaTime);
        if (maxMoveSpeed > 0f)
            finalCatch = Vector3.MoveTowards(transform.position, finalCatch, maxMoveSpeed * Time.deltaTime);
        finalCatch.z = -0.5f;

        transform.position = finalCatch;
        handModel?.SyncHitboxPosition(finalCatch);
        ghostPool?.OnHandMoved(finalCatch);
    }

    // === 5단 꺾기 ===

    // v6-1: 5단 내 boardSurfaceY (DoStage5Sequence 시작 시 캐시)
    private float stage5BoardSurfaceY = -8.2f;


    /// <summary>
    /// 캐치 성공 후: picked 클리어, throwStone 유지 (같은 돌로 다시 던지기).
    /// 던지기 돌은 손에 붙어있는 상태로 Throw 페이즈 직행.
    /// </summary>
    public void ClearPickedButKeepThrow()
    {
        pickedStones.Clear();
        SetCatchMode(false);
        // throwStone은 그대로 유지 (Caught 상태, 손에 부착)
    }

    /// <summary>
    /// 전체 리셋용 (실패/새 스테이지): throwStone도 null로 비움.
    /// </summary>
    public void ClearPickedOnly()
    {
        pickedStones.Clear();
        throwStone = null;
        SetCatchMode(false);
    }

    /// <summary>
    /// HandHitbox에서 전달되는 충돌 이벤트.
    /// Palm → 손바닥 안착, Finger → 튕김 처리.
    /// </summary>
    public void OnStoneHit(Stone stone, HandHitbox.HitZone zone, Collision collision)
    {
        // 받기 모드가 아니면 무시
        if (!isCatchMode) return;
        // 이미 잡힌 돌이면 무시
        if (stone.CurrentState == Stone.State.Caught || stone.CurrentState == Stone.State.InHand) return;

        var catchSystem = FindFirstObjectByType<CatchSystem>();
        if (catchSystem == null || !catchSystem.IsCatchPhase) return;

        if (zone == HandHitbox.HitZone.Palm)
        {
            // 2026-11-16: 튕기는 순간 물리가 켜지며 이미 겹쳐 있던 손바닥 콜라이더에 즉시 닿아 받기 성공이 됐다
            //   (직접 검증: 손가락 튕김 7번 중 4번이 같은 순간 Palm catch) → 1~4단 튕긴 돌은 콜라이더 접촉으로 받지 않는다.
            // 2026-11-25: 튕긴 돌을 다시 받는 건 거리 판정(TryRecatchBounced)이 맡고, 튕긴 돌의 콜라이더는 꺼진다(CatchSystem.OnFingerBounce).
            if (!IsStage5 && stone.CurrentState == Stone.State.Bouncing) return;
            // 손바닥 안착
            catchSystem.OnPalmCatch(stone);
        }
        else if (zone == HandHitbox.HitZone.Finger)
        {
            // 손가락 튕김 — contacts가 있을 때만 반사 벡터 계산
            Vector3 reflectDir;
            if (collision.contacts.Length > 0)
            {
                reflectDir = Vector3.Reflect(
                    collision.relativeVelocity.normalized,
                    collision.contacts[0].normal
                );
            }
            else
            {
                reflectDir = Vector3.up; // fallback: 위로 튕김
            }
            catchSystem.OnFingerBounce(stone, reflectDir);
        }
    }

    /// <summary>받기 모드 전환: 시각 회전 + 물리 hitbox 재배치</summary>
    private void SetCatchMode(bool catching)
    {
        isCatchMode = catching;
        if (catching)
        {
            // 시각: 옆에서 본 손 (손가락 왼쪽, 손바닥 틸트)
            transform.localEulerAngles = new Vector3(-60f, 0f, 90f);
            // 받기 모드: 불투명
            handModel?.SetVisualAlpha(1f);
            // 받기는 하늘에서 일어나 보드 깊이가 없다 → 원근 대신 **판정 반경에 맞춘 크기**로 그린다.
            ApplyCatchVisualScale();
        }
        else
        {
            transform.localEulerAngles = Vector3.zero;
            // 줍기 모드: 반투명
            handModel?.SetVisualAlpha(0.35f);
        }
    }

    /// <summary>
    /// 특정 포즈로 손가락 애니메이션 (외부에서 호출 가능).
    /// HandPose와 동일한 포즈를 3D 손에 적용.
    /// </summary>
    public void SetHandPose(HandPose pose)
    {
        // 손가락별 접힘량 (0 = 펼침, 1 = 접힘). 순서는 **엄지→소지**.
        float[] targets;
        switch (pose)
        {
            case HandPose.PointIndex:
                targets = new float[] { 1f, 0f, 1f, 1f, 1f };   // 검지만 펼침
                break;
            case HandPose.PointMiddle:
                targets = new float[] { 1f, 1f, 0f, 1f, 1f };   // 중지만 펼침
                break;
            default: // Open = 지금 단계의 쉬는 자세(줍기 단계는 반쯤 오므린 손)
                IsPointing = false;
                AnimateFingerFold(false);
                return;
        }
        IsPointing = true;
        StartFingerFold(targets);
    }

    // ── 2026-12-21 쉬는 손 자세 (김그린 피드백 "손가락까지가 터치박스인 줄 알았다") ──
    // 줍기 판정은 손바닥(반경 0.35)인데 편 손은 손끝이 1.25까지 뻗어, 손가락을 대고 안 잡히는 일이 났다.
    // → 판정은 그대로 두고 **그림을 판정에 맞춘다**: 줍기 단계에서는 손가락을 오므리고 기다린다.
    //   받기는 손끝 = 튕김 경계라 편 손이어야 하고(ApplyCatchVisualScale), 뿌리기·5단은 기존 그대로다.
    private const float PickReadyFold = 0.55f;   // 뿌리기 때 쥔 손(ScatterGripFold)과 같은 자세
    /// <summary>게임 중 버튼 위에서 가리키는 자세인가. 게임 손은 버튼 **뒤**에 그려져 안 보이므로
    /// 이때만 OS 커서를 보여 준다(HandCursorUI.UpdateOsCursor).</summary>
    public bool IsPointing { get; private set; }

    private float appliedRestFold;               // 마지막으로 적용한 쉬는 자세

    private float RestFold
    {
        get
        {
            if (isCatchMode || stage5Coroutine != null || GameManager.Instance == null) return 0f;
            switch (GameManager.Instance.CurrentPhase)
            {
                case GameManager.GamePhase.PickThrowStone:
                case GameManager.GamePhase.Throw:
                case GameManager.GamePhase.PickStones:
                    return PickReadyFold;
                default:
                    return 0f;
            }
        }
    }

    /// <summary>단계가 바뀌어 쉬는 자세가 달라졌으면 옮겨 간다. 누르는 중·가리키는 중·뿌리기 연출 중에는
    /// 그 자세가 우선이고, 끝난 뒤 AnimateFingerFold(false)나 다음 프레임의 이 함수가 맞춘다.</summary>
    private void UpdateRestFold()
    {
        if (isHolding || IsPointing || flickCoroutine != null) return;
        if (Mathf.Approximately(RestFold, appliedRestFold)) return;
        AnimateFingerFold(false);
    }

    /// <summary>손가락 접힘/펼침 애니메이션</summary>
    /// <summary>
    /// 뿌리기 던지는 순간 손목 flick 연출 (시각 전용).
    /// UpdatePosition이 position만 덮으므로 rotation은 유지됨 → 손 루트 rotation만 사용.
    /// 손목을 z축으로 살짝 꺾었다가 identity로 EaseOut 복귀. 완료 시 반드시 identity 복원.
    /// </summary>
    public void PlayScatterFlick()
    {
        if (flickCoroutine != null) StopCoroutine(flickCoroutine);
        flickCoroutine = StartCoroutine(DoScatterThrow());
    }

    // ── M1-S3 뿌리기 쥐기·달그락·히트스톱 (계획서 §5-5 "쥐기", 시간표) ──
    private const float ScatterGripFold = 0.55f;          // 쥔 손 (U2: 사용자 눈 확인)
    private const float ScatterHitStopTimeout = 0.2f;     // 신호가 안 오면 이 시간 뒤 스스로 푼다
    private const float ScatterOpenSquashX = 1.06f, ScatterOpenSquashY = 0.94f, ScatterOpenSquashDur = 0.10f;

    /// <summary>게이지 시작 — 손가락을 0.55로 접는다(0.1초). 돌 모으기·흔들림은 ScatterSystem이 한다.</summary>
    public void BeginScatterGrip()
    {
        float v = ScatterGripFold;
        StartFingerFold(new[] { v, v, v, v, v });
        handModel?.ResetVisualFx();
    }

    /// <summary>게이지 중 달그락 — 손 **모델 피벗**만 흔든다. 손 루트(링 중심·히트박스)는 그대로(F11).</summary>
    public void SetScatterRattle(Vector2 offset) => handModel?.SetVisualOffset(new Vector3(offset.x, offset.y, 0f));

    /// <summary>짧게 눌렀다 뗌·스테이지 전환 — 손가락 펼침, 오프셋 0.</summary>
    public void CancelScatterGrip()
    {
        AnimateFingerFold(false);
        handModel?.ResetVisualFx();
    }

    /// <summary>DoScatter가 히트스톱(0.05초)을 다 센 순간 부른다. 대기 중인 손을 **같은 프레임에** 펼친다
    /// (코루틴 폴링이면 한 프레임 늦을 수 있어 여기서 직접 캐스트를 시작한다). 대기 중이 아니면 오프셋만 정리.</summary>
    public void ReleaseScatterHitStop()
    {
        handModel?.SetVisualOffset(Vector3.zero);
        if (!scatterHitStopWaiting) return;
        scatterHitStopWaiting = false;
        if (flickCoroutine != null) StopCoroutine(flickCoroutine);
        flickCoroutine = StartCoroutine(DoScatterCast());
    }

    /// <summary>
    /// 뿌리기 놓기: 히트스톱(손·돌 정지, Time.timeScale 불변) → 신호 → 캐스트.
    /// suppressCursorFollow로 정지·캐스트 동안 손 position을 코루틴이 직접 제어.
    /// </summary>
    private IEnumerator DoScatterThrow()
    {
        suppressCursorFollow = true;          // 히트스톱 동안 손이 커서를 따라가지 않게(정지)
        scatterHitStopWaiting = true;
        float waited = 0f;
        while (scatterHitStopWaiting && waited < ScatterHitStopTimeout)
        {
            waited += Time.deltaTime;
            yield return null;
        }
        if (!scatterHitStopWaiting) yield break;  // ReleaseScatterHitStop이 이미 캐스트를 시작했다
        scatterHitStopWaiting = false;            // 타임아웃 — 신호 없이 스스로 푼다
        flickCoroutine = StartCoroutine(DoScatterCast());
    }

    /// <summary>
    /// 캐스트(앞/아래 스냅, 손가락 펼침 + 피벗 스쿼시) → 팔로스루(커서 복귀).
    /// </summary>
    private IEnumerator DoScatterCast()
    {
        suppressCursorFollow = true;          // 토스 동안 커서추종 OFF (손 position 제어)
        Vector3 P0 = transform.position;      // 릴리스 시작점(=현재 커서 위치)
        float biasX = Mathf.Clamp((0f - P0.x) * 0.15f, -0.4f, 0.4f); // 보드중심 쪽 살짝
        Vector3 castPos = P0 + new Vector3(biasX, -0.35f, 0f); // 앞/아래로 살짝

        AnimateFingerFold(false);             // 펼침 0.1초
        if (scatterSquashCoroutine != null) StopCoroutine(scatterSquashCoroutine);
        scatterSquashCoroutine = StartCoroutine(DoScatterOpenSquash());
        // v16: 윈드업 제거 — 놓는 즉시 캐스트 스냅 → 팔로스루 복귀.
        yield return LerpHand(P0, castPos, 0f, -22f, 0.10f, easeOut: false);
        Vector3 cursorNow = ReadCursorWorld();
        yield return LerpHand(castPos, cursorNow, -22f, 0f, 0.15f, easeOut: true);

        transform.rotation = Quaternion.identity;
        suppressCursorFollow = false;         // 커서추종 재개
        flickCoroutine = null;
    }

    /// <summary>손 펼침 스쿼시 (1.06, 0.94) → 1, 0.10초 ease-out. 피벗에만 건다.</summary>
    private IEnumerator DoScatterOpenSquash()
    {
        float e = 0f;
        while (e < ScatterOpenSquashDur)
        {
            e += Time.deltaTime;
            float u = Mathf.Clamp01(e / ScatterOpenSquashDur);
            float k = (1f - u) * (1f - u);   // 1 → 0 (ease-out 복귀)
            handModel?.SetVisualSquash(1f + (ScatterOpenSquashX - 1f) * k, 1f + (ScatterOpenSquashY - 1f) * k);
            yield return null;
        }
        handModel?.SetVisualSquash(1f, 1f);
        scatterSquashCoroutine = null;
    }

    /// <summary>손 position/손목회전(z)을 dur 동안 보간. z는 -0.5 유지. easeOut=1-(1-t)², else t².</summary>
    private IEnumerator LerpHand(Vector3 from, Vector3 to, float rotZfrom, float rotZto, float dur, bool easeOut)
    {
        float elapsed = 0f;
        while (elapsed < dur)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / dur);
            float e = easeOut ? 1f - (1f - t) * (1f - t) : t * t;
            Vector3 p = Vector3.Lerp(from, to, e);
            p.z = -0.5f;
            transform.position = p;
            transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(rotZfrom, rotZto, e));
            handModel?.SyncHitboxPosition(transform.position);
            yield return null;
        }
        Vector3 end = to;
        end.z = -0.5f;
        transform.position = end;
        transform.rotation = Quaternion.Euler(0f, 0f, rotZto);
        handModel?.SyncHitboxPosition(transform.position);
    }

    /// <summary>현재 커서의 월드 좌표(z=-0.5). UpdatePosition과 동일 방식.</summary>
    private Vector3 ReadCursorWorld()
    {
        Vector2 screenPos = pointerAction.ReadValue<Vector2>();
        Vector3 world = mainCamera.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, 10f));
        world.z = -0.5f;
        return world;
    }

    /// <summary>다섯 손가락을 한꺼번에 접거나(true) 편다(false). 줍기 피드백의 기본 동작.</summary>
    private void AnimateFingerFold(bool fold)
    {
        // 펼침 = 지금 단계의 쉬는 자세로 돌아간다(줍기 단계만 반쯤 오므림)
        float v = fold ? 1f : RestFold;
        if (!fold) appliedRestFold = v;
        StartFingerFold(new[] { v, v, v, v, v });
    }

    /// <summary>손가락별 접힘량(0~1)으로 부드럽게 이동. 굽는 축·마디별 각도는 HandRig가 안다.</summary>
    private void StartFingerFold(float[] targets)
    {
        if (handModel?.Rig == null) return;
        if (fingerFoldCoroutine != null) StopCoroutine(fingerFoldCoroutine);
        fingerFoldCoroutine = StartCoroutine(DoFingerFold(targets));
    }

    private IEnumerator DoFingerFold(float[] targets)
    {
        var rig = handModel?.Rig;
        if (rig == null) yield break;

        const float duration = 0.1f;
        float[] start = new float[HandRig.FingerCount];
        for (int i = 0; i < HandRig.FingerCount; i++) start[i] = rig.GetFold(i);

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            for (int i = 0; i < HandRig.FingerCount; i++)
                rig.SetFold(i, Mathf.Lerp(start[i], targets[i], t));
            yield return null;
        }
        for (int i = 0; i < HandRig.FingerCount; i++) rig.SetFold(i, targets[i]);

        fingerFoldCoroutine = null;
    }

    private static void SetLayerRecursive(GameObject go, int layer)
    {
        go.layer = layer;
        foreach (Transform child in go.transform)
            SetLayerRecursive(child.gameObject, layer);
    }

    /// <summary>
    /// 전체 리셋 (실패/새 스테이지 시작 시)
    /// </summary>
    /// <summary>기믹용: 던지기 낙하 시간 오버라이드. 음수면 기본값 사용.</summary>
    public void SetThrowDownDurationOverride(float value) { throwDownDurationOverride = value; }

    /// <summary>기믹용: 낙하 커브 모드 오버라이드. EaseIn=기본(무거움), Linear=중간, EaseOut=가벼움.</summary>
    public void SetThrowDownCurveMode(ThrowDownCurveMode mode) { throwDownCurveMode = mode; }

    /// <summary>기믹용: 손 최대 이동 속도 오버라이드. 음수면 무제한.</summary>
    public void SetMoveSpeedOverride(float speed) { maxMoveSpeed = speed; }
    /// <summary>기믹용: 손 이동 감쇠 계수 오버라이드. 음수면 즉시 추종.</summary>
    public void SetMoveSmoothOverride(float factor) { moveSmoothFactor = factor; }
    /// <summary>기믹용: 잔상 풀 연결. null이면 잔상 없음.</summary>
    public void SetGhostPool(HandGhostPool pool) { ghostPool = pool; }

    /// <summary>모든 기믹 오버라이드 해제. 스테이지 완료/재시작 시 호출.</summary>
    public void ClearAllOverrides()
    {
        throwDownDurationOverride = -1f;
        throwDownCurveMode = ThrowDownCurveMode.EaseIn;
        maxMoveSpeed = -1f;
        moveSmoothFactor = -1f;
        if (ghostPool != null)
        {
            ghostPool.Cleanup();
            ghostPool = null;
        }
    }

    public void ResetHand()
    {
        // 5단 코루틴이 실행 중이면 중단
        if (stage5Coroutine != null)
        {
            StopCoroutine(stage5Coroutine);
            stage5Coroutine = null;
        }
        // 던지기 코루틴이 실행 중이면 중단
        if (throwCoroutine != null)
        {
            StopCoroutine(throwCoroutine);
            throwCoroutine = null;
        }
        stage5ClickPending = false;
        stage5CatchActive = false;
        stage5GaugeActive = false;
        stage5GaugeWaiting = false;
        stage5GaugePending = false;
        GaugeBarUI.Instance?.Hide();

        if (fingerFoldCoroutine != null)
        {
            StopCoroutine(fingerFoldCoroutine);
            fingerFoldCoroutine = null;
        }
        // 뿌리기 flick 코루틴 정리 + 손 기울기 복원 (기운 채 남지 않도록)
        if (flickCoroutine != null)
        {
            StopCoroutine(flickCoroutine);
            flickCoroutine = null;
        }
        // M1-S3: 히트스톱 대기·펼침 스쿼시 정리 + 피벗 오프셋/스쿼시 복원
        scatterHitStopWaiting = false;
        throwDisarmed = false;   // M2-S2
        if (scatterSquashCoroutine != null)
        {
            StopCoroutine(scatterSquashCoroutine);
            scatterSquashCoroutine = null;
        }
        handModel?.ResetVisualFx();
        transform.rotation = Quaternion.identity;
        suppressCursorFollow = false; // 커서추종 복원 (토스 중 리셋 안전망)
        // 손가락 펼침 상태로 즉시 복원
        handModel?.Rig?.ResetAll();
        appliedRestFold = 0f;
        catchDepthBoard = Vector2.zero; // 다음 던지기 전까지는 보드 중앙 기준

        SetCatchMode(false);
        isHolding = false;
        pickArmed = false;
        sweepEndTime = -1f;
        handModel?.SetCollidersEnabled(false);

        foreach (var stone in pickedStones)
        {
            if (stone != null)
                stone.transform.SetParent(null);
        }
        pickedStones.Clear();

        if (throwStone != null)
        {
            throwStone.transform.SetParent(null);
            throwStone = null;
        }
    }
}

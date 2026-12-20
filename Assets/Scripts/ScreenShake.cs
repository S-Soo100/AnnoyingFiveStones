using System.Collections;
using UnityEngine;

/// <summary>
/// v18 — 실패 순간의 히트스톱 + 짧은 화면 흔들림.
///
/// 왜 필요한가:
/// 이 게임은 죽는 것이 콘텐츠라 실패를 수십 번 본다. 그런데 지금까지 실패는 **소리와 글자뿐**이라
/// 몸에 남는 게 없었다. 0.07초 정지 + 0.28초 흔들림이면 "졌다"가 손끝으로 전달되고,
/// 그만큼 **실패 연출 시간을 늘리지 않고도** 실패가 확실히 읽힌다.
///
/// 기획서 v11 §8: 실패는 즉시 재시작. 그래서 이 연출은 짧아야 하고, 기존 대기 시간을
/// 늘리지 않는다(실패 표시 1.5초 안에서 끝난다).
///
/// ⚠️ 흔들리는 동안 카메라가 움직이므로 <c>ScreenToWorldPoint</c> 결과도 흔들린다.
///    실패 전환 중에는 GameManager.isTransitioning으로 입력이 막혀 있어 문제가 없지만,
///    플레이 중에 쓰려면 손 위치 계산과의 간섭을 먼저 확인해야 한다.
/// </summary>
public class ScreenShake : MonoBehaviour
{
    private static ScreenShake instance;

    private Vector3 restPosition;
    private Coroutine routine;

    // 2026-12-08 줌 펀치 (분석서-타격감3종 §2) — 흔들림과 따로 돈다(히트스톱 **동안** 움직여야 해서).
    private Camera cam;
    private Coroutine zoomRoutine;
    private float restOrthoSize;
    private bool zoomed;

    // 2026-12-08 흔들림 끄기 (분석서 §3). 끄는 것은 **카메라 움직임**(흔들림·줌)뿐이고 히트스톱은 남긴다.
    private const string CameraMotionPrefKey = "ScreenShake";

    /// <summary>카메라 움직임(흔들림·줌) 사용 여부. 설정 창에서 바꾸고 PlayerPrefs에 남는다. 기본 켜짐.</summary>
    public static bool CameraMotionEnabled
    {
        get => PlayerPrefs.GetInt(CameraMotionPrefKey, 1) == 1;
        set { PlayerPrefs.SetInt(CameraMotionPrefKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    /// <summary>메인 카메라에 붙은 인스턴스를 얻는다(없으면 만든다).</summary>
    public static ScreenShake Instance
    {
        get
        {
            if (instance != null) return instance;
            var cam = Camera.main;
            if (cam == null) return null;
            instance = cam.GetComponent<ScreenShake>() ?? cam.gameObject.AddComponent<ScreenShake>();
            return instance;
        }
    }

    /// <summary>실패 타격감 — 짧게 멈췄다가 흔들린다.</summary>
    public static void PlayFailImpact() => Instance?.Play(0.28f, 0.22f, 0.07f);

    /// <summary>
    /// v20: 클리어 마침표 — 흔들림 없는 순수 히트스톱.
    /// 성공 순간 세상이 찰나 멈추고 그 위로 CLEAR!가 찍힌다(GameUI.DoClear의 스탬프는
    /// unscaled 시간으로 돌므로 정지 중에도 움직인다). 실패와 달리 흔들지 않는다 —
    /// 흔들림은 "부정"의 어휘로 남겨둔다.
    /// </summary>
    /// 2026-12-08: 같은 순간 화면을 3% 당겼다가 놓는다(줌 펀치). 흔들림이 아니라서 실패와 헷갈리지 않는다.
    /// 2026-12-21: 디자이너 피드백 "세기는 적당한데 이징을 부드럽게" — 한 프레임에 튀던 것을 0.1초에 걸쳐 당기고,
    /// 놓는 쪽은 처음과 끝을 모두 부드럽게 했다. 세기(3%)는 그대로다.
    public static void PlayClearImpact() => Instance?.Play(0f, 0f, 0.06f, ClearZoomPunch, ClearZoomReturn);

    /// <summary>줌이 다 당겨지는 시간(초, 실시간). CLEAR 글자가 처음 찍히는 순간과 같다(GameUI.DoClear).</summary>
    public const float ClearZoomIn = 0.10f;

    /// <summary>CLEAR 연출의 한 프레임 진행량. 잠깐 끊겨도 0.1초짜리 첫 박자가 통째로 건너뛰지 않게 제한한다.</summary>
    public static float ClearStep => Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);

    private const float ClearZoomPunch = 0.03f;   // orthographicSize × (1 - 0.03) — 줌 인만 한다(화면 밖이 드러나지 않게)
    private const float ClearZoomReturn = 0.45f;  // 복귀 시간(실시간, 처음과 끝이 부드럽게)

    /// <param name="duration">흔들림 길이(초, 실시간).</param>
    /// <param name="magnitude">최대 흔들림 폭(월드 유닛). ortho 7 기준 화면 높이가 14다.</param>
    /// <param name="hitStopSeconds">흔들림 직전 정지 길이(초, 실시간).</param>
    /// <param name="zoomPunch">줌 펀치 세기(orthographicSize 축소 비율). 0이면 줌 없음.</param>
    /// <param name="zoomReturn">줌 복귀 시간(초, 실시간).</param>
    public void Play(float duration, float magnitude, float hitStopSeconds,
                     float zoomPunch = 0f, float zoomReturn = 0f)
    {
        if (!isActiveAndEnabled) return;
        if (routine != null) { StopCoroutine(routine); Restore(); }
        StopZoom();

        // 옵션이 꺼져 있으면 카메라를 움직이지 않는다 — 멈춤(히트스톱)만 남는다.
        if (!CameraMotionEnabled) { magnitude = 0f; zoomPunch = 0f; }

        routine = StartCoroutine(Routine(duration, magnitude, hitStopSeconds));

        // 카메라 조건은 여기서 본다. 코루틴 안에서 첫 yield 전에 끝내면 StartCoroutine이 이미 끝난 핸들을 돌려줘
        // zoomRoutine에 낡은 값이 남는다(리뷰 지적 2026-12-08).
        if (cam == null) cam = GetComponent<Camera>();
        if (zoomPunch > 0f && zoomReturn > 0f && cam != null && cam.orthographic)
            zoomRoutine = StartCoroutine(ZoomRoutine(zoomPunch, zoomReturn));
    }

    private void Restore()
    {
        transform.localPosition = restPosition;
    }

    /// <summary>진행 중인 줌을 멈추고 기준 크기로 즉시 되돌린다.</summary>
    private void StopZoom()
    {
        if (zoomRoutine != null)
        {
            StopCoroutine(zoomRoutine);
            zoomRoutine = null;
        }
        if (zoomed)
        {
            if (cam != null) cam.orthographicSize = restOrthoSize;
            zoomed = false;
        }
    }

    /// <summary>부드럽게 당긴 뒤 부드럽게 놓는다. 실시간으로 돈다 — 히트스톱(timeScale=0) 중에도 움직인다.
    /// 호출 전에 Play가 cam(orthographic)을 확인했다.</summary>
    private IEnumerator ZoomRoutine(float punch, float returnSeconds)
    {
        restOrthoSize = cam.orthographicSize;   // 기준은 줌 시작 때 한 번만 잡는다
        zoomed = true;
        float punched = restOrthoSize * (1f - punch);

        float elapsed = 0f;
        while (elapsed < ClearZoomIn)
        {
            elapsed += ClearStep;
            cam.orthographicSize = Mathf.SmoothStep(restOrthoSize, punched, elapsed / ClearZoomIn);
            yield return null;
        }

        elapsed = 0f;
        while (elapsed < returnSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            cam.orthographicSize = Mathf.SmoothStep(punched, restOrthoSize, elapsed / returnSeconds);
            yield return null;
        }

        cam.orthographicSize = restOrthoSize;
        zoomed = false;
        zoomRoutine = null;
        Debug.Log($"[ScreenShake] zoom punch end size={restOrthoSize:F2}");
    }

    private IEnumerator Routine(float duration, float magnitude, float hitStopSeconds)
    {
        restPosition = transform.localPosition;

        // ── 히트스톱 ──
        // 일시정지 중이면 건드리지 않는다. timeScale을 되돌릴 때 일시정지를 풀어버리기 때문.
        bool paused = GameManager.Instance != null && GameManager.Instance.IsPaused;
        if (hitStopSeconds > 0f && !paused)
        {
            Time.timeScale = 0f;
            yield return new WaitForSecondsRealtime(hitStopSeconds);
            // 정지 대기 중에 유저가 일시정지했을 수 있다 → 그때는 0을 유지한다.
            if (GameManager.Instance == null || !GameManager.Instance.IsPaused)
                Time.timeScale = 1f;
        }

        // ── 흔들림 ──
        // 실시간으로 돈다. 히트스톱이나 일시정지에 물려 멈추면 카메라가 어긋난 채 굳는다.
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float decay = 1f - Mathf.Clamp01(elapsed / duration);   // 끝으로 갈수록 잦아든다
            float amp = magnitude * decay * decay;                  // 제곱 감쇠 — 첫 순간만 세게
            transform.localPosition = restPosition + new Vector3(
                Random.Range(-amp, amp), Random.Range(-amp, amp), 0f);
            yield return null;
        }

        Restore();
        routine = null;
    }

    /// <summary>씬/오브젝트가 꺼질 때 카메라가 어긋난 위치로 굳는 것을 막는다.</summary>
    private void OnDisable()
    {
        if (routine != null)
        {
            StopCoroutine(routine);
            routine = null;
            Restore();
        }
        StopZoom();   // 줌 도중 꺼지면 카메라 크기가 당겨진 채 굳는 것을 막는다
    }
}

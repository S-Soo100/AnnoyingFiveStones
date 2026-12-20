using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// v18 — UI 시안(Figma "UI최종시안 0817")의 공용 스킨. 9-slice 스프라이트를 런타임에 만든다.
///
/// 값의 출처: talk-to-figma MCP로 읽은 실측치다. 눈대중이 아니다.
/// (이전 커밋은 스크린샷만 보고 Win9x 회색 #C0C0C0으로 만들었다 — 구조는 맞고 색이 틀렸다.)
///
/// 왜 런타임 생성인가:
/// 베벨은 규칙이 단순해서(면 그라디언트 + 두 겹 테두리 + 둥근 모서리) 코드로 그리는 편이
/// 정확하고, 폭이 달라도(180 / 284 / 380) 테두리 두께가 일정하다.
/// 이 프로젝트는 그림자·돗자리·하늘도 같은 방식이다. 정식 아트가 나오면 sprite만 갈아끼우면 된다.
///
/// 9-slice를 **좌우로만** 나눈다:
/// 면 그라디언트가 세로 방향이라 세로로 잘라 늘리면 그라디언트가 계단처럼 끊긴다.
/// 그래서 세로는 자르지 않고 텍스처를 **시안 높이 그대로** 만들어 통째로 늘린다.
/// 1920×1080 화면에서는 이 스프라이트가 정확히 1:1로 찍힌다 — 테두리 두께(EdgeOuterW/
/// EdgeInnerW)가 곧 화면 px다. (Overlay: 1280 ref × 1.5 = 1920 / World: 1400 units = 1080px)
/// </summary>
public static class UISkin
{
    // ── 좌표 환산 ────────────────────────────────────────────────────────────
    // 시안은 1920×1080. 캔버스가 두 종류라 환산도 두 개다. 섞어 쓰면 조용히 어긋난다.

    /// <summary>시안 px → Screen Space Overlay 캔버스(referenceResolution 1280×720). 정확히 1.5배.</summary>
    public static float Px(float designPx) => designPx / 1.5f;

    /// <summary>
    /// 시안 px → GameUI의 World Space 캔버스 단위.
    /// 그 캔버스는 1400 units가 카메라 세로 14 world(= 화면 전체)에 대응한다 → 1400/1080.
    /// 가로도 정확히 맞는다: 960 × 1.2963 = 1244.4 = 화면 반폭(24.889/2 ÷ 0.01).
    /// **캔버스 rect가 2500 넓은 것과는 무관하다** — 중앙 기준으로 배치하기 때문.
    /// </summary>
    public static float GamePx(float designPx) => designPx * (1400f / 1080f);

    /// <summary>
    /// 시안 좌표(1920×1080, **좌상단 원점**)의 한 점 → 카메라가 그 점을 비추는 월드 좌표.
    /// World Space 캔버스를 화면 특정 위치에 놓을 때 쓴다. 카메라에서 직접 읽으므로
    /// ortho size나 위치가 바뀌어도 따라간다.
    /// </summary>
    public static Vector3 DesignToWorld(float designX, float designY, float z)
    {
        var cam = Camera.main;
        if (cam == null) return new Vector3(0f, 0f, z);
        float viewH = cam.orthographicSize * 2f;
        float viewW = viewH * cam.aspect;
        var c = cam.transform.position;
        return new Vector3(c.x + (designX / 1920f - 0.5f) * viewW,
                           c.y + (0.5f - designY / 1080f) * viewH,
                           z);
    }

    // ── 시안 팔레트 ──────────────────────────────────────────────────────────
    // ── 테두리 두께 (시안 px) ────────────────────────────────────────────────
    // ⚠️ 여기 두 숫자가 게임의 모든 테두리를 정한다 — 버튼·창·상태박스·단표시·게이지.
    //    스프라이트는 시안 크기 그대로 구워지므로 1920×1080에서 이 값이 곧 화면 px다.
    //
    // 1px로 시작했다가 "테두리가 너무 작다"는 지적을 두 번 받고 올렸다.
    // 1px에서는 **어두운 바깥선이 밝은 안쪽선에 먹혀서** 윤곽이 사실상 사라진다.
    // 그래서 바깥을 안쪽보다 두껍게 둔다 — 윤곽이 먼저 읽히고 광택이 그 안에 남는다.
    // (MCP get_node_info가 strokeWeight를 안 넘겨줘서 시안 실측값이 아니다.
    //  Figma가 붙으면 버튼을 4배로 내보내 픽셀을 세고 이 두 숫자만 맞추면 된다.)
    public const float EdgeOuterW = 4f;
    public const float EdgeInnerW = 3f;

    /// <summary>
    /// 9-slice에서 **고정으로 남길** 테두리 폭. 테두리보다 넉넉해야 한다.
    ///
    /// 위아래도 반드시 잘라야 한다. 예전엔 좌우만 잘라서(sliceY=0) 세로가 통째로
    /// 늘어났고, 버튼 요소 높이(53 UI단위)가 스프라이트 높이(80px)보다 작다 보니
    /// **위아래 테두리만 좌우의 2/3 두께로 눌려** 그려졌다. 테두리가 얇아 보이던
    /// 원인 중 하나다. 면이 세로 그라디언트라 가운데 띠가 늘어나며 기울기가 살짝
    /// 꺾이지만, 선형이라 눈에 띄지 않는다 — 테두리가 뭉개지는 쪽이 훨씬 나쁘다.
    /// </summary>
    /// <param name="radius">이 스프라이트의 바깥 곡률. 슬라이스 폭이 곡률보다 작으면
    /// 늘릴 때 모서리 호가 잘려 각져 보인다 — 둘 중 큰 값을 쓴다.</param>
    /// <summary>
    /// 시안은 어두운 테두리를 박스 **바깥**에 그린다 — 180×80 버튼이 실제로는 188×88로 찍힌다.
    /// 우리는 안쪽에 그리므로, 같은 크기로 두면 면이 시안보다 사방 4px씩 좁다.
    /// 요소를 이만큼 키워야 **면적까지** 맞는다(테두리 두께·실루엣은 이미 맞췄다).
    /// </summary>
    public static float Outset => EdgeOuterW;

    /// <param name="radius">이 스프라이트의 바깥 곡률. 슬라이스 폭이 곡률보다 작으면
    /// 늘릴 때 모서리 호가 잘려 각져 보인다 — 둘 중 큰 값을 쓴다.</param>
    public static int SliceFor(float radius) =>
        Mathf.CeilToInt(Mathf.Max(EdgeOuterW + EdgeInnerW, radius)) + 2;

    /// <summary>바깥 테두리 (Button_outline stroke).</summary>
    public static readonly Color32 EdgeOuter = new Color32(0x5A, 0x71, 0x7F, 0xFF);
    /// <summary>안쪽 테두리 (Button stroke) — 이게 있어야 면이 볼록해 보인다.</summary>
    public static readonly Color32 EdgeInner = new Color32(0xF4, 0xFC, 0xFC, 0xFF);
    /// <summary>면 그라디언트 위/아래.</summary>
    public static readonly Color32 FaceTop = new Color32(0xFA, 0xFF, 0xFF, 0xFF);
    public static readonly Color32 FaceBottom = new Color32(0x87, 0xBB, 0xC9, 0xFF);

    /// <summary>본문/라벨 글자색. 시안의 모든 라벨이 이 색이다.</summary>
    public static readonly Color32 Ink = new Color32(0x29, 0x31, 0x3B, 0xFF);

    /// <summary>로고 면 / 글자 외곽선.</summary>
    public static readonly Color32 LogoFill = new Color32(0xEE, 0xFA, 0x44, 0xFF);
    public static readonly Color32 LogoOutline = new Color32(0x17, 0x18, 0x1A, 0xFF);

    /// <summary>배경 없이 뜨는 글자의 외곽선 두께(TMP 단위 — 글자 크기에 비례한다).</summary>
    public const float TextOutlineWidth = 0.28f;

    /// <summary>
    /// **판 없이 화면에 바로 뜨는 글자**에 외곽선을 두른다 — CLEAR!·FAIL·N단 같은 것들.
    /// 배경이 나이대마다 바뀌는 데다 밝은 창문·칠판이 섞여 있어서, 외곽선이 없으면
    /// 같은 흰 글자가 어떤 배경에서는 읽히고 어떤 배경에서는 사라진다.
    ///
    /// ⚠️ TMP의 외곽선은 **머티리얼에 _OutlineWidth를 직접 넣으면 안 나온다.**
    ///    셰이더 키워드와 비율값이 함께 맞아야 하는데, 이 프로퍼티들은 TMP가 그 셋업을
    ///    대신 해준다. (로고에서 한 번 조용히 사라져 원인을 찾는 데 오래 걸렸다.)
    /// </summary>
    public static void ApplyTextOutline(TMPro.TMP_Text tmp, float width = TextOutlineWidth)
    {
        if (tmp == null) return;
        tmp.outlineWidth = width;
        tmp.outlineColor = LogoOutline;
    }

    /// <summary>
    /// 안내문 띠 — 시안 값 그대로(#5A717F 50%).
    /// ⚠️ 한때 78%로 올렸었다. 시안은 이 띠를 배경 중 어두운 자리에 얹었는데 실제
    /// 게임에서는 같은 자리가 밝은 창문·문이라 50%로는 글자가 묻히기 때문이다.
    /// 디자이너 확인 결과 "시안대로"로 정해져 되돌렸다 — 밝은 배경 위에서 읽기 어렵다.
    /// </summary>
    public static readonly Color GuideBackdrop = new Color32(0x5A, 0x71, 0x7F, 0x80);
    /// <summary>안내문 띠 테두리 — 시안은 면과 같은 색조를 불투명으로 두른다.</summary>
    public static readonly Color GuideStroke = new Color32(0x5A, 0x71, 0x7F, 0xFF);

    // 단 표시(클리어) — 초록 3단 그라디언트
    private static readonly Color32 ClearLow = new Color32(0x18, 0xD8, 0x0D, 0xFF);
    private static readonly Color32 ClearMid = new Color32(0x6B, 0xD5, 0x66, 0xFF);
    /// <summary>단 숫자 그라디언트(위→아래). 기본 / 클리어.</summary>
    public static readonly Color32 DotNumTop = new Color32(0xA4, 0xD5, 0xE3, 0xFF);
    public static readonly Color32 DotNumBottom = new Color32(0x08, 0x8D, 0xA6, 0xFF);
    /// <summary>현재 단 숫자. 지금은 미완료와 같은 색 — 현재 단 시안(UI/dot_current)이 오면 함께 정한다.</summary>
    public static readonly Color32 DotNumCurrentTop = DotNumTop;
    public static readonly Color32 DotNumCurrentBottom = DotNumBottom;
    public static readonly Color32 DotNumClearTop = new Color32(0x1F, 0xC8, 0x43, 0xFF);
    public static readonly Color32 DotNumClearBottom = new Color32(0x02, 0x72, 0x0A, 0xFF);

    // 상태박스 안쪽 흰 칸 / 게이지 / 창
    private static readonly Color32 InsetBorder = new Color32(0x29, 0x31, 0x3B, 0xFF);
    private static readonly Color32 WindowFace = new Color32(0xCC, 0xD9, 0xDD, 0xFF);
    private static readonly Color32 HeaderBottom = new Color32(0xBE, 0xCF, 0xD4, 0xFF);
    private static readonly Color32 HandleFace = new Color32(0xF4, 0xFC, 0xFC, 0xFF);
    /// <summary>슬라이더 채움.</summary>
    public static readonly Color32 SliderFill = new Color32(0x9E, 0xC8, 0xD4, 0xFF);
    /// <summary>창 뒤 어둠막 — 시안 #000000 70%.</summary>
    public static readonly Color WindowDim = new Color(0f, 0f, 0f, 0.7f);
    private static readonly Color32 GaugeTrackFace = new Color32(0x6C, 0x84, 0x87, 0xFF);
    private static readonly Color32 GaugeTrackEdge = new Color32(0x33, 0x4B, 0x52, 0xFF);
    private static readonly Color32 GaugeFillEdge = new Color32(0x40, 0xB1, 0x17, 0xFF);
    private static readonly Color32 GaugeFillCore = new Color32(0x57, 0xF8, 0x6A, 0xFF);

    // ⚠️ 캐시 검사에 `??=`를 쓰면 안 된다. `??=`는 C# null만 보는데, UnityEngine.Object는
    //    파괴된 뒤에도 C# 참조가 살아 있다(== 연산자만 오버로드돼 있다). Play를 멈췄다 켜면
    //    텍스처가 파괴된 채 참조만 남아 **파괴된 스프라이트를 그대로 돌려주게** 된다.
    private static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

    private static Sprite Cached(string key, Func<Sprite> make)
    {
        if (cache.TryGetValue(key, out var s) && s != null) return s;
        s = make();
        cache[key] = s;
        return s;
    }

    // ── 공개 스프라이트 ──────────────────────────────────────────────────────

    /// <summary>버튼 평상시 (= 높이 80 패널).</summary>
    public static Sprite Raised => Panel(80);

    /// <summary>버튼 호버 — 면만 밝게. 시안에 호버 상태는 없지만, 마우스 게임에서
    /// 반응이 없으면 "눌리는 건가?"를 알 수 없다. 배색은 유지하고 명도만 올린다.</summary>
    public static Sprite RaisedHover => Cached("hover", () =>
        Build(32, 80, OuterRadius(6f), 12, FaceGrad(Lighten(FaceBottom, .35f), Lighten(FaceTop, .35f)), false, Solid(EdgeOuter), Solid(EdgeInner), sliceY: 12));

    /// <summary>버튼 눌림 — 그라디언트를 뒤집고 안쪽 테두리를 어둡게. 방향이 뒤집혀야
    /// "들어갔다"가 읽힌다. 색만 바꾸면 눌린 느낌이 나지 않는다.</summary>
    public static Sprite Sunken => Cached("sunken", () =>
        Build(32, 80, OuterRadius(6f), 12, FaceGrad(FaceTop, Darken(FaceBottom, .12f)), false, Solid(EdgeOuter), Solid(EdgeOuter), sliceY: 12));

    /// <summary>같은 배색의 패널. 시안 높이를 그대로 넘긴다(상태박스 172 등).</summary>
    public static Sprite Panel(int designHeight) => Cached($"panel{designHeight}", () =>
        Build(32, designHeight, OuterRadius(6f), 12, FaceGrad(FaceBottom, FaceTop), false, Solid(EdgeOuter), Solid(EdgeInner), sliceY: 12));

    /// <summary>상태박스 안쪽 흰 칸 / 슬라이더 홈 — 흰 바탕 + 먹색 테두리, 모서리 각짐.</summary>
    public static Sprite InsetBox => InsetBoxOf(56);

    public static Sprite InsetBoxOf(int designHeight) => Cached($"inset{designHeight}", () =>
        Build(32, designHeight, 0f, 12, _ => (Color)Color.white, false, Solid(InsetBorder), null, sliceY: SliceFor(0f)));

    // ── 창(일시정지 / 경고) ──────────────────────────────────────────────────
    // 시안 Settings 572:588 · Dialog 572:441. 둘 다 같은 부품이고 높이만 다르다.

    /// <summary>창 몸통 — 둥근 모서리 12, 면 #CCD9DD, 테두리 #5A717F.
    /// 면이 단색이라 위아래로도 잘라 늘릴 수 있다(그라디언트가 없으니 계단이 안 생긴다).</summary>
    public static Sprite WindowBody => Cached("winbody", () =>
        Build(48, 48, 12f, 18, _ => (Color)WindowFace, false, Solid(EdgeOuter), null, sliceY: 18));

    /// <summary>창 머리띠 — **위쪽만** 둥글다(아래는 몸통과 맞닿아 각져야 한다).
    /// 테두리를 넣어두면 창 바깥선이 머리띠 구간에서 끊기지 않고, 아래쪽 선이
    /// 그대로 머리띠↔몸통 구분선이 된다(시안에서 몸통 위쪽 stroke가 하는 역할).</summary>
    public static Sprite WindowHeader => Cached("winhead", () =>
        Build(48, 83, 12f, 18, Grad(HeaderBottom, 0.1058f, Color.white, 1f), false, Solid(EdgeOuter), null,
              sliceY: 18, topRoundedOnly: true));

    /// <summary>슬라이더 손잡이 — 20×36 흰 알약(각짐) + 먹색 테두리.</summary>
    public static Sprite SliderHandle => Cached("shandle", () =>
        Build(20, 36, 0f, 0, _ => (Color)HandleFace, false, Solid(InsetBorder), null));

    /// <summary>
    /// 안내문 띠 — 시안 Tutorial 572:467. 반투명 면 + **불투명 테두리** + 모서리 2.
    /// 같은 색을 알파만 달리해 얹는 구조라, 테두리가 있어야 띠의 경계가 배경과 분리된다.
    /// (예전엔 테두리 없이 면만 깔아서 밝은 배경 위에서 띠가 어디까지인지 안 보였다.)
    /// </summary>
    public static Sprite GuidePlate => Cached("guide", () =>
        Build(32, 58, 2f, 12, _ => GuideBackdrop, false, Solid(GuideStroke), null, sliceY: SliceFor(2f)));

    /// <summary>창 닫기 ✕. 시안에는 44×44 회색 자리표시만 있어서 아이콘은 여기서 그린다.</summary>
    public static Sprite CloseIcon => Cached("close", () => BuildCross(44, 4f));

    /// <summary>단 표시 원. 시안은 작은 원 60 / 큰 원(5단) 80 두 가지다.</summary>
    public static Sprite Dot(int designSize, bool cleared) => Cached($"dot{designSize}{cleared}", () =>
        Build(designSize, designSize, designSize * 0.5f, 0,
              cleared ? ClearGrad() : FaceGrad(FaceBottom, FaceTop), false,
              Solid(EdgeOuter), Solid(cleared ? (Color)Color.white : EdgeInner)));

    /// <summary>파워 게이지 바깥 알약 틀.</summary>
    public static Sprite GaugeFrame => Cached("gframe", () =>
        Build(96, 64, 32f, 32, FaceGrad(new Color32(0x87, 0xB0, 0xC9, 0xFF), FaceTop), false,
              Solid(EdgeOuter),
              // 시안은 안쪽 테두리가 세로 그라디언트다 — t=0이 아래라 위/아래를 뒤집어 넣는다.
              Grad(new Color32(0x6D, 0x8D, 0xA8, 0xFF), 0f, new Color32(0xF4, 0xFC, 0xFC, 0xFF), 1f)));

    /// <summary>파워 게이지 안쪽 홈(빈 트랙).</summary>
    public static Sprite GaugeTrack => Cached("gtrack", () =>
        Build(80, 40, 20f, 20, _ => (Color)GaugeTrackFace, true,
              // 시안은 홈 테두리가 **가로** 3단 그라디언트다(왼쪽 어둡고 오른쪽 흰색).
              t => t < 0.345f ? MixLinear(new Color32(0x33, 0x4B, 0x52, 0xFF), new Color32(0x5B, 0x7D, 0x87, 0xFF), t / 0.345f)
                              : MixLinear(new Color32(0x5B, 0x7D, 0x87, 0xFF), Color.white, (t - 0.345f) / 0.655f),
              null));

    /// <summary>파워 게이지 채움 — 가운데가 밝은 가로 그라디언트(시안 그대로).
    ///
    /// **밝기만 굽고 색은 넣지 않는다.** 게이지 색이 값에 따라 바뀌기 때문이다
    /// (뭉침 coral → 스윗 mint → 경계 amber). 색은 <c>Image.color</c>로 입히고,
    /// 이 스프라이트는 "가운데가 밝은" 심지 모양만 담당한다.
    ///
    /// 9-slice를 하지 않는다: 가로 그라디언트를 좌우로 자르면 심지가 늘어나 뭉갠다.
    /// 대신 <c>Image.Type.Filled</c>로 왼쪽부터 드러내면 심지 위치가 그대로 유지된다.</summary>
    public static Sprite GaugeFill => Cached("gfill", () =>
        Build(640, 40, 20f, 0,
              t => Color.Lerp(new Color(0.70f, 0.70f, 0.70f), Color.white,
                              1f - Mathf.Abs(t * 2f - 1f)), true,
              null, null));

    /// <summary>
    /// 시안의 초록. "좋다/안전하다"를 말하는 자리에 쓴다 —
    /// 게이지 스윗 구간, 보드 위 뿌림 링의 스윗 밴드, 위험 개념이 없는 게이지(5단)의 기본색.
    /// **한 군데서만 정의한다** — 같은 뜻을 두 색으로 말하면 플레이어가 둘을 다른 신호로 읽는다.
    /// </summary>
    public static readonly Color32 SafeGreen = new Color32(0x57, 0xF8, 0x6A, 0xFF);

    // ── 빌더 ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 시안의 cornerRadius는 **면 기준**이다. 시안은 어두운 테두리를 박스 **바깥**에
    /// 그리므로 바깥 곡률이 radius + 테두리가 된다(버튼 6 + 4 = 10).
    /// 우리는 테두리를 안쪽에 그리니 스프라이트 반경을 그만큼 키워야 같은 실루엣이 나온다.
    /// 이걸 안 하면 모서리가 시안보다 각져 보인다.
    /// </summary>
    private static float OuterRadius(float designRadius) => designRadius + EdgeOuterW;

    /// <summary>단색을 그라디언트 함수로 감싼다.</summary>
    private static Func<float, Color> Solid(Color c) => _ => c;

    /// <summary>시안의 그라디언트 정지점을 그대로 옮긴다(offset이 0이 아닌 경우가 있다).</summary>
    private static Func<float, Color> Grad(Color a, float pa, Color b, float pb) =>
        t => MixLinear(a, b, Mathf.InverseLerp(pa, pb, t));

    private static float SrgbToLinear(float c) =>
        c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
    private static float LinearToSrgb(float c) =>
        c <= 0.0031308f ? c * 12.92f : 1.055f * Mathf.Pow(c, 1f / 2.4f) - 0.055f;

    /// <summary>
    /// **선형 광량 공간**에서 섞는다. sRGB 값을 그대로 Lerp하면 중간이 실제보다
    /// 어둡고 탁해진다 — 시안과 나란히 놓으면 가운데가 파랗게 죽어 보였다.
    /// (같은 두 색이라도 섞는 공간이 다르면 중간색이 달라진다.)
    /// </summary>
    private static Color MixLinear(Color a, Color b, float t) => new Color(
        LinearToSrgb(Mathf.Lerp(SrgbToLinear(a.r), SrgbToLinear(b.r), t)),
        LinearToSrgb(Mathf.Lerp(SrgbToLinear(a.g), SrgbToLinear(b.g), t)),
        LinearToSrgb(Mathf.Lerp(SrgbToLinear(a.b), SrgbToLinear(b.b), t)), 1f);

    private static Color Lighten(Color32 c, float t) => Color.Lerp(c, Color.white, t);
    private static Color Darken(Color32 c, float t) => Color.Lerp(c, Color.black, t);

    /// <summary>t=0 아래 → t=1 위. 섞기는 선형 광량 공간에서 한다(MixLinear 참고).</summary>
    private static Func<float, Color> FaceGrad(Color bottom, Color top) => t => MixLinear(bottom, top, t);

    /// <summary>시안의 클리어 원: 아래 초록 → 0.27에서 연두 → 위 흰색.</summary>
    private static Func<float, Color> ClearGrad() => t =>
        t < 0.27f ? Color.Lerp(ClearLow, ClearMid, Mathf.InverseLerp(0.06f, 0.27f, t))
                  : Color.Lerp(ClearMid, Color.white, Mathf.InverseLerp(0.27f, 1f, t));

    /// <param name="face">면 색. t는 세로면 아래→위, 가로면 왼→오른쪽.</param>
    /// <param name="outer">가장 바깥 EdgeOuterW px. null이면 면으로 채운다. 면과 같은 t를 받는다.</param>
    /// <param name="inner">그 안쪽 EdgeInnerW px. null이면 면으로 채운다.</param>
    /// <remarks>색의 알파도 그대로 쓴다 — 반투명 면(안내문 띠) 위에 불투명 테두리를 올릴 수 있다.</remarks>
    /// <param name="sliceY">위아래 9-slice 폭. 면이 **단색일 때만** 0보다 크게 둔다 —
    /// 세로 그라디언트를 세로로 잘라 늘리면 가운데가 늘어나 계단이 생긴다.</param>
    /// <param name="topRoundedOnly">위 두 모서리만 둥글게. 창 머리띠용.</param>
    private static Sprite Build(int w, int h, float radius, int sliceX,
                                Func<float, Color> face, bool horizontal,
                                Func<float, Color> outer, Func<float, Color> inner,
                                int sliceY = 0, bool topRoundedOnly = false)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,   // 둥근 모서리는 보간이 있어야 계단이 안 보인다
            wrapMode = TextureWrapMode.Clamp
        };

        var px = new Color[w * h];
        const int SS = 4;   // 곡선을 4×4 슈퍼샘플링. 이 크기에서는 비용이 무시할 수준이다

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float ar = 0f, ag = 0f, ab = 0f, aa = 0f, covered = 0f;

                for (int sy = 0; sy < SS; sy++)
                {
                    for (int sx = 0; sx < SS; sx++)
                    {
                        float fx = x + (sx + 0.5f) / SS;
                        float fy = y + (sy + 0.5f) / SS;

                        // 둥근 사각형 안쪽으로 얼마나 들어와 있는지(px). 0 이하면 바깥.
                        float depth = -(topRoundedOnly ? TopRoundedRectSD(fx, fy, w, h, radius)
                                                       : RoundedRectSD(fx, fy, w, h, radius));
                        if (depth <= 0f) continue;

                        float t = horizontal ? fx / w : fy / h;
                        Color c;
                        if (depth < EdgeOuterW && outer != null)                    c = outer(t);
                        else if (depth < EdgeOuterW + EdgeInnerW && inner != null)  c = inner(t);
                        else                                                        c = face(t);

                        ar += c.r; ag += c.g; ab += c.b; aa += c.a; covered += 1f;
                    }
                }

                // 색은 덮인 부분만 평균, 알파는 (색의 알파 평균 × 커버리지)
                px[y * w + x] = covered > 0f
                    ? new Color(ar / covered, ag / covered, ab / covered, aa / (SS * SS))
                    : new Color(0f, 0f, 0f, 0f);
            }
        }

        tex.SetPixels(px);
        tex.Apply();

        return Sprite.Create(
            tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect,
            new Vector4(sliceX, sliceY, sliceX, sliceY));
    }

    /// <summary>가운데가 뚫린 ✕ 아이콘. 알파만 쓰고 색은 Image.color로 입힌다.</summary>
    private static Sprite BuildCross(int size, float thickness)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var px = new Color[size * size];
        float pad = size * 0.28f;              // 획이 모서리에 닿지 않게 안쪽으로
        float half = thickness * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f;
                // 두 대각선까지의 거리. 45°라 |dx∓dy|/√2 로 바로 나온다.
                float d1 = Mathf.Abs(fx - fy) * 0.70710678f;
                float d2 = Mathf.Abs(fx + fy - size) * 0.70710678f;
                bool inBox = fx >= pad && fx <= size - pad && fy >= pad && fy <= size - pad;
                float a = inBox ? Mathf.Clamp01(half - Mathf.Min(d1, d2) + 0.5f) : 0f;
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                             SpriteMeshType.FullRect, Vector4.zero);
    }

    /// <summary>위 두 모서리만 둥근 사각형. 음수 = 안쪽.</summary>
    private static float TopRoundedRectSD(float x, float y, int w, int h, float radius)
    {
        float dx = Mathf.Abs(x - w * 0.5f);
        float qx = dx - (w * 0.5f - radius);
        float qy = y - (h - radius);
        if (qx > 0f && qy > 0f) return Mathf.Sqrt(qx * qx + qy * qy) - radius;   // 위 모서리 호
        return Mathf.Max(dx - w * 0.5f, Mathf.Max(-y, y - h));                   // 나머지는 각진 사각형
    }

    /// <summary>둥근 사각형 부호거리. 음수 = 안쪽.</summary>
    private static float RoundedRectSD(float x, float y, int w, int h, float radius)
    {
        float hw = w * 0.5f, hh = h * 0.5f;
        float px = Mathf.Abs(x - hw) - (hw - radius);
        float py = Mathf.Abs(y - hh) - (hh - radius);
        float outside = Mathf.Sqrt(Mathf.Max(px, 0f) * Mathf.Max(px, 0f) +
                                   Mathf.Max(py, 0f) * Mathf.Max(py, 0f));
        return outside + Mathf.Min(Mathf.Max(px, py), 0f) - radius;
    }
}

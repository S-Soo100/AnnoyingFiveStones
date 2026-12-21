using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 스테이지별 배경 무드를 관리하는 placeholder 시스템 (v8-2).
/// Sky 그라데이션 / Table / Cloth 색상 갱신 + 주변 Primitive props 스폰.
/// 향후 실제 asset으로 교체 예정.
/// </summary>
public class BackgroundManager : MonoBehaviour
{
    [SerializeField] private SkyGradient skyGradient;
    [SerializeField] private Renderer tableRenderer;
    [SerializeField] private Renderer clothRenderer;
    [SerializeField] private Transform propsRoot;

    private List<GameObject> spawnedProps = new List<GameObject>();
    private MaterialPropertyBlock tableBlock;
    private MaterialPropertyBlock clothBlock;

    // v8-2b: 풀스크린 배경 이미지 quad (이미지가 지정된 stage에서만 활성)
    private GameObject bgImageQuad;

    // v22: 테이블(판) 전경 레이어 quad. 배경과 같은 1600×900 프레임의 투명 레이어라
    // 배경과 동일 offset/scale로 포개야 원본 합성과 일치한다. 배경보다 앞, 돗자리·돌보다 뒤.
    private GameObject boardImageQuad;

    /// <summary>M1-S5: 판(테이블) 레이어가 보이는가. 없으면(35살) 판 뒤로 숨는 낙하 대신 렌더러를 끈다(T4).</summary>
    public bool HasBoardLayer => boardImageQuad != null && boardImageQuad.activeSelf;

    // v30(리뷰 반영): v8-2e 매트(책상) 레이어 기계(matImageQuad·ApplyMatImage 등)는 v17에서
    // 상시 비활성이 된 뒤 죽은 코드였다 — 전부 삭제. 테이블 레이어는 boardImageQuad가 정본.

    // v8-2f: 보드 영역 base — config.BoardCenter/BoardSize.
    private Vector2 boardBaseCenter;
    private Vector2 boardBaseSize;
    // v9: 사다리꼴 보드 영역 base.
    private Vector2[] boardBaseQuad;

    [Header("Live Tuning — 보드(플레이 영역)")]
    [SerializeField] private Vector2 liveBoardOffset = Vector2.zero; // 보드 중심 가산(월드)
    [SerializeField] private Vector2 liveBoardScale  = Vector2.one;  // 보드 크기 배율

    // v8-2c: 라이브 튜닝 (Play 중 Inspector로 quad offset/scale 미세조정). 만족 시 값을 StageConfig에 옮긴다.
    [Header("Live Tuning — Play 중 Inspector로 조정")]
    [SerializeField] private bool liveTuningEnabled = false; // v12 침대 라이브튜닝 세션 완료 → 복귀
    [SerializeField] private Vector2 liveOffset = Vector2.zero;
    [SerializeField] private Vector2 liveScale  = Vector2.one;

    private StageConfig lastImageConfig; // 최근 이미지 모드 stage 기록

    /// <summary>하늘 backdrop의 월드 z. 배경 이미지 quad(월드 40)보다 뒤여야 한다. 카메라 far=1000이라 여유는 충분.</summary>
    private const float SkyBackdropZ = 60f;

    private void Awake()
    {
        // 씬 참조 자동 해결
        if (skyGradient == null)
            skyGradient = FindFirstObjectByType<SkyGradient>();

        // v18: 하늘을 배경 이미지 뒤로 물린다.
        // 씬의 하늘은 z=0.05 — 배경 quad(카메라 로컬 z=50 → 월드 40)보다 앞이라 배경을 덮어버렸고,
        // 그래서 지금까지는 이미지 모드에서 하늘을 아예 껐다. 그런데 새 배경 렌더(ex35/ex40)는
        // 위쪽이 투명하게 빠져 있어 **하늘이 비쳐야 완성되는 그림**이다 → 뒤로 물리고 켜둔다.
        // 런타임에만 옮긴다(에디터에서 씬을 더럽히지 않기 위해).
        if (skyGradient != null)
        {
            var p = skyGradient.transform.position;
            skyGradient.transform.position = new Vector3(p.x, p.y, SkyBackdropZ);
        }
        if (tableRenderer == null)
            tableRenderer = GameObject.Find("Table")?.GetComponent<Renderer>();
        if (clothRenderer == null)
            clothRenderer = GameObject.Find("Cloth")?.GetComponent<Renderer>();
        if (propsRoot == null)
        {
            var rootGo = new GameObject("StageProps");
            propsRoot = rootGo.transform;
        }

        tableBlock = new MaterialPropertyBlock();
        clothBlock = new MaterialPropertyBlock();
    }

    /// <summary>스테이지 전환 시 GameManager.StartStage에서 호출.</summary>
    public void ApplyStage(StageConfig config)
    {
        if (config == null) return;
        var look = config.Look;   // 그림·색·노는 자리 (에셋이 없어도 null이 아니다 — 기본값 임시 객체)

        // v26: 스테이지별 보드 프로필을 가장 먼저 적용 — 아래의 UnifiedQuad 등록,
        // SkyFloorY 자동 동기, CatchSystem 재계산, 돗자리 동기가 전부 이 값을 탄다.
        BoardSpace.ApplyProfile(UsableBoard(config.Age, look.Board));
        BoardSpace.ApplyEdges(look.Edges);   // M1-S5: 변 프로필도 같은 시점에(보드 하나 유지)

        // v8-2f: 보드 영역 override (책상 wood = 플레이 영역). 미설정 stage는 Cloth.bounds 폴백.
        boardBaseCenter = config.BoardCenter;
        boardBaseSize   = config.BoardSize;
        // v17 보드 통일 → v26 계승: 판정·시각은 BoardSpace 하나를 읽고, 그 값이 위 ApplyProfile로
        // 스테이지별 로드된다. (구 config.BoardQuad 수동 측정 체계는 v30에서 완전 삭제 — 이력은 git)
        boardBaseQuad   = BoardSpace.UnifiedQuad;
        if (Application.isPlaying) { liveBoardOffset = Vector2.zero; liveBoardScale = Vector2.one; }
        ApplyBoardOverride();

        bool useImage = look.Background != null;
        bool hideTableCloth = useImage; // v30: 구 MatImage 조건 삭제 — 모든 정식 스테이지가 배경 이미지를 가진다

        if (useImage)
        {
            // 풀스크린 이미지 사용 — Sky/Props 숨김 (이미지가 이미 다 그려진 풀배경)
            ApplyBgImage(look.Background, config.BgImageOffset, config.BgImageScale);
            // v18: 하늘을 끄지 않는다 — 배경이 알파로 빠진 부분(ex35 위쪽 하늘, ex40 창밖)을 채운다.
            // 불투명 배경(age10~30 등)에서는 완전히 가려지므로 눈에 띄는 변화가 없다.
            if (skyGradient != null) skyGradient.gameObject.SetActive(true);
            skyGradient?.ApplyColors(look.SkyBottom, look.SkyTop);
            ClearProps();

            lastImageConfig = config;
            // 라이브 튜닝 시작 값 = stage 기본값(편의). bg 이미지만. 매트는 공통 블록에서 처리.
            if (Application.isPlaying)
            {
                liveOffset = config.BgImageOffset;
                liveScale  = config.BgImageScale;
            }
        }
        else
        {
            // placeholder 모드 — 이미지 quad 숨기고 기존 색상/Props 사용
            if (bgImageQuad != null) bgImageQuad.SetActive(false);
            lastImageConfig = null;
            if (skyGradient != null) skyGradient.gameObject.SetActive(true);
            skyGradient?.ApplyColors(look.SkyBottom, look.SkyTop);

            // 색상 갱신 (placeholder 모드에서만 의미 있음 — Renderer가 꺼져도 미래 대비 안전망으로 유지)
            if (tableRenderer != null)
            {
                tableRenderer.GetPropertyBlock(tableBlock);
                tableBlock.SetColor("_BaseColor", config.TableColor);
                tableRenderer.SetPropertyBlock(tableBlock);
            }
            if (clothRenderer != null)
            {
                clothRenderer.GetPropertyBlock(clothBlock);
                clothBlock.SetColor("_BaseColor", config.ClothColor);
                clothRenderer.SetPropertyBlock(clothBlock);
            }

            ClearProps();
            if (config.Props != null)
            {
                foreach (var prop in config.Props)
                    SpawnProp(prop);
            }
        }

        // ── v22: 테이블(판) 전경 레이어 — 배경이 있는 스테이지에서만, 배경과 동일 transform ──
        if (useImage && look.BoardLayer != null)
            ApplyBoardImage(look.BoardLayer, config.BgImageOffset, config.BgImageScale);
        else if (boardImageQuad != null)
            boardImageQuad.SetActive(false);

        // ── 공통: Table Renderer 가시성 ──
        if (tableRenderer != null) tableRenderer.enabled = !hideTableCloth;

        // ── v17 보드 통일: Cloth를 "전 스테이지 공통 돗자리"로 되살린다 ──────────
        // 기획서 v11 §2: 배경은 분위기 전용, 보드는 그 위에 깔린 별도 오브젝트.
        // Cloth는 원래 기획서 v2의 "빨간 보드"였는데 배경 이미지 도입 후 꺼둔 것이었다.
        // 이제 BoardSpace에 맞춰 항상 보이게 하면, 배경이 무엇이든 노는 자리가 하나가 된다.
        SyncBoardMat();
    }

    /// <summary>계산할 수 없는 노는 자리(뒤집힘·폭 없음)면 오류를 남기고 기본값으로 — 인스펙터에서 잘못 고쳐도 게임은 계속된다.</summary>
    private static BoardProfile UsableBoard(int age, BoardProfile b)
    {
        // 정상 조건을 긍정형으로 적어 NaN도 걸러진다
        if (b.BackY - b.FrontY >= 1f && b.BackHalf > 0f && b.FrontHalf > b.BackHalf) return b;

        Debug.LogError($"[BackgroundManager] age{age} 노는 자리를 쓸 수 없음 — BackY={b.BackY} FrontY={b.FrontY} " +
                       $"BackHalf={b.BackHalf} FrontHalf={b.FrontHalf} CenterX={b.CenterX}. 기본값으로 계속");
        return StageLook.DefaultBoard;
    }

    /// <summary>v17 — Cloth를 BoardSpace(전 스테이지 공통 보드)에 맞춰 배치하고 항상 보이게 한다.
    ///
    /// Cloth에는 이미 <c>TrapezoidQuad</c>가 붙어 있어 윗변이 좁은 사다리꼴 메시를 만든다.
    /// 그 비율(topNarrow)과 BoardSpace의 뒷변/앞변 반폭 비가 거의 일치하므로,
    /// 위치·크기만 맞추면 "보이는 돗자리 = 판정 영역"이 성립한다.</summary>
    private void SyncBoardMat()
    {
        if (clothRenderer == null) return;

        var t = clothRenderer.transform;
        float width  = BoardSpace.FrontHalfWidth * 2f;                              // 앞변 기준(사다리꼴 밑변)
        float depth  = Mathf.Abs(BoardSpace.FrontScreenY - BoardSpace.BackScreenY);
        float centerY = (BoardSpace.BackScreenY + BoardSpace.FrontScreenY) * 0.5f;

        // ⚠️ 판정 quad(ApplyBoardOverride)와 **똑같은 live 보정**을 적용해야 한다.
        // 한쪽에만 적용하면 라이브 튜닝을 켜는 순간 "보이는 돗자리 ≠ 판정 영역"이 되어
        // 방금 없앤 버그 클래스가 그대로 되살아난다. 튜닝 중에도 둘은 항상 같아야 한다.
        t.position   = new Vector3(BoardSpace.CenterScreenX + liveBoardOffset.x,
                                   centerY + liveBoardOffset.y,
                                   t.position.z);
        t.localScale = new Vector3(width * liveBoardScale.x, depth * liveBoardScale.y, 1f);

        // 사다리꼴 비율도 BoardSpace에서 파생시킨다. 씬 값(topNarrow)을 그대로 두면
        // 뒷변 폭을 바꿨을 때 "보이는 사다리꼴 ≠ 판정 사다리꼴"이 된다.
        var trap = clothRenderer.GetComponent<TrapezoidQuad>();
        if (trap != null) trap.Rebuild(TrapezoidQuad.NarrowFromBoardSpace);

        // v17: 돗자리 비주얼(테두리·짜임·밑그림자). 배경마다 원근이 달라 변이 나란해질 수 없으므로,
        // "위에 놓인 물건"으로 읽히게 만들어 그 차이를 흡수한다.
        var matVisual = clothRenderer.GetComponent<BoardMatVisual>();
        if (matVisual == null)
            matVisual = clothRenderer.gameObject.AddComponent<BoardMatVisual>();

        // v23: 돗자리는 디버그 오버레이로 강등 — 평시 숨김, Tools 토글(BoardMatVisual.DebugShow)로만 표시.
        // 정식 아트(배경+판 레이어)가 플레이면을 그리고, 판정 영역은 BoardSpace가 그대로 지킨다.
        matVisual.ApplyVisibility();
    }

    private void EnsureBgImageQuad()
    {
        if (bgImageQuad == null) bgImageQuad = CreateFullscreenLayerQuad("BgImageQuad");
    }

    private void EnsureBoardImageQuad()
    {
        if (boardImageQuad == null) boardImageQuad = CreateFullscreenLayerQuad("BoardImageQuad");
    }

    /// <summary>v30(리뷰 반영) — 풀스크린 레이어 quad 공통 생성기 (구 bg/board 중복 통합).
    /// 카메라 자식·콜라이더 제거·URP Unlit 알파 블렌딩+Emission(조명 무관 밝기).
    /// v18: 알파를 살린다 — 불투명 텍스처는 알파 전부 1이라 결과 동일, 투명 레이어는 필수.
    /// 위치/스케일은 ApplyFullscreenQuad가 stage별로 갱신.</summary>
    private static GameObject CreateFullscreenLayerQuad(string name)
    {
        var cam = Camera.main;
        if (cam == null || !cam.orthographic) return null;

        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        var col = quad.GetComponent<Collider>();
        if (col != null) Object.Destroy(col);

        quad.transform.SetParent(cam.transform, false); // 카메라 자식 — 카메라 따라다닐 수 있도록
        quad.transform.localRotation = Quaternion.identity;

        var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        mat.EnableKeyword("_EMISSION");
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        SetTransparent(mat);
        quad.GetComponent<Renderer>().material = mat;

        quad.SetActive(false);
        return quad;
    }

    /// <summary>v30 — 텍스처를 레이어 quad에 적용(BaseMap+EmissionMap 동일 텍스처).
    /// 텍스처가 없으면 quad 숨김 (구 bg/board 중복 통합).</summary>
    private static void SetLayerTexture(GameObject quad, Texture2D tex, string label)
    {
        if (tex == null)
        {
            Debug.LogWarning($"[BackgroundManager] {label} image not found");
            quad.SetActive(false);
            return;
        }

        var mat = quad.GetComponent<Renderer>().material;
        mat.SetTexture("_BaseMap", tex);
        mat.SetColor("_BaseColor", Color.white);
        mat.SetTexture("_EmissionMap", tex);
        mat.SetColor("_EmissionColor", Color.white);

        quad.SetActive(true);
    }

    // ── v8-2f 보드 영역 override ─────────────────────────────────────────────

    /// <summary>boardBase + live델타로 BoardBounds override 설정. quad 있으면 quad 경로, Size.zero면 해제.</summary>
    private void ApplyBoardOverride()
    {
        // v9: quad 경로 — 4꼭짓점을 centroid 기준 scale + offset
        if (boardBaseQuad != null && boardBaseQuad.Length == 4)
        {
            Vector2 c = (boardBaseQuad[0] + boardBaseQuad[1] + boardBaseQuad[2] + boardBaseQuad[3]) * 0.25f;
            Vector2[] q = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                Vector2 p = boardBaseQuad[i];
                q[i] = new Vector2(
                    (p.x - c.x) * liveBoardScale.x + c.x,
                    (p.y - c.y) * liveBoardScale.y + c.y
                ) + liveBoardOffset;
            }
            BoardBounds.SetQuadOverride(q);
        }
        else if (boardBaseSize == Vector2.zero)
        {
            BoardBounds.ClearOverride();
        }
        else
        {
            Vector2 center = boardBaseCenter + liveBoardOffset;
            Vector2 s = new Vector2(boardBaseSize.x * liveBoardScale.x, boardBaseSize.y * liveBoardScale.y);
            BoardBounds.SetOverride(new Rect(center.x - s.x * 0.5f, center.y - s.y * 0.5f, s.x, s.y));
        }
        // v11-fix3 보강 (Gemini 리뷰): 모든 경로 공통 — quad/Rect/Clear 후 CatchSystem 재계산
        FindFirstObjectByType<CatchSystem>()?.RecalculateBoardSurface();
    }

    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>quad 위치/스케일을 stage별 offset/scale로 갱신.</summary>
    private void ApplyQuadTransform(Vector2 offset, Vector2 scale)
        => ApplyFullscreenQuad(bgImageQuad, offset, scale, 50f); // 로컬 z 50 → 월드 40

    /// <summary>v22: 판 레이어 — 배경(월드 40)보다 앞, 돗자리·돌(z≈0)보다 뒤인 월드 30.</summary>
    private void ApplyBoardQuadTransform(Vector2 offset, Vector2 scale)
        => ApplyFullscreenQuad(boardImageQuad, offset, scale, 40f); // 로컬 z 40 → 월드 30

    private void ApplyFullscreenQuad(GameObject quad, Vector2 offset, Vector2 scale, float localZ)
    {
        if (quad == null) return;
        var cam = Camera.main;
        if (cam == null || !cam.orthographic) return;

        float h = 2f * cam.orthographicSize;
        float w = h * cam.aspect;
        quad.transform.localPosition = new Vector3(offset.x, offset.y, localZ);
        quad.transform.localScale = new Vector3(w * scale.x, h * scale.y, 1f);
    }

    /// <summary>v22: 테이블(판) 전경 레이어 적용 — 배경과 동일 transform으로 포갠다.</summary>
    private void ApplyBoardImage(Texture2D tex, Vector2 offset, Vector2 scale)
    {
        EnsureBoardImageQuad();
        if (boardImageQuad == null) return;

        ApplyBoardQuadTransform(offset, scale);
        SetLayerTexture(boardImageQuad, tex, "Board");
    }

    /// <summary>URP Unlit/Lit을 알파 블렌딩으로 전환. <see cref="BoardMatVisual"/>과 동일한 설정을 쓴다.</summary>
    private static void SetTransparent(Material m)
    {
        m.SetFloat("_Surface", 1f);           // Transparent
        m.SetFloat("_Blend", 0f);             // Alpha
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }

    private void ApplyBgImage(Texture2D tex, Vector2 offset, Vector2 scale)
    {
        EnsureBgImageQuad();
        if (bgImageQuad == null) return;

        ApplyQuadTransform(offset, scale);
        SetLayerTexture(bgImageQuad, tex, "Background");
    }

    // 라이브 튜닝: Play 중 Inspector에서 liveOffset/liveScale 바꾸면 즉시 quad에 반영.
    private void OnValidate()
    {
        if (!Application.isPlaying) return;
        if (!liveTuningEnabled) return;
        if (lastImageConfig == null || bgImageQuad == null || !bgImageQuad.activeSelf) return;
        ApplyQuadTransform(liveOffset, liveScale);

        // v22: 판 레이어는 배경과 한 몸 — 같은 live 값으로 함께 움직인다.
        if (boardImageQuad != null && boardImageQuad.activeSelf)
            ApplyBoardQuadTransform(liveOffset, liveScale);

        // 보드 override 라이브 갱신 (BoardBoundsDebugDrawer 빨간 박스가 즉시 반영)
        ApplyBoardOverride();
        SyncBoardMat(); // v17: 돗자리도 함께 — 보이는 것과 판정이 튜닝 중에도 어긋나지 않게
    }

    private void ClearProps()
    {
        foreach (var go in spawnedProps)
        {
            if (go != null)
                Object.Destroy(go);
        }
        spawnedProps.Clear();
    }

    private void SpawnProp(BackgroundProp p)
    {
        PrimitiveType type = p.Shape switch
        {
            BackgroundPropShape.Cube     => PrimitiveType.Cube,
            BackgroundPropShape.Sphere   => PrimitiveType.Sphere,
            BackgroundPropShape.Cylinder => PrimitiveType.Cylinder,
            BackgroundPropShape.Capsule  => PrimitiveType.Capsule,
            _                           => PrimitiveType.Cube,
        };

        var go = GameObject.CreatePrimitive(type);
        go.name = $"BgProp_{type}";
        go.transform.SetParent(propsRoot, false);
        go.transform.position = p.Position;
        go.transform.localScale = p.Scale;

        // Collider 제거 — 낙 판정 / 물리에 영향을 주지 않도록
        var col = go.GetComponent<Collider>();
        if (col != null)
            Object.Destroy(col);

        // 머테리얼 색 + Emission (조명 의존 제거, URP _BaseColor)
        var rd = go.GetComponent<Renderer>();
        if (rd != null)
        {
            // 새 머테리얼 인스턴스에 색 적용 (다른 prop과 공유 방지)
            var mat = rd.material;
            mat.SetColor("_BaseColor", p.Color);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", p.Color * 0.4f);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }

        spawnedProps.Add(go);
    }
}

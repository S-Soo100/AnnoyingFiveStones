using UnityEngine;

/// <summary>
/// 2026-12-08 — 받기 불꽃 (분석서-타격감3종 §1).
///
/// 공중의 돌이 손에 **잡히는 순간에만** 짧은 빛살 6줄이 받은 자리에서 퍼졌다 사라진다.
/// 받기는 플레이어가 가장 자주 하는 동작인데 손맛이 SFX + 돌 팝뿐이라 가장 가벼웠다(11-16 B2 보류분).
///
/// - 2026-12-21: "너무 미미해서 있는지 모르겠다"(김그린 피드백) → 색·크기·시간을 키웠다.
///   주원인은 가려짐: 빛살이 0.55까지만 퍼져 앞에 있는 돌에 덮였고, 돌 밖으로 나올 땐 이미 흐려졌다. 얇고 짧고 벽과 비슷한 색이기도 했다.
///   지금은 흰 심지 + 주황 테두리를 텍스처에 구워, 손·벽·하늘 어느 위에서든 한쪽은 대비가 난다.
/// - 호출은 <see cref="Stone.SetState"/> 한 곳 — "InAir/Bouncing → Caught"일 때만.
///   1~4단 받기 · 튕긴 돌 재포획 · 5단 손등 받기 · 5단 낚아채기가 모두 이 전환을 지난다.
/// - 히트스톱은 **넣지 않는다**: 1~4단은 받자마자 다음 던지기, 5단은 돌 5개가 동시에 공중이라
///   멈추면 입력 지연·타이밍 변화가 생긴다.
/// - <see cref="ScatterFx"/>와 따로 둔 이유: 먼지는 **보드 평면** 투영(원근)이고 불꽃은 **하늘(화면 평면)**이다.
/// - 2.5D 좌표: X=좌우, Y=상하, Z=깊이(카메라 z=-10, 작을수록 앞).
///   불꽃 z=-0.6: 손(-0.5)보다 앞, Spotlight 덮개(-1)보다 뒤 → 어둠 기믹에서는 손처럼 가려진다.
///   Quad 노말(0,0,-1)은 그대로 두고 **Z축으로만** 돌린다(카메라를 계속 바라본다).
/// - 텍스처는 코드로 그린 부드러운 원(AI 이미지 생성 없음). 셰이더는 그림자·먼지와 같은 경로.
/// - Time.deltaTime으로 돈다: 마지막 받기 직후 클리어 히트스톱(timeScale=0) 동안 불꽃도 같이 멈췄다 이어진다.
/// </summary>
public class CatchFx : MonoBehaviour
{
    private const int PoolSize = 40;            // 5단 동시 5개 × 6줄 = 30 + 여유
    private const int RaysPerCatch = 6;
    private const float AngleJitterDeg = 15f;
    private const float Duration = 0.28f;       // ease-out
    private const float RadiusStart = 0.40f;    // 돌(팝 포함 반지름 약 0.4) 가장자리에서 시작 — 돌에 가리지 않게
    private const float RadiusEnd = 1.25f;      // 퍼지는 거리(월드). ortho 7 기준 화면 높이 14
    private const float LengthStart = 0.75f, LengthEnd = 0.22f;
    private const float Width = 0.15f;
    private const float Stage5Scale = 0.7f;     // 5단은 다섯 개가 거의 동시에 터진다 — 겹쳐서 화면을 덮지 않게
    private const float RayZ = -0.6f;
    private static readonly Color CoreColor = Color.white;
    private static readonly Color RimColor = new Color(1.00f, 0.42f, 0.05f);

    private struct Ray
    {
        public Transform Tr;
        public Renderer R;
        public bool Active;
        public float T, Scale;
        public Vector2 Origin, Dir;
        public int Serial;
    }

    private static CatchFx instance;

    private Ray[] pool;
    private int serial;
    // 연출 난수는 게임 난수(UnityEngine.Random)와 분리한다 — 던지기 회전·낙하 속도·옆 흐름이 전역 Random을 쓰므로
    // 여기서 뽑으면 시드 고정 검증의 재현이 어긋난다(ScatterFx의 fxRng와 같은 원칙, 리뷰 지적 2026-12-08).
    private readonly System.Random rng = new System.Random();
    private MaterialPropertyBlock mpb;
    private static Material sharedMat;
    private static Texture2D sharedTex;

    /// <summary>받은 자리(월드)에 불꽃 한 번. 인스턴스가 없으면 만든다.</summary>
    public static void Spawn(Vector3 worldPos)
    {
        EnsureInstance();
        instance.SpawnAt(worldPos);
    }

    private static void EnsureInstance()
    {
        if (instance == null) instance = new GameObject("CatchFx").AddComponent<CatchFx>();
    }

    /// <summary>풀(Quad 40개 + 텍스처)을 게임 시작 때 미리 만든다. 첫 받기 순간에 만들면 바로 그 프레임이 끊긴다
    /// (리뷰 지적 2026-12-08). 이 게임은 씬을 다시 불러오지 않으므로(GameScene 하나) 시작 때 한 번이면 된다.
    /// 그래도 씬이 바뀌면 Spawn이 다시 만든다.</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Prewarm() => EnsureInstance();

    private void Awake()
    {
        mpb = new MaterialPropertyBlock();
        if (sharedMat == null)
        {
            if (sharedTex == null) sharedTex = BuildRayTexture(64);
            sharedMat = StoneShadow.CreateTransparentUnlit(sharedTex);
        }

        pool = new Ray[PoolSize];
        for (int i = 0; i < PoolSize; i++)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "CatchRay";
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);   // 판정 불필요 — 돌·손을 밀면 안 된다
            go.transform.SetParent(transform, false);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = sharedMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.SetActive(false);
            pool[i] = new Ray { Tr = go.transform, R = r };
        }
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void SpawnAt(Vector3 worldPos)
    {
        if (pool == null) return;
        Debug.Log($"[CatchFx] spawn pos=({worldPos.x:F2},{worldPos.y:F2})");

        float scale = GameManager.Instance != null && GameManager.Instance.CurrentStage == 5 ? Stage5Scale : 1f;
        float step = 360f / RaysPerCatch;
        float baseAng = (float)rng.NextDouble() * step;
        for (int k = 0; k < RaysPerCatch; k++)
        {
            float deg = baseAng + step * k + ((float)rng.NextDouble() * 2f - 1f) * AngleJitterDeg;
            float rad = deg * Mathf.Deg2Rad;
            int idx = AcquireSlot();
            ref Ray p = ref pool[idx];
            p.Active = true;
            p.T = 0f;
            p.Scale = scale;
            p.Origin = new Vector2(worldPos.x, worldPos.y);
            p.Dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            p.Serial = ++serial;
            p.Tr.localRotation = Quaternion.Euler(0f, 0f, deg);   // Z축만 — 긴 변이 퍼지는 방향을 향한다
            p.Tr.gameObject.SetActive(true);
            Apply(ref p, 0f);
        }
    }

    private int AcquireSlot()
    {
        int oldest = 0, oldestSerial = int.MaxValue;
        for (int i = 0; i < pool.Length; i++)
        {
            if (!pool[i].Active) return i;
            if (pool[i].Serial < oldestSerial) { oldestSerial = pool[i].Serial; oldest = i; }
        }
        return oldest;   // 다 찼으면 가장 오래된 것을 재사용
    }

    private void Update()
    {
        if (pool == null) return;
        float dt = Time.deltaTime;
        for (int i = 0; i < pool.Length; i++)
        {
            if (!pool[i].Active) continue;
            ref Ray p = ref pool[i];
            p.T += dt;
            float u = p.T / Duration;
            if (u >= 1f)
            {
                p.Active = false;
                p.Tr.gameObject.SetActive(false);
                continue;
            }
            Apply(ref p, u);
        }
    }

    private void Apply(ref Ray p, float u)
    {
        float e = 1f - (1f - u) * (1f - u);   // ease-out
        Vector2 pos = p.Origin + p.Dir * (Mathf.Lerp(RadiusStart, RadiusEnd, e) * p.Scale);
        p.Tr.position = new Vector3(pos.x, pos.y, RayZ);
        p.Tr.localScale = new Vector3(Mathf.Lerp(LengthStart, LengthEnd, e), Width, 1f) * p.Scale;

        // 앞 절반은 거의 그대로 보이고 끝에서 빠진다. (1-u)로 빼면 퍼지기도 전에 흐려졌다.
        var c = Color.white;
        c.a = 1f - u * u * u;
        mpb.SetColor("_BaseColor", c);
        mpb.SetColor("_Color", c);
        p.R.SetPropertyBlock(mpb);
    }

    /// <summary>흰 심지 → 주황 테두리 → 투명. 길쭉하게 늘려 빛살로 쓴다.</summary>
    private static Texture2D BuildRayTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        float c = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                Color col = Color.Lerp(CoreColor, RimColor, Mathf.InverseLerp(0.40f, 0.58f, d));
                col.a = 1f - Mathf.InverseLerp(0.82f, 1f, d);
                tex.SetPixel(x, y, col);
            }
        }
        tex.Apply();
        return tex;
    }
}

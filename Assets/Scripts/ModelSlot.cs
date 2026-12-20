using UnityEngine;

/// <summary>
/// 코드로 만든 기본 도형을 3D 모델로 바꿔 끼우는 자리 (2026-12-21).
/// Resources에 모델이 있으면 도형을 감추고 그 자리에 모델을 붙인다. 없으면 아무것도 하지 않는다.
///
/// **겉모습만 바꾼다.** 위치·회전·판정은 도형(root)이 그대로 갖고 있으므로 모델이 무엇이든 난이도는 같다.
/// </summary>
public static class ModelSlot
{
    /// <param name="root">기본 도형. 스케일이 축마다 달라도 된다.</param>
    /// <param name="resourcePath">Resources 경로(확장자 없이).</param>
    /// <param name="axis">길이를 맞출 축(0=X, 1=Y, 2=Z). 모델은 이 축이 길이 방향이어야 한다.</param>
    /// <param name="worldLength">그 축의 월드 길이. 모델은 비율을 지키며 이 길이에 맞춰진다.</param>
    public static bool TryAttach(GameObject root, string resourcePath, int axis, float worldLength)
    {
        var prefab = Resources.Load<GameObject>(resourcePath);
        if (prefab == null) return false;

        // root의 축별 스케일을 상쇄하는 받침. 이 아래는 균일 스케일이라 모델 안에 회전이 있어도 비틀리지 않는다.
        var holder = new GameObject("Model").transform;
        holder.SetParent(root.transform, false);
        Vector3 rs = root.transform.localScale;
        var inverse = new Vector3(1f / rs.x, 1f / rs.y, 1f / rs.z);
        holder.localScale = inverse;

        var model = Object.Instantiate(prefab, holder, false).transform;
        foreach (var col in model.GetComponentsInChildren<Collider>(true)) Object.Destroy(col); // 돌을 밀어내지 않게

        if (!TryGetBounds(holder, out Bounds b) || b.size[axis] < 0.0001f)
        {
            Debug.LogWarning($"[ModelSlot] Resources/{resourcePath}: 크기를 잴 수 없는 모델이라 기본 도형을 씁니다.");
            Object.Destroy(holder.gameObject);
            return false;
        }
        float k = worldLength / b.size[axis];
        holder.localScale = inverse * k;
        holder.localPosition = Vector3.Scale(-b.center * k, inverse); // 모델의 중심점이 어디든 도형 한가운데로

        var shape = root.GetComponent<Renderer>();
        if (shape != null) shape.enabled = false;
        return true;
    }

    /// <summary>holder 로컬 좌표로 잰 전체 크기. 월드 bounds는 회전하면 부풀어서 길이를 잘못 잰다.</summary>
    private static bool TryGetBounds(Transform holder, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (var r in holder.GetComponentsInChildren<Renderer>(true))
        {
            Matrix4x4 m = holder.worldToLocalMatrix * r.transform.localToWorldMatrix;
            Bounds lb = r.localBounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = lb.center + Vector3.Scale(lb.extents, new Vector3(
                    (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                else bounds.Encapsulate(p);
            }
        }
        return any;
    }
}

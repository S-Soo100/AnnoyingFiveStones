using UnityEngine;
using FiveStones.Core;

/// <summary>
/// 나이별 "보이는 것 + 노는 자리" 설정 — 디자이너가 인스펙터에서 고친다(계획서-나이별설정편집-2026-12-21).
/// 나이당 하나, <c>Assets/Resources/StageLooks/age{나이}.asset</c>. 규칙(기믹·돌 개수·멘트)은 <see cref="StageConfig"/>에 남는다.
/// </summary>
public class StageLook : ScriptableObject
{
    /// <summary>에셋이 없거나 노는 자리가 계산할 수 없는 값일 때 쓰는 10살 노는 자리.</summary>
    public static readonly BoardProfile DefaultBoard = new BoardProfile(-2.67f, -7.15f, 5.54f, 10.24f, 0.17f);

    [Header("그림")]
    public Texture2D Background, BoardLayer;
    public bool NoBoardLayer;                     // 놀이판 레이어를 일부러 비운 나이(35살)

    [Header("색")]
    public Color SkyBottom = new(0.53f, 0.81f, 0.98f), SkyTop = new(0.08f, 0.25f, 0.65f);
    public bool OverrideStoneColor;
    public Color StoneColor = new(0.95f, 0.85f, 0.2f);   // 켜는 순간 검은 돌이 되지 않게 기본 노랑(Stone.cs 팔레트 Yellow)

    [Header("노는 자리")]
    public BoardProfile Board = DefaultBoard;
    public EdgeKind FrontEdge, BackEdge, LeftEdge, RightEdge;   // 기본 Ledge

    public BoardEdges Edges => new BoardEdges(FrontEdge, BackEdge, LeftEdge, RightEdge);

    /// <summary>돌 색 덮어쓰기. 꺼져 있으면 null(머티리얼 기본색).</summary>
    public Color? StoneTint => OverrideStoneColor ? StoneColor : (Color?)null;

    /// <summary>Resources "StageLooks/age{age}". 없으면 오류 로그 후 기본값만 가진 임시 객체.</summary>
    public static StageLook Load(int age)
    {
        var look = Resources.Load<StageLook>($"StageLooks/age{age}");
        if (look != null) return look;

        Debug.LogError($"[StageLook] age{age} 에셋 없음 — Assets/Resources/StageLooks/age{age}.asset 확인. 기본값으로 계속");
        look = CreateInstance<StageLook>();
        look.name = $"age{age}(기본값)";
        look.hideFlags = HideFlags.DontSave;
        return look;
    }
}

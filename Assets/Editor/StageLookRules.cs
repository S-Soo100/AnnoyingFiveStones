using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using FiveStones.Core;

/// <summary>
/// 나이별 설정(<see cref="StageLook"/>) 검사 — 인스펙터·메뉴·빌드가 모두 <see cref="Check"/> 하나를 쓴다.
/// 오류 = 게임이 망가지므로 빌드를 멈춘다. 경고 = 난이도나 모양이 달라질 수 있으니 한 번 더 보라는 뜻.
/// 기준의 근거: 계획서-나이별설정편집-2026-12-21 Task 3.
/// </summary>
public static class StageLookRules
{
    private const string ArtFolder = "Assets/Resources/StageBackgrounds/";

    // 오류 한계
    private const float MinFrontY = -7.60f;     // 이보다 아래는 화면 밖
    private const float MaxHalf   = 10.5f;      // 이보다 넓으면 화면 옆으로 나간다
    private const float MinDepth  = 1f;         // BackgroundManager.UsableBoard와 같은 값

    // 경고 범위
    private const float MinBackY = -3.1f, MaxBackY = -2.5f;     // 뒷변 위가 받기 공간이다
    private const float MaxCenterX = 0.3f;
    private const float MinRatio = 0.50f, MaxRatio = 0.62f;     // 뒷변÷앞변 = 원근
    private const float MinArea = 65f, MaxArea = 86f;           // (뒷변 반폭+앞변 반폭)×깊이 = 넓이

    private const float Eps = 1e-4f;            // 한계에 딱 붙은 값(-7.6, 10.5)이 소수 오차로 걸리지 않게

    /// <summary>에셋 이름 "age25" → 25. 형식이 다르면 false.</summary>
    public static bool TryGetAge(StageLook look, out int age)
    {
        age = 0;
        var m = Regex.Match(look.name, @"^age(\d+)$");
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out age);
    }

    public static void Check(StageLook look, List<string> errors, List<string> warnings)
    {
        string who = Label(look);
        CheckImages(look, who, errors, warnings);
        CheckBoard(look, who, errors, warnings);
        CheckSharedBoardLayer(look, who, warnings);
    }

    /// <summary>1~10단 나이의 에셋을 모두 검사한다. 오류가 없으면 true.</summary>
    public static bool CheckAll(List<string> errors, List<string> warnings)
    {
        for (int n = 1; n <= StageConfig.TotalStages; n++)
        {
            int age = StageConfig.Get(n).Age;
            var look = LoadAsset(age);
            if (look == null) errors.Add($"{age}살 설정 파일이 없습니다 ({AssetPath(age)})");
            else Check(look, errors, warnings);
        }
        return errors.Count == 0;
    }

    [MenuItem("Tools/나이별 설정/전체 검사")]
    private static void CheckAllMenu()
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        CheckAll(errors, warnings);
        foreach (var e in errors) Debug.LogError($"[StageLookRules] {e}");
        foreach (var w in warnings) Debug.LogWarning($"[StageLookRules] {w}");
        Debug.Log($"[StageLookRules] 검사 {StageConfig.TotalStages}개: 오류 {errors.Count}, 경고 {warnings.Count}");
    }

    // ── 그림 ─────────────────────────────────────────────────────────────────

    private static void CheckImages(StageLook look, string who, List<string> errors, List<string> warnings)
    {
        if (look.Background == null)
            errors.Add($"{who}: 배경 그림이 비었습니다. 배경 칸에 그림을 끌어다 놓으세요.");
        else
            CheckImageFile(look.Background, who, "배경", warnings);

        if (look.BoardLayer != null)
            CheckImageFile(look.BoardLayer, who, "놀이판", warnings);
        else if (!look.NoBoardLayer)
            errors.Add($"{who}: 놀이판 그림이 비었습니다. 그림을 넣거나, 배경에 놀이판이 그려져 있으면 '놀이판 없음'을 켜세요.");
    }

    private static void CheckImageFile(Texture2D tex, string who, string what, List<string> warnings)
    {
        string path = AssetDatabase.GetAssetPath(tex);
        if (!path.StartsWith(ArtFolder, System.StringComparison.Ordinal))
        {
            // 이 폴더 밖이면 자동 가져오기 설정이 안 걸려 크기가 틀어진다 → 비율 경고보다 폴더 안내가 먼저다
            warnings.Add($"{who}: {what} 그림을 {ArtFolder} 폴더로 옮기세요. (지금: {path})");
            return;
        }

        // 가져온 뒤의 texture.width가 아니라 원본 크기로 본다(가져오기 설정이 크기를 바꿀 수 있다)
        if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) return;
        importer.GetSourceTextureWidthAndHeight(out int w, out int h);
        if (Mathf.Abs(w * 9f / 16f - h) > 1f)
            warnings.Add($"{who}: {what} 그림이 {w}×{h}라 16:9가 아닙니다. 게임에서 늘어나 보입니다. 1920×1080을 권합니다.");
        if (NeedsImportFix(tex))
            warnings.Add($"{who}: {what} 그림의 가져오기 설정이 달라 흐리거나 늘어나 보입니다. '그림 설정 맞추기'를 누르세요.");
    }

    /// <summary>폴더는 맞는데 가져오기 설정이 다른 그림인가. 다른 폴더에서 처음 들어온 뒤 옮겨 온 그림이 여기 걸린다 —
    /// <see cref="ArtImportRules"/>는 처음 들어올 때만 설정을 맞추기 때문이다.</summary>
    public static bool NeedsImportFix(Texture2D tex)
    {
        string path = AssetDatabase.GetAssetPath(tex);
        return path.StartsWith(ArtFolder, System.StringComparison.Ordinal)
            && AssetImporter.GetAtPath(path) is TextureImporter ti
            && (ti.npotScale != TextureImporterNPOTScale.None || ti.mipmapEnabled || ti.wrapMode != TextureWrapMode.Clamp);
    }

    /// <summary>처음 들어오는 그림과 같은 설정으로 맞추고 다시 가져온다(.meta가 바뀐다).</summary>
    public static void FixImport(Texture2D tex)
    {
        if (!(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) is TextureImporter ti)) return;
        ArtImportRules.Apply(ti);
        ti.SaveAndReimport();
    }

    // ── 노는 자리 ────────────────────────────────────────────────────────────
    // 정상 조건을 긍정형으로 적고 뒤집는다 → 숫자가 아닌 값(NaN)도 걸린다.

    private static void CheckBoard(StageLook look, string who, List<string> errors, List<string> warnings)
    {
        var b = look.Board;
        float depth = b.BackY - b.FrontY;

        if (!(b.FrontY >= MinFrontY - Eps))
            errors.Add($"{who}: 앞변이 너무 아래입니다({N(b.FrontY)}). 앞변 높이를 {N(MinFrontY)} 이상으로 올리세요.");
        if (!(b.BackHalf <= MaxHalf + Eps))
            errors.Add($"{who}: 뒷변이 너무 넓습니다({N(b.BackHalf)}). 뒷변 반폭을 {N(MaxHalf)} 이하로 줄이세요.");
        if (!(b.FrontHalf <= MaxHalf + Eps))
            errors.Add($"{who}: 앞변이 너무 넓습니다({N(b.FrontHalf)}). 앞변 반폭을 {N(MaxHalf)} 이하로 줄이세요.");

        bool depthOk = depth >= MinDepth;
        if (!depthOk)
            errors.Add($"{who}: 뒷변과 앞변이 너무 가깝습니다({N(depth)}). 뒷변 높이가 앞변 높이보다 {N(MinDepth)} 이상 커야 합니다.");
        bool backOk = b.BackHalf > 0f;
        if (!backOk)
            errors.Add($"{who}: 뒷변 반폭이 0 이하입니다({N(b.BackHalf)}). 0보다 크게 하세요.");
        bool orderOk = b.FrontHalf > b.BackHalf;
        if (!orderOk)
            errors.Add($"{who}: 앞변이 뒷변보다 넓어야 합니다(앞변 {N(b.FrontHalf)}, 뒷변 {N(b.BackHalf)}).");
        if (look.FrontEdge != EdgeKind.Ledge)
            errors.Add($"{who}: 앞변 종류가 '허공'이 아닙니다. 개발자에게 알려 주세요.");

        if (!(b.BackY >= MinBackY - Eps && b.BackY <= MaxBackY + Eps))
            warnings.Add($"{who}: 뒷변 높이({N(b.BackY)})가 {N(MinBackY)}~{N(MaxBackY)} 밖입니다. 돌을 받는 공간이 달라져 난이도가 바뀝니다.");
        if (!(Mathf.Abs(b.CenterX) <= MaxCenterX + Eps))
            warnings.Add($"{who}: 가운데 위치({N(b.CenterX)})가 ±{N(MaxCenterX)} 밖입니다. 노는 자리가 한쪽으로 치우칩니다.");

        if (!(depthOk && backOk && orderOk)) return;   // 모양부터 틀리면 비율·넓이는 뜻이 없다

        float ratio = b.BackHalf / b.FrontHalf;
        if (!(ratio >= MinRatio - Eps && ratio <= MaxRatio + Eps))
            warnings.Add($"{who}: 뒷변÷앞변 비율({N(ratio)})이 {N(MinRatio)}~{N(MaxRatio)} 밖입니다. 다른 나이와 원근이 많이 다릅니다.");
        float area = (b.BackHalf + b.FrontHalf) * depth;
        if (!(area >= MinArea - Eps && area <= MaxArea + Eps))
            warnings.Add($"{who}: 노는 자리 넓이({N(area)})가 {N(MinArea)}~{N(MaxArea)} 밖입니다. 다른 나이보다 너무 {(area < MinArea ? "좁습니다" : "넓습니다")}.");
    }

    private static void CheckSharedBoardLayer(StageLook look, string who, List<string> warnings)
    {
        if (look.BoardLayer == null) return;

        var different = new List<string>();
        for (int n = 1; n <= StageConfig.TotalStages; n++)
        {
            var other = LoadAsset(StageConfig.Get(n).Age);
            if (other == null || other == look || other.BoardLayer != look.BoardLayer) continue;
            if (!SameBoard(other.Board, look.Board)) different.Add(Label(other));
        }
        if (different.Count > 0)
            warnings.Add($"{who}: 같은 놀이판 그림을 쓰는 {string.Join("·", different)}과 노는 자리가 다릅니다. 같은 값으로 맞추세요.");
    }

    private static bool SameBoard(BoardProfile a, BoardProfile b) =>
        Near(a.BackY, b.BackY) && Near(a.FrontY, b.FrontY) &&
        Near(a.BackHalf, b.BackHalf) && Near(a.FrontHalf, b.FrontHalf) && Near(a.CenterX, b.CenterX);

    private static bool Near(float a, float b) => Mathf.Abs(a - b) <= Eps;

    // ── 도우미 ───────────────────────────────────────────────────────────────

    private static string AssetPath(int age) => $"Assets/Resources/StageLooks/age{age}.asset";
    private static StageLook LoadAsset(int age) => AssetDatabase.LoadAssetAtPath<StageLook>(AssetPath(age));
    private static string Label(StageLook look) => TryGetAge(look, out int age) ? $"{age}살" : look.name;
    private static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>빌드 전에 나이별 설정을 검사한다. 오류가 하나라도 있으면 빌드를 멈춘다.</summary>
public class StageLookBuildCheck : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        bool ok = StageLookRules.CheckAll(errors, warnings);
        foreach (var w in warnings) Debug.LogWarning($"[StageLookRules] {w}");
        if (!ok) throw new BuildFailedException("나이별 설정 오류로 빌드를 멈췄습니다.\n" + string.Join("\n", errors));
    }
}

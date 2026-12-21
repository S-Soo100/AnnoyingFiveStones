using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using FiveStones.Core;

/// <summary>
/// 나이별 설정(<see cref="StageLook"/>) 확인 메뉴 — 10개 에셋의 값을 글로 뽑아 전후를 diff로 비교한다.
/// 코드에서 에셋으로 옮기기 전 값은 Logs/stagelook-before.txt(2026-12-21, 같은 <see cref="Line"/> 형식)에 남아 있다.
/// </summary>
static class StageLookTools
{
    [MenuItem("Tools/나이별 설정/덤프: 에셋 값")]
    static void DumpAssets()
    {
        var sb = new StringBuilder();
        for (int n = 1; n <= StageConfig.TotalStages; n++)
        {
            int age = StageConfig.Get(n).Age;
            var look = StageLook.Load(age);
            sb.Append(Line(age, NameOrDash(look.Background), NameOrDash(look.BoardLayer),
                look.SkyBottom, look.SkyTop, look.StoneTint, look.Board, look.Edges)).Append('\n');
        }
        WriteDump("Logs/stagelook-after.txt", sb.ToString());
    }

    /// <summary>덤프 한 줄(탭 구분): 나이, 배경, 놀이판, SkyBottom, SkyTop, StoneTint,
    /// BackY, FrontY, BackHalf, FrontHalf, CenterX, Front, Back, Left, Right. 형식을 바꾸면 예전 덤프와 비교할 수 없다.</summary>
    static string Line(int age, string bgName, string boardName, Color skyBottom, Color skyTop, Color? stoneTint,
        BoardProfile b, BoardEdges e)
    {
        return string.Join("\t",
            age.ToString(CultureInfo.InvariantCulture),
            bgName, boardName,
            C(skyBottom), C(skyTop), stoneTint.HasValue ? C(stoneTint.Value) : "-",
            F(b.BackY), F(b.FrontY), F(b.BackHalf), F(b.FrontHalf), F(b.CenterX),
            e.Front.ToString(), e.Back.ToString(), e.Left.ToString(), e.Right.ToString());
    }

    static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);
    static string C(Color c) => $"{F(c.r)},{F(c.g)},{F(c.b)},{F(c.a)}";
    static string NameOrDash(Texture2D t) => t == null ? "-" : t.name;

    static void WriteDump(string relPath, string text)
    {
        string path = Path.GetFullPath(relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
        Debug.Log($"[StageLook] 덤프 → {path}");
    }
}

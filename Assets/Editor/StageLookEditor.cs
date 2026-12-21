using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using FiveStones.Core;

/// <summary>
/// 나이별 설정(<see cref="StageLook"/>) 인스펙터 — 디자이너가 코드 없이 그림·색·노는 자리를 고친다.
/// 값은 전부 SerializedProperty로 쓴다 → Undo와 "저장할 것 있음" 표시가 저절로 맞고, 열어 보기만 해서는 바뀌지 않는다.
/// </summary>
[CustomEditor(typeof(StageLook))]
public class StageLookEditor : Editor
{
    // 게임 월드 → 1920×1080 픽셀(왼쪽 위 원점). 카메라 가운데 y=-1.5, 세로 14 (계획서 Global Constraints)
    private const float ScreenW = 1920f, ScreenH = 1080f;
    private const float PxPerUnit = ScreenH / 14f;
    private const float ScreenTopY = 5.5f;

    private static readonly Color OutlineColor = new Color(0.1f, 0.45f, 1f);
    private static readonly Color EmptyColor = new Color(0.35f, 0.35f, 0.35f);

    private readonly List<string> errors = new List<string>();
    private readonly List<string> warnings = new List<string>();
    private readonly List<Texture2D> wrongImport = new List<Texture2D>();
    private readonly Vector3[] outline = new Vector3[5];

    private SerializedProperty background, boardLayer, noBoardLayer;
    private SerializedProperty skyBottom, skyTop, overrideStoneColor, stoneColor;
    private SerializedProperty backY, frontY, backHalf, frontHalf, centerX;

    private static GUIStyle cornerStyle, emptyStyle;

    private void OnEnable()
    {
        background = serializedObject.FindProperty(nameof(StageLook.Background));
        boardLayer = serializedObject.FindProperty(nameof(StageLook.BoardLayer));
        noBoardLayer = serializedObject.FindProperty(nameof(StageLook.NoBoardLayer));
        skyBottom = serializedObject.FindProperty(nameof(StageLook.SkyBottom));
        skyTop = serializedObject.FindProperty(nameof(StageLook.SkyTop));
        overrideStoneColor = serializedObject.FindProperty(nameof(StageLook.OverrideStoneColor));
        stoneColor = serializedObject.FindProperty(nameof(StageLook.StoneColor));

        var board = serializedObject.FindProperty(nameof(StageLook.Board));
        backY = board.FindPropertyRelative(nameof(BoardProfile.BackY));
        frontY = board.FindPropertyRelative(nameof(BoardProfile.FrontY));
        backHalf = board.FindPropertyRelative(nameof(BoardProfile.BackHalf));
        frontHalf = board.FindPropertyRelative(nameof(BoardProfile.FrontHalf));
        centerX = board.FindPropertyRelative(nameof(BoardProfile.CenterX));
    }

    public override void OnInspectorGUI()
    {
        var look = (StageLook)target;
        bool hasAge = StageLookRules.TryGetAge(look, out int age);

        serializedObject.Update();

        DrawCheckResult(look);
        DrawPreview(look);
        DrawImages();
        DrawColors(age);
        DrawBoard(look, age);

        serializedObject.ApplyModifiedProperties();

        DrawButtons(hasAge, age);
    }

    // ── 1. 검사 결과 ─────────────────────────────────────────────────────────

    private void DrawCheckResult(StageLook look)
    {
        // 글 개수가 Layout과 Repaint 사이에 달라지면 IMGUI가 예외를 낸다 → Layout에서만 다시 검사한다
        if (Event.current.type == EventType.Layout)
        {
            errors.Clear();
            warnings.Clear();
            StageLookRules.Check(look, errors, warnings);
            wrongImport.Clear();
            foreach (var tex in new[] { look.Background, look.BoardLayer })
                if (tex != null && StageLookRules.NeedsImportFix(tex)) wrongImport.Add(tex);
        }

        foreach (var e in errors) EditorGUILayout.HelpBox(e, MessageType.Error);
        foreach (var w in warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
        if (errors.Count == 0 && warnings.Count == 0)
            EditorGUILayout.HelpBox("이대로 괜찮습니다.", MessageType.Info);

        if (wrongImport.Count > 0 && GUILayout.Button("그림 설정 맞추기"))
        {
            foreach (var tex in wrongImport) StageLookRules.FixImport(tex);
            GUIUtility.ExitGUI();   // 다시 가져온 뒤라 이번 그리기는 버리고 처음부터 다시 검사한다
        }
    }

    // ── 2. 미리보기 ──────────────────────────────────────────────────────────

    private void DrawPreview(StageLook look)
    {
        Rect area = GUILayoutUtility.GetAspectRect(16f / 9f);
        if (Event.current.type != EventType.Repaint) return;
        EnsureStyles();

        GUI.BeginClip(area);   // 노는 자리가 화면 밖으로 나가도 다른 칸을 덮지 않게
        var full = new Rect(0f, 0f, area.width, area.height);

        // 게임과 같은 순서: 하늘 → 배경 → 놀이판(배경과 같은 자리)
        if (look.Background != null)
        {
            Color sky = Color.Lerp(look.SkyBottom, look.SkyTop, 0.5f);
            sky.a = 1f;
            EditorGUI.DrawRect(full, sky);
            GUI.DrawTexture(full, look.Background, ScaleMode.StretchToFill, true);
        }
        else
        {
            EditorGUI.DrawRect(full, EmptyColor);
            GUI.Label(full, "그림 없음", emptyStyle);
        }
        if (look.BoardLayer != null)
            GUI.DrawTexture(full, look.BoardLayer, ScaleMode.StretchToFill, true);

        var b = look.Board;
        Vector2 backL = ToPixel(b.CenterX - b.BackHalf, b.BackY);
        Vector2 backR = ToPixel(b.CenterX + b.BackHalf, b.BackY);
        Vector2 frontR = ToPixel(b.CenterX + b.FrontHalf, b.FrontY);
        Vector2 frontL = ToPixel(b.CenterX - b.FrontHalf, b.FrontY);

        float scale = area.width / ScreenW;
        outline[0] = backL * scale;
        outline[1] = backR * scale;
        outline[2] = frontR * scale;
        outline[3] = frontL * scale;
        outline[4] = outline[0];
        Color old = Handles.color;
        Handles.color = OutlineColor;
        Handles.DrawAAPolyLine(3f, outline);
        Handles.color = old;

        DrawCorner(backL, scale, full);
        DrawCorner(backR, scale, full);
        DrawCorner(frontR, scale, full);
        DrawCorner(frontL, scale, full);
        GUI.EndClip();
    }

    private static Vector2 ToPixel(float x, float y) =>
        new Vector2(ScreenW * 0.5f + x * PxPerUnit, (ScreenTopY - y) * PxPerUnit);

    /// <summary>꼭짓점 바로 위에 "(px, py)". 미리보기 밖으로 나가지 않게 당긴다.</summary>
    private static void DrawCorner(Vector2 px, float scale, Rect full)
    {
        var text = new GUIContent($"({Mathf.RoundToInt(px.x)}, {Mathf.RoundToInt(px.y)})");
        Vector2 size = cornerStyle.CalcSize(text);
        Vector2 p = px * scale;
        var r = new Rect(
            Mathf.Clamp(p.x - size.x * 0.5f, 0f, Mathf.Max(0f, full.width - size.x)),
            Mathf.Clamp(p.y - size.y - 3f, 0f, Mathf.Max(0f, full.height - size.y)),
            size.x, size.y);
        EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.6f));
        GUI.Label(r, text, cornerStyle);
    }

    private static void EnsureStyles()
    {
        if (cornerStyle != null) return;
        cornerStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
        cornerStyle.normal.textColor = Color.white;
        emptyStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter };
        emptyStyle.normal.textColor = Color.white;
    }

    // ── 3. 그림 ──────────────────────────────────────────────────────────────

    private void DrawImages()
    {
        Section("그림");
        EditorGUILayout.ObjectField(background, typeof(Texture2D), new GUIContent("배경"));
        EditorGUILayout.ObjectField(boardLayer, typeof(Texture2D), new GUIContent("놀이판"));
        ToggleRow(noBoardLayer, "놀이판 없음(배경에 놀이판이 그려져 있음)");
        if (noBoardLayer.boolValue && boardLayer.objectReferenceValue != null)
            Note("놀이판 칸에 그림이 있으면 그대로 보입니다. 없애려면 칸도 비우세요.");
    }

    // ── 4. 색 ────────────────────────────────────────────────────────────────

    private void DrawColors(int age)
    {
        Section("색");
        ColorRow(skyBottom, "하늘 아래");
        ColorRow(skyTop, "하늘 위");
        Note("배경 그림의 투명한 곳에만 보입니다.");

        ToggleRow(overrideStoneColor, "돌 색 바꾸기");
        if (overrideStoneColor.boolValue) ColorRow(stoneColor, "돌 색");
        if (age == 15 || age == 25 || age == 40 || age == 55)
            Note("1~4단은 기믹이 색을 정합니다. 5단에서만 보입니다.");
    }

    // ── 5. 노는 자리 ─────────────────────────────────────────────────────────

    private void DrawBoard(StageLook look, int age)
    {
        Section("노는 자리");
        // 범위는 검사 한계보다 넓다 — 넘겼을 때 빨간 글이 왜 뜨는지 볼 수 있게
        EditorGUILayout.Slider(backY, -4.5f, 0.5f, new GUIContent("뒷변 높이"));
        EditorGUILayout.Slider(frontY, -8.6f, -4f, new GUIContent("앞변 높이"));
        EditorGUILayout.Slider(backHalf, 3f, 11f, new GUIContent("뒷변 반폭"));
        EditorGUILayout.Slider(frontHalf, 3f, 11f, new GUIContent("앞변 반폭"));
        EditorGUILayout.Slider(centerX, -1f, 1f, new GUIContent("가운데 위치"));
        if (age == 55) Note("돌은 화면 가운데 x ±5.3 안에만 놓입니다.");

        EditorGUILayout.LabelField("변 너머",
            $"앞: {EdgeName(look.FrontEdge)} / 뒤: {EdgeName(look.BackEdge)} / 왼쪽: {EdgeName(look.LeftEdge)} / 오른쪽: {EdgeName(look.RightEdge)}");
        Note("변 너머를 바꾸려면 개발자에게 알려 주세요.");
        if (Application.isPlaying)
            Note("Play 중에 고친 값은 다음 단이 시작될 때부터 적용됩니다. Play를 꺼도 값이 남으니 시험한 값은 되돌리세요.");
    }

    private static string EdgeName(EdgeKind kind) => kind == EdgeKind.Ledge ? "허공" : "바닥";

    // ── 6. 버튼 ──────────────────────────────────────────────────────────────

    private void DrawButtons(bool hasAge, int age)
    {
        EditorGUILayout.Space();
        bool dirty = EditorUtility.IsDirty(target);
        // 줄 수가 바뀌지 않게 표시 칸은 늘 그린다
        EditorGUILayout.LabelField(dirty ? "저장 안 됨 — 저장해야 커밋에 들어갑니다" : " ", EditorStyles.boldLabel);

        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(!dirty))
                if (GUILayout.Button("저장", GUILayout.Height(28f)))
                    AssetDatabase.SaveAssetIfDirty(target);

            int loop = (age - 10) / 5 + 1;
            bool canStart = Application.isPlaying && hasAge && loop >= 1 && loop <= StageConfig.TotalStages;
            using (new EditorGUI.DisabledScope(!canStart))
                if (GUILayout.Button(new GUIContent("이 나이로 시작", "Play 중에만 켜집니다"), GUILayout.Height(28f)))
                {
                    string blocked = GameTestMenu.GoLoopBlockedBy();
                    if (blocked == null) GameTestMenu.GoLoop(loop);
                    else EditorUtility.DisplayDialog("지금은 시작할 수 없습니다", blocked, "확인");
                }
        }
    }

    // ── 도우미 ───────────────────────────────────────────────────────────────

    private static void Section(string title)
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
    }

    // PropertyField를 쓰면 StageLook의 [Header]가 칸마다 또 그려진다 → 직접 그리고, 바뀌었을 때만 쓴다
    private static void ColorRow(SerializedProperty p, string text)
    {
        Rect r = EditorGUILayout.GetControlRect();
        GUIContent label = EditorGUI.BeginProperty(r, new GUIContent(text), p);
        EditorGUI.BeginChangeCheck();
        Color value = EditorGUI.ColorField(r, label, p.colorValue);
        if (EditorGUI.EndChangeCheck()) p.colorValue = value;
        EditorGUI.EndProperty();
    }

    private static void ToggleRow(SerializedProperty p, string text)
    {
        Rect r = EditorGUILayout.GetControlRect();
        GUIContent label = EditorGUI.BeginProperty(r, new GUIContent(text), p);
        EditorGUI.BeginChangeCheck();
        bool value = EditorGUI.ToggleLeft(r, label, p.boolValue);
        if (EditorGUI.EndChangeCheck()) p.boolValue = value;
        EditorGUI.EndProperty();
    }

    private static void Note(string text) => EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);
}

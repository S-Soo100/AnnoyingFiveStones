using System.Collections;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 2026-12-21 김그린 피드백 1차(손 표시·받기 불꽃·쓸어담기 안내) 검증·촬영 메뉴. Play 중 실행.
/// 도우미는 <see cref="V1115VerifyMenu"/>의 것을 쓴다. 콘솔에 [V1221] PASS/FAIL, 그림은 Temp/V1221_*.png.
/// </summary>
public static class V1221VerifyMenu
{
    private static int pass, fail;
    private static GameManager GM => V1115VerifyMenu.GM;
    private static HandController Hand => V1115VerifyMenu.Hand;

    // 씬의 Hand에 옛 HandModelBuilder가 하나 저장돼 있고 HandController.Awake가 하나 더 붙인다 → 연결된 쪽을 고른다.
    private static HandModelBuilder Model => Hand.GetComponents<HandModelBuilder>().First(m => m.UsingModel);

    private static void Report(string name, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Debug.Log($"[V1221] {(ok ? "PASS" : "FAIL")} — {name} ({detail})");
    }

    [MenuItem("Tools/검증 1221/전체 (판정 + 촬영)")]
    public static void RunAll() => V1115VerifyMenu.Start(All());

    private static IEnumerator All()
    {
        pass = fail = 0;
        // 시작 멘트가 떠 있으면 닫는다(콜백이 StartStage(1)을 부르므로 끝날 때까지 기다린다)
        var ment = StoryMentUI.Instance;
        if (ment != null && ment.IsShowing)
        {
            ment.Hide();
            var w0 = V1115VerifyMenu.Wait(2f); while (w0.MoveNext()) yield return null;
        }
        int prevCapture = Time.captureFramerate;
        Time.captureFramerate = 60;   // 불꽃을 프레임 단위로 찍는다
        bool prevOverlay = BoardBoundsDebugDrawer.Enabled;
        BoardBoundsDebugDrawer.Enabled = false;
        var h = Hands(); while (h.MoveNext()) yield return null;
        for (int seed = 1; seed <= 2; seed++)
        {
            var c = Catch(seed); while (c.MoveNext()) yield return null;
        }
        var a = Ages(); while (a.MoveNext()) yield return null;
        Time.captureFramerate = prevCapture;
        BoardBoundsDebugDrawer.Enabled = prevOverlay;
        Debug.Log($"[V1221] SUMMARY pass={pass} fail={fail}");
    }

    private static string Folds(HandModelBuilder m)
        => string.Join(",", Enumerable.Range(0, HandRig.FingerCount).Select(i => m.Rig.GetFold(i).ToString("F2")));

    /// <summary>줍기 손 — 앞·뒤 돌 위에서 대기/누름. 판정 중심·반경이 자세와 무관한지도 본다.</summary>
    private static IEnumerator Hands()
    {
        var p = V1115VerifyMenu.Prep(1, 2); while (p.MoveNext()) yield return null;
        var model = Model;
        var w = V1115VerifyMenu.Wait(0.6f); while (w.MoveNext()) yield return null;

        Report("OS 커서 숨김(플레이 중)", !Cursor.visible, $"visible={Cursor.visible}");

        var solo = V1115VerifyMenu.SoloStones(V1115VerifyMenu.OnBoard()).OrderBy(s => s.transform.position.y).ToList();
        if (solo.Count < 2) { Report("준비: 단독 돌 2개", false, $"{solo.Count}"); yield break; }
        var cases = new (string tag, Stone st)[] { ("front", solo[0]), ("back", solo[solo.Count - 1]) };
        foreach (var c in cases)
        {
            V1115VerifyMenu.PlacePalm(c.st.transform.position);
            yield return null; yield return null;
            Vector3 d = Hand.DebugPalmCenter - Hand.transform.position;
            float off = new Vector2(d.x, d.y).magnitude;
            Report($"판정 중심 = 손 루트 {c.tag}", off < 0.02f, $"어긋남 {off:F3} 접힘 {Folds(model)}");
            // 눈에 보이는 손이 판정보다 얼마나 큰가 (화면상 손끝 거리 / 손바닥 반경)
            Debug.Log($"[V1221] REACH {c.tag} tip={model.CurrentScreenTipReach:F2} palm={model.PalmRadiusBase:F2} folds={Folds(model)}");
            V1115VerifyMenu.Shot($"V1221_ready_{c.tag}.png");
            yield return null; yield return null;
        }

        // 일시정지 버튼 호버 — 게임 손은 버튼 뒤라 OS 커서가 보여야 하고, 벗어나면 다시 숨고 자세도 돌아와야 한다.
        // 실제 포인터 이벤트 경로(HandCursorHoverTrigger)를 그대로 부른다.
        var trigger = GameObject.Find("PauseButton").GetComponent<HandCursorHoverTrigger>();
        trigger.OnPointerEnter(null);
        w = V1115VerifyMenu.Wait(0.3f); while (w.MoveNext()) yield return null;
        Report("호버 중 OS 커서 보임", Cursor.visible, $"visible={Cursor.visible} 접힘 {Folds(model)}");
        trigger.OnPointerExit(null);
        w = V1115VerifyMenu.Wait(0.3f); while (w.MoveNext()) yield return null;
        Report("호버 해제 후 복귀", !Cursor.visible && Mathf.Abs(model.Rig.GetFold(HandRig.Index) - 0.55f) < 0.01f, $"visible={Cursor.visible} 접힘 {Folds(model)}");

        // 호버 → 일시정지 → 닫기: UI 손이 켜진 뒤 Exit가 와도 게임 손이 가리키는 채 남지 않는다
        trigger.OnPointerEnter(null);
        yield return null;
        PauseMenuUI.Instance.Toggle();
        trigger.OnPointerExit(null);
        yield return null;
        Report("일시정지 중 OS 커서 숨김(UI 손)", !Cursor.visible, $"visible={Cursor.visible}");
        PauseMenuUI.Instance.Toggle();
        w = V1115VerifyMenu.Wait(0.4f); while (w.MoveNext()) yield return null;
        Report("일시정지 닫은 뒤", !Cursor.visible && !Hand.IsPointing && Mathf.Abs(model.Rig.GetFold(HandRig.Index) - 0.55f) < 0.01f,
               $"visible={Cursor.visible} pointing={Hand.IsPointing} 접힘 {Folds(model)}");

        // 빈 곳 위 대기 손 — 판정 테두리가 보이는지
        V1115VerifyMenu.PlacePalm(BoardSpace.ToScreen(new Vector2(0f, 1f), 0f));
        yield return null; yield return null;
        V1115VerifyMenu.Shot("V1221_empty.png");
        yield return null; yield return null;

        // 누른 순간 (빈 하늘 쪽이 아니라 보드 위 빈 곳)
        V1115VerifyMenu.PlacePalm(BoardSpace.ToScreen(new Vector2(6.5f, 3.5f), 0f));
        yield return null;
        Hand.DebugPress();
        w = V1115VerifyMenu.Wait(0.2f); while (w.MoveNext()) yield return null;
        Debug.Log($"[V1221] PRESSED folds={Folds(model)}");
        V1115VerifyMenu.Shot("V1221_pressed.png");
        yield return null; yield return null;
        Hand.DebugRelease();
        w = V1115VerifyMenu.Wait(0.2f); while (w.MoveNext()) yield return null;
        Debug.Log($"[V1221] RELEASED folds={Folds(model)}");
    }

    /// <summary>1단 받기 1회 — 받은 직후 프레임 1·3·6·10·14를 찍는다.</summary>
    private static IEnumerator Catch(int seed)
    {
        var p = V1115VerifyMenu.Prep(1, 1); while (p.MoveNext()) yield return null;
        Random.InitState(1000 + seed);
        var model = Model;
        var th = V1115VerifyMenu.ThrowFromPick(); while (th.MoveNext()) yield return null;
        if (GM.CurrentPhase != GameManager.GamePhase.PickStones) { Report("받기 준비", false, $"{GM.CurrentPhase}"); yield break; }
        var stone = Hand.ThrowStone;
        var solo = V1115VerifyMenu.SoloStones(V1115VerifyMenu.OnBoard());
        V1115VerifyMenu.PlacePalm(solo[0].transform.position); yield return null;
        if (seed == 1) V1115VerifyMenu.Shot("V1221_guide.png");
        Hand.DebugPress(); yield return null; yield return null;
        Hand.DebugRelease(); yield return null;

        float skyY = BoardBounds.SkyFloorY + 2f;
        float t0 = Time.time;
        while (stone.CurrentState != Stone.State.Caught && GM.CurrentPhase == GameManager.GamePhase.PickStones && Time.time - t0 < 6f)
        {
            V1115VerifyMenu.PlacePalm(new Vector3(stone.transform.position.x, skyY, 0f));
            if (Hand.IsCatchMode && Enumerable.Range(0, 5).Any(i => model.Rig.GetFold(i) > 0.01f))
                Report("받기 손은 편 손", false, Folds(model));
            yield return null;
        }
        Report($"받기 성공 seed={seed}", stone.CurrentState == Stone.State.Caught, $"{stone.CurrentState} phase={GM.CurrentPhase}");
        int[] shots = { 1, 3, 6, 10, 14 };
        for (int f = 1; f <= 30; f++)
        {
            if (shots.Contains(f)) V1115VerifyMenu.Shot($"V1221_catch{seed}_f{f:00}.png");
            yield return null;
        }
        int left = GameObject.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Count(t => t.name == "CatchRay");
        Report("불꽃 정리", left == 0, $"남은 빛살 {left}");
    }

    /// <summary>바닥 색이 다른 나이에서 대기 손·테두리·불꽃이 읽히는지 한 장씩.</summary>
    private static IEnumerator Ages()
    {
        foreach (int loop in new[] { 4, 6, 9, 10 })   // 25 · 35 · 50 · 55살
        {
            var p = V1115VerifyMenu.Prep(loop, 1); while (p.MoveNext()) yield return null;
            V1115VerifyMenu.PlacePalm(BoardSpace.ToScreen(new Vector2(0f, 1f), 0f));
            var w = V1115VerifyMenu.Wait(0.3f); while (w.MoveNext()) yield return null;
            CatchFx.Spawn(new Vector3(3f, 1.5f, 0f));
            yield return null; yield return null; yield return null;
            V1115VerifyMenu.Shot($"V1221_age{5 + loop * 5}.png");
            Debug.Log($"[V1221] AGE {5 + loop * 5} phase={GM.CurrentPhase}");
            yield return null; yield return null;
        }
    }
}

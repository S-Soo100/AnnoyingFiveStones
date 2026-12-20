using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 디자이너가 그림 파일만 넣으면 UI가 바뀌는 자리 (2026-12-21).
/// <c>Assets/Resources/UI/</c>에 정해진 이름의 PNG가 있으면 그것을 쓰고, 없으면 호출부가 원래 하던 대로 코드로 그린다.
///
/// 크기 약속: PNG는 **시안(1920×1080)의 2배**로 그린다. 화면에는 PNG 픽셀 ÷ 2 크기로 나온다.
/// 그래서 "현재 단만 더 크게" 같은 것도 코드 수정 없이 그림 크기로 정할 수 있다.
/// </summary>
public static class UIArt
{
    public const string Folder = "UI/";
    private const float PixelsPerDesignPx = 2f;

    private static readonly Dictionary<string, Sprite> cache = new();

    /// <summary>그림이 있으면 스프라이트, 없으면 null.</summary>
    public static Sprite Load(string name)
    {
        if (cache.TryGetValue(name, out var cached) && cached != null) return cached;
        var tex = Resources.Load<Texture2D>(Folder + name);
        if (tex == null) return null;
        var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        cache[name] = sprite;
        return sprite;
    }

    /// <summary>GameUI 캔버스에서 이 그림이 차지할 크기.</summary>
    public static Vector2 GameSize(Sprite sprite) => new Vector2(
        UISkin.GamePx(sprite.rect.width / PixelsPerDesignPx),
        UISkin.GamePx(sprite.rect.height / PixelsPerDesignPx));
}

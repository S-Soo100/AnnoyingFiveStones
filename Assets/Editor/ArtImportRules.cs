using UnityEditor;
using UnityEngine;

/// <summary>
/// 전체 화면 그림의 가져오기 설정을 자동으로 맞춘다 (2026-12-21, 디자이너 협업 준비).
///
/// 왜: Unity 기본값은 크기를 2의 제곱수로 강제한다(NPOT = ToNearest). 1600×900 그림이 2048×1024로
/// **늘어나 저장**돼 흐려졌고, 텍스처 비율로 폭을 계산하는 주마등 카드는 16:9가 아니라 2:1로 찌그러졌다.
///
/// 규칙은 **처음 들어오는 파일에만** 건다. 이미 .meta가 있는 그림은 건드리지 않는다 —
/// Inspector에서 일부러 바꾼 값을 다음 임포트 때 조용히 되돌리면 안 된다.
/// </summary>
public class ArtImportRules : AssetPostprocessor
{
    private static readonly string[] Folders =
    {
        "Assets/Resources/StageBackgrounds/",
        "Assets/Resources/Endings/",
        "Assets/Resources/Columbarium/",
    };

    private const string UIFolder = "Assets/Resources/UI/";   // UIArt가 읽는 작은 그림
    private const string StageArtFolder = "Assets/Resources/StageBackgrounds/Life/v2/";

    private void OnPreprocessTexture()
    {
        if (!assetImporter.importSettingsMissing) return;
        if (assetPath.StartsWith(UIFolder)) ApplyUI((TextureImporter)assetImporter);
        else if (System.Array.Exists(Folders, f => assetPath.StartsWith(f))) Apply((TextureImporter)assetImporter);
    }

    public static void Apply(TextureImporter ti)
    {
        ti.npotScale = TextureImporterNPOTScale.None;                     // 원본 픽셀 그대로
        ti.mipmapEnabled = false;                                         // 켜면 2의 제곱수가 아닌 그림은 압축이 풀린다(용량 4배)
        ti.wrapMode = TextureWrapMode.Clamp;                              // 가장자리에 반대편 색이 번지지 않게
        ti.textureCompression = TextureImporterCompression.CompressedHQ;  // 같은 용량에 화질이 더 좋은 방식
        ti.maxTextureSize = 2048;
    }

    /// <summary>UI 그림은 화면의 2배로 받아 줄여 그린다. 줄일 때 거칠어지지 않게 밉맵을 켜고, 작으니 압축하지 않는다.</summary>
    private static void ApplyUI(TextureImporter ti)
    {
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.mipmapEnabled = true;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.alphaIsTransparency = true;                                    // 투명한 가장자리에 검은 테가 생기지 않게
        ti.textureCompression = TextureImporterCompression.Uncompressed;
    }

    /// <summary>나이별 배경·놀이판은 화면에 꽉 채워 그린다. 비율이 다르면 찌그러지니 바로 알려 준다.</summary>
    private void OnPostprocessTexture(Texture2D texture)
    {
        if (!assetPath.StartsWith(StageArtFolder)) return;
        ((TextureImporter)assetImporter).GetSourceTextureWidthAndHeight(out int w, out int h);
        if (w * 9 != h * 16)
            Debug.LogWarning($"[그림 확인] {assetPath}: {w}×{h}는 16:9가 아닙니다. 게임에서 늘어나 보입니다. 1920×1080을 권합니다.");
        else if (w % 4 != 0 || h % 4 != 0)
            Debug.LogWarning($"[그림 확인] {assetPath}: {w}×{h}는 4의 배수가 아니라 압축되지 않습니다(용량 4배). 1920×1080을 권합니다.");
    }
}

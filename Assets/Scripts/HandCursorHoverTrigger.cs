using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// UI 버튼에 붙이는 컴포넌트. 호버 시 손 포즈를 변경.
/// HandCursorUI(타이틀/묘지)가 활성이면 UI 손에, 비활성이면 3D HandController에 전달.
/// </summary>
public class HandCursorHoverTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private HandPose hoverPose = HandPose.PointIndex;

    public HandPose HoverPose
    {
        get => hoverPose;
        set => hoverPose = value;
    }

    private bool hovered;

    public void OnPointerEnter(PointerEventData eventData)
    {
        hovered = true;
        ApplyPose(hoverPose);
    }

    public void OnPointerExit(PointerEventData eventData) => EndHover();

    /// <summary>호버 중에 버튼이 꺼지면 Exit가 오지 않는다 → 여기서 푼다.</summary>
    private void OnDisable()
    {
        if (hovered) EndHover();
    }

    private void EndHover()
    {
        hovered = false;
        ApplyPose(HandPose.Open);
        // 일시정지 버튼을 누르면 UI 손이 켜진 뒤에 Exit가 온다 → 게임 손이 가리키는 자세로 남는다. 게임 손도 함께 푼다.
        var gameHand = FindFirstObjectByType<HandController>();
        if (gameHand != null) gameHand.SetHandPose(HandPose.Open);
    }

    private void ApplyPose(HandPose pose)
    {
        // UI 손 커서가 활성이면 그쪽에 전달
        if (HandCursorUI.Instance != null && HandCursorUI.Instance.gameObject.activeInHierarchy
            && HandCursorUI.Instance.IsActive)
        {
            HandCursorUI.Instance.SetPose(pose);
        }
        else
        {
            // 게임 중: 3D HandController에 전달 (포즈만, 불투명도는 SetCatchMode가 관리)
            var hand = FindFirstObjectByType<HandController>();
            if (hand != null)
                hand.SetHandPose(pose);
        }
    }
}


using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.Events;

public class AgentVisionFullscreen : MonoBehaviour
{
    [Header("UI References")]
    public RawImage agentVisionPreview;
    public RectTransform agentChatPanel;

    [Header("Preview Settings")]
    public Vector2 previewSize = new Vector2(500f, 338f);
    public Vector2 previewOffset = new Vector2(-20f, -20f);

    [Header("Fullscreen Settings")]
    public KeyCode toggleKey = KeyCode.Space;

    [Tooltip("Keep original aspect ratio in fullscreen mode")]
    public bool preserveAspectRatio = false;

    [Header("Fullscreen Events")]
    [SerializeField] private UnityEvent onEnterFullscreen = new UnityEvent();
    [SerializeField] private UnityEvent onExitFullscreen = new UnityEvent();

    [Header("Chat Input")]
    public TMP_InputField questionInput;

    private RectTransform previewRect;
    private bool isFullscreen = false;

    // 다른 스크립트에서 전체 화면 상태 확인
    public bool IsFullscreen => isFullscreen;

    private void Start()
    {
        if (agentVisionPreview == null)
        {
            Debug.LogError(
                "AgentVisionFullscreen: AgentVisionPreview is not assigned."
            );

            enabled = false;
            return;
        }

        previewRect = agentVisionPreview.rectTransform;

        isFullscreen = false;
        ApplyPreviewLayout();
    }

    private void Update()
    {
        // Space 입력 확인
        if (!Input.GetKeyDown(toggleKey))
            return;

        // 채팅 입력 중에는 화면 전환 금지
        if (questionInput != null && questionInput.isFocused)
            return;

        if (EventSystem.current != null)
        {
            GameObject selected =
                EventSystem.current.currentSelectedGameObject;

            if (selected != null &&
                selected.GetComponentInParent<TMP_InputField>() != null)
            {
                return;
            }
        }

        ToggleFullscreen();
    }

    public void ToggleFullscreen()
    {
        if (previewRect == null)
            return;

        // 전체 화면 상태 전환
        isFullscreen = !isFullscreen;

        if (isFullscreen)
        {
            ApplyFullscreenLayout();
        }
        else
        {
            ApplyPreviewLayout();
        }

        // 채팅창을 항상 앞에 표시
        if (agentChatPanel != null)
            agentChatPanel.SetAsLastSibling();

        if (isFullscreen)
            onEnterFullscreen.Invoke();
        else
            onExitFullscreen.Invoke();

        Debug.Log(
            "Agent Vision Fullscreen: " + isFullscreen
        );
    }

    private void ApplyPreviewLayout()
    {
        // 우측 상단 미리보기
        previewRect.anchorMin = new Vector2(1f, 1f);
        previewRect.anchorMax = new Vector2(1f, 1f);
        previewRect.pivot = new Vector2(1f, 1f);

        previewRect.anchoredPosition = previewOffset;
        previewRect.sizeDelta = previewSize;
    }

    private void ApplyFullscreenLayout()
    {
        // Canvas 전체 영역으로 확장
        previewRect.anchorMin = Vector2.zero;
        previewRect.anchorMax = Vector2.one;
        previewRect.pivot = new Vector2(0.5f, 0.5f);

        previewRect.anchoredPosition = Vector2.zero;
        previewRect.sizeDelta = Vector2.zero;
    }
}


using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

public class ChatInputController : MonoBehaviour
{
    [Header("References")]
    public TMP_InputField questionInput;
    public AgentVisionChat agentVisionChat;

    [Tooltip("User에 있는 FirstPersonController")]
    public MonoBehaviour firstPersonController;

    [Tooltip("오브젝트 배치 스크립트")]
    public MonoBehaviour objectPlacement;

    [Header("Settings")]
    public KeyCode chatKey = KeyCode.Return;
    public KeyCode cancelKey = KeyCode.Escape;

    private bool isChatMode = false;
    private bool previousControllerEnabled;
    private bool previousPlacementEnabled;

    private void Start()
    {
        // 게임 시작 시 마우스 잠금
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        if (questionInput != null)
        {
            // Enter로 질문 전송
            questionInput.lineType =
                TMP_InputField.LineType.MultiLineSubmit;
        }
    }

    private void Update()
    {
        if (!isChatMode)
        {
            if (Input.GetKeyDown(chatKey))
            {
                EnterChatMode();
            }
        }
        else
        {
            if (Input.GetKeyDown(cancelKey))
            {
                ExitChatMode();
            }
            else if (Input.GetKeyDown(chatKey))
            {
                SubmitAndExit();
            }
        }
    }

    private void EnterChatMode()
    {
        isChatMode = true;

        // 사용자 조작 일시 정지
        if (firstPersonController != null)
        {
            previousControllerEnabled =
                firstPersonController.enabled;

            firstPersonController.enabled = false;
        }

        // 채팅 중 오브젝트 배치 방지
        if (objectPlacement != null)
        {
            previousPlacementEnabled =
                objectPlacement.enabled;

            objectPlacement.enabled = false;
        }

        // 마우스 잠금 해제
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        // 입력창 선택
        if (questionInput != null)
        {
            questionInput.ActivateInputField();

            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(
                    questionInput.gameObject
                );
            }
        }
    }

    private void SubmitAndExit()
    {
        if (questionInput != null &&
            !string.IsNullOrWhiteSpace(questionInput.text))
        {
            agentVisionChat?.SendQuestion();
        }

        ExitChatMode();
    }

    private void ExitChatMode()
    {
        isChatMode = false;

        // 입력창 포커스 해제
        if (questionInput != null)
            questionInput.DeactivateInputField();

        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);

        // 기존 컴포넌트 상태 복원
        if (firstPersonController != null)
            firstPersonController.enabled =
                previousControllerEnabled;

        if (objectPlacement != null)
            objectPlacement.enabled =
                previousPlacementEnabled;

        // 다시 마우스 잠금
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }
}

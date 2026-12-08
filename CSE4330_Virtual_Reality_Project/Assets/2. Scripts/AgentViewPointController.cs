
using UnityEngine;

public class AgentViewPointController : MonoBehaviour
{
    [Header("References")]
    public Transform agentViewPoint;
    public AgentVisionFullscreen fullscreenController;
    public MonoBehaviour firstPersonController;

    [Header("Movement")]
    [Min(0f)]
    public float moveSpeed = 0.3f;

    [Header("Movement Limits")]
    public float maxHorizontalOffset = 0.5f;
    public float maxVerticalOffset = 0.3f;

    [Header("Options")]
    public bool resetPositionOnExit = false;
    public bool disablePlayerMovement = true;

    private Vector3 initialLocalPosition;
    private bool wasFullscreen = false;
    private bool previousControllerEnabled = false;

    private void Start()
    {
        if (agentViewPoint != null)
        {
            initialLocalPosition =
                agentViewPoint.localPosition;
        }
    }

    private void Update()
    {
        if (agentViewPoint == null ||
            fullscreenController == null)
            return;

        bool isFullscreen =
            fullscreenController.IsFullscreen;

        // 전체 화면 상태가 변경된 경우
        if (isFullscreen != wasFullscreen)
        {
            if (isFullscreen)
            {
                EnterAgentControl();
            }
            else
            {
                ExitAgentControl();
            }

            wasFullscreen = isFullscreen;
        }

        // 전체 화면이 아닐 때는 움직이지 않음
        if (!isFullscreen)
            return;

        // WASD 입력
        float horizontal = 0f;
        float vertical = 0f;

        if (Input.GetKey(KeyCode.A))
            horizontal -= 1f;

        if (Input.GetKey(KeyCode.D))
            horizontal += 1f;

        if (Input.GetKey(KeyCode.W))
            vertical += 1f;

        if (Input.GetKey(KeyCode.S))
            vertical -= 1f;

        Vector2 input =
            new Vector2(horizontal, vertical);

        // 대각선 이동 속도 보정
        input = Vector2.ClampMagnitude(input, 1f);

        Vector3 movement = new Vector3(
            input.x,
            input.y,
            0f
        );

        Vector3 nextPosition =
            agentViewPoint.localPosition +
            movement * moveSpeed * Time.deltaTime;

        // 처음 위치를 기준으로 이동 범위 제한
        nextPosition.x = Mathf.Clamp(
            nextPosition.x,
            initialLocalPosition.x - maxHorizontalOffset,
            initialLocalPosition.x + maxHorizontalOffset
        );

        nextPosition.y = Mathf.Clamp(
            nextPosition.y,
            initialLocalPosition.y - maxVerticalOffset,
            initialLocalPosition.y + maxVerticalOffset
        );

        // 앞뒤 위치는 변경하지 않음
        nextPosition.z = initialLocalPosition.z;

        agentViewPoint.localPosition = nextPosition;
    }

    private void EnterAgentControl()
    {
        // 유저 이동을 잠시 중지
        if (disablePlayerMovement &&
            firstPersonController != null)
        {
            previousControllerEnabled =
                firstPersonController.enabled;

            firstPersonController.enabled = false;
        }
    }

    private void ExitAgentControl()
    {
        // 유저 이동 복구
        if (disablePlayerMovement &&
            firstPersonController != null)
        {
            firstPersonController.enabled =
                previousControllerEnabled;
        }

        // 선택적으로 시점 초기화
        if (resetPositionOnExit &&
            agentViewPoint != null)
        {
            agentViewPoint.localPosition =
                initialLocalPosition;
        }
    }

    private void OnDisable()
    {
        if (wasFullscreen)
        {
            ExitAgentControl();
            wasFullscreen = false;
        }
    }
}

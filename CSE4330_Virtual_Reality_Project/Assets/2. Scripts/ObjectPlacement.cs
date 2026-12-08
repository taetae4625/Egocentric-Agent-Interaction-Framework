
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

public class ObjectPlacement : MonoBehaviour
{
    [Header("References")]
    public Camera playerCamera;

    [Header("Placement Objects")]
    public GameObject prefab1;
    public GameObject prefab2;
    public GameObject prefab3;

    [Header("Object Names")]
    public string objectName1 = "Object 1";
    public string objectName2 = "Object 2";
    public string objectName3 = "Object 3";

    [Header("Object Selection")]
    [Range(1, 3)]
    public int defaultObject = 1;

    [Header("UI")]
    public TMP_Text objectInfoText;

    [Header("Placement Distance")]
    [Min(0f)]
    public float minPlacementDistance = 1.0f;

    [Min(0.1f)]
    public float maxPlacementDistance = 10f;

    [Header("Placement Settings")]
    public LayerMask placementLayers = ~0;
    public float surfaceOffset = 0.005f;
    public bool alignToSurface = false;

    [Header("Input")]
    public KeyCode placementKey = KeyCode.Mouse0;

    [Header("Debug")]
    public bool showDebugRay = true;

    // 현재 선택된 오브젝트 (0, 1, 2)
    private int selectedObjectIndex = 0;

    // 첫 클릭 및 커서 잠금 상태 관리
    private bool ignoreFirstClick = true;
    private bool wasCursorLocked = false;
    private bool isReadyToPlace = false;

    private void Start()
    {
        selectedObjectIndex =
            Mathf.Clamp(defaultObject - 1, 0, 2);

        ignoreFirstClick = true;
        wasCursorLocked = false;
        isReadyToPlace = false;

        UpdateObjectUI();
    }

    private void Update()
    {
        // -----------------------------------------
        // 1. 채팅 입력 중에는 입력 차단
        // -----------------------------------------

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

        // -----------------------------------------
        // 2. 커서 잠금 상태 확인
        // -----------------------------------------

        bool isLocked =
            Cursor.lockState == CursorLockMode.Locked;

        if (!isLocked)
        {
            wasCursorLocked = false;
            isReadyToPlace = false;
            return;
        }

        // -----------------------------------------
        // 3. 숫자키 1, 2, 3으로 오브젝트 선택
        // -----------------------------------------

        if (Input.GetKeyDown(KeyCode.Alpha1) ||
            Input.GetKeyDown(KeyCode.Keypad1))
        {
            SelectObject(0);
        }

        if (Input.GetKeyDown(KeyCode.Alpha2) ||
            Input.GetKeyDown(KeyCode.Keypad2))
        {
            SelectObject(1);
        }

        if (Input.GetKeyDown(KeyCode.Alpha3) ||
            Input.GetKeyDown(KeyCode.Keypad3))
        {
            SelectObject(2);
        }

        // -----------------------------------------
        // 4. 배치할 프리팹 확인
        // -----------------------------------------

        if (playerCamera == null)
            return;

        GameObject currentPrefab = GetSelectedPrefab();

        if (currentPrefab == null)
            return;

        // -----------------------------------------
        // 5. 첫 클릭 방지
        // -----------------------------------------

        // 커서가 새롭게 잠긴 프레임 무시
        if (!wasCursorLocked)
        {
            wasCursorLocked = true;
            isReadyToPlace = false;
            return;
        }

        // 마우스 버튼을 놓은 다음부터 배치 허용
        if (!isReadyToPlace)
        {
            if (!Input.GetMouseButton(0))
                isReadyToPlace = true;

            return;
        }

        // UI 위에서 클릭한 경우 배치하지 않음
        if (EventSystem.current != null &&
            EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        // 배치 키 확인
        if (!Input.GetKeyDown(placementKey))
            return;

        // 게임 시작 후 첫 배치 클릭 무시
        if (ignoreFirstClick)
        {
            ignoreFirstClick = false;

            Debug.Log(
                "First placement click ignored."
            );

            return;
        }

        // -----------------------------------------
        // 6. 카메라 중앙에서 Ray 생성
        // -----------------------------------------

        Ray ray = playerCamera.ViewportPointToRay(
            new Vector3(0.5f, 0.5f, 0f)
        );

        // -----------------------------------------
        // 7. 최소 / 최대 배치 거리 설정
        // -----------------------------------------

        float minDistance =
            Mathf.Max(0f, minPlacementDistance);

        float maxDistance =
            Mathf.Max(minDistance, maxPlacementDistance);

        // 최소 거리 이전의 충돌은 무시
        Vector3 rayOrigin =
            ray.origin + ray.direction * minDistance;

        Ray placementRay = new Ray(
            rayOrigin,
            ray.direction
        );

        // 실제 탐색 거리
        float rayDistance =
            maxDistance - minDistance;

        if (showDebugRay)
        {
            Debug.DrawRay(
                placementRay.origin,
                placementRay.direction * rayDistance,
                Color.green,
                1f
            );
        }

        // -----------------------------------------
        // 8. Raycast 충돌 검사
        // -----------------------------------------

        if (rayDistance <= 0f)
            return;

        if (Physics.Raycast(
            placementRay,
            out RaycastHit hit,
            rayDistance,
            placementLayers,
            QueryTriggerInteraction.Ignore))
        {
            PlaceObject(hit, currentPrefab);
        }
    }

    // -----------------------------------------
    // 오브젝트 선택
    // -----------------------------------------

    private void SelectObject(int index)
    {
        selectedObjectIndex =
            Mathf.Clamp(index, 0, 2);

        UpdateObjectUI();

        Debug.Log(
            "Selected object: " +
            GetSelectedObjectName()
        );
    }

    // -----------------------------------------
    // 현재 선택된 프리팹 반환
    // -----------------------------------------

    private GameObject GetSelectedPrefab()
    {
        switch (selectedObjectIndex)
        {
            case 0:
                return prefab1;

            case 1:
                return prefab2;

            case 2:
                return prefab3;

            default:
                return null;
        }
    }

    // -----------------------------------------
    // 현재 선택된 오브젝트 이름 반환
    // -----------------------------------------

    private string GetSelectedObjectName()
    {
        switch (selectedObjectIndex)
        {
            case 0:
                return objectName1;

            case 1:
                return objectName2;

            case 2:
                return objectName3;

            default:
                return "None";
        }
    }

    // -----------------------------------------
    // 화면 좌측 상단 UI 갱신
    // -----------------------------------------

    private void UpdateObjectUI()
    {
        if (objectInfoText == null)
            return;

        string currentName =
            GetSelectedPrefab() != null
                ? GetSelectedObjectName()
                : "None";

        objectInfoText.text =
            "Current Object: " + currentName + "\n"
            ;
    }

    // -----------------------------------------
    // 오브젝트 생성 및 표면 높이 보정
    // -----------------------------------------

    private void PlaceObject(
        RaycastHit hit,
        GameObject selectedPrefab)
    {
        Transform cameraTransform = playerCamera.transform;
        Vector3 facing = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up);
        if (facing.sqrMagnitude < 0.000001f)
            facing = Vector3.Cross(cameraTransform.right, Vector3.up);

        float yaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
        Vector3 prefabAngles = selectedPrefab.transform.eulerAngles;
        Quaternion spawnRotation = Quaternion.Euler(prefabAngles.x, yaw, prefabAngles.z);

        // 표면의 방향에 따라 회전
        if (alignToSurface)
        {
            spawnRotation =
                Quaternion.FromToRotation(
                    Vector3.up,
                    hit.normal
                ) * spawnRotation;
        }

        // 오브젝트 생성
        GameObject spawnedObject = Instantiate(
            selectedPrefab,
            hit.point,
            spawnRotation
        );

        // 자식 포함 Collider 검색
        Collider[] colliders =
            spawnedObject.GetComponentsInChildren<Collider>();

        if (colliders.Length == 0)
        {
            Debug.LogWarning(
                "No collider found on placed object."
            );

            return;
        }

        // Collider 전체 Bounds 계산
        Bounds bounds = colliders[0].bounds;

        for (int i = 1; i < colliders.Length; i++)
        {
            bounds.Encapsulate(colliders[i].bounds);
        }

        // 오브젝트의 가장 아래쪽을 표면에 맞춤
        float bottomOffset =
            hit.point.y - bounds.min.y;

        spawnedObject.transform.position +=
            Vector3.up * (bottomOffset + surfaceOffset);

        Debug.Log(
            "Placed: " + GetSelectedObjectName() +
            " at " + spawnedObject.transform.position
        );
    }
}

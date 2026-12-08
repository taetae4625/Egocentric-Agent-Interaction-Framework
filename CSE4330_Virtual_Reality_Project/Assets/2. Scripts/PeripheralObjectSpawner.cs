
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

public class PeripheralObjectSpawner : MonoBehaviour
{
    public enum VisionRegion
    {
        Central,
        NearPeripheral,
        MidPeripheral,
        FarPeripheral
    }

    [Header("References")]
    public Transform agentViewPoint;
    public GameObject objectPrefab;

    [Header("Spawn Settings")]
    public VisionRegion targetRegion =
        VisionRegion.NearPeripheral;

    [Range(1, 10)]
    public int objectCount = 5;

    [Min(0.1f)]
    public float minDistance = 1f;

    [Min(0.1f)]
    public float maxDistance = 5f;

    [Header("Field of View")]
    public float horizontalFOV = 200f;
    public float topFOV = 60f;
    public float bottomFOV = 75f;

    [Header("Region Boundaries")]
    public float centralAngle = 13f;
    public float nearAngle = 30f;
    public float midAngle = 60f;

    [Header("Collision")]
    public bool avoidCollisions = true;
    public LayerMask collisionLayers = ~0;

    [Min(0f)]
    public float objectSpacing = 0.1f;

    [Header("Controls")]
    public KeyCode spawnKey = KeyCode.P;
    public KeyCode clearKey = KeyCode.C;

    [Header("Attempts")]
    [Min(1)]
    public int maxAttemptsPerObject = 200;

    [Header("Debug")]
    public bool showDebugLogs = true;

    private readonly List<GameObject> spawnedObjects =
        new List<GameObject>();

    private void Update()
    {
        // 채팅 입력 중에는 단축키 사용 금지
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

        if (Input.GetKeyDown(spawnKey))
        {
            SpawnObjects();
        }

        if (Input.GetKeyDown(clearKey))
        {
            ClearObjects();
        }
    }

    public void SpawnObjects()
    {
        if (agentViewPoint == null || objectPrefab == null)
        {
            Debug.LogWarning(
                "Assign AgentViewPoint and ObjectPrefab."
            );
            return;
        }

        ClearObjects();

        int created = 0;
        int attempts = 0;
        int maxAttempts =
            objectCount * maxAttemptsPerObject;

        float nearDistance = Mathf.Max(0.1f, minDistance);
        float farDistance = Mathf.Max(
            nearDistance,
            maxDistance
        );

        while (created < objectCount &&
               attempts < maxAttempts)
        {
            attempts++;

            // 1. 파노라마 시야 안에서 방향 선택
            float longitude = Random.Range(
                -horizontalFOV * 0.5f,
                horizontalFOV * 0.5f
            );

            float latitude = Random.Range(
                -bottomFOV,
                topFOV
            );

            Vector3 localDirection =
                DirectionFromAngles(
                    longitude,
                    latitude
                );

            // 2. Visual Eccentricity 계산
            float eccentricity = Vector3.Angle(
                Vector3.forward,
                localDirection
            );

            if (!IsInsideRegion(eccentricity))
                continue;

            // 3. 거리 무작위 선택
            float distance = Random.Range(
                nearDistance,
                farDistance
            );

            // 4. AgentViewPoint 기준 World Position
            Vector3 worldDirection =
                agentViewPoint.TransformDirection(
                    localDirection
                );

            Vector3 targetCenter =
                agentViewPoint.position +
                worldDirection * distance;

            // 5. 프리팹 생성
            GameObject obj = Instantiate(
                objectPrefab,
                targetCenter,
                objectPrefab.transform.rotation
            );

            // 6. Renderer 또는 Collider Bounds 계산
            if (!TryGetBounds(obj, out Bounds bounds))
            {
                Reject(obj);
                continue;
            }

            // 프리팹 피벗 대신 시각적 중심을 목표 위치로
            obj.transform.position +=
                targetCenter - bounds.center;

            Physics.SyncTransforms();

            if (!TryGetBounds(obj, out bounds))
            {
                Reject(obj);
                continue;
            }

            // 7. 생성 후 물체 중심의 실제 각도 재검사
            if (!IsPositionInRegion(bounds.center))
            {
                Reject(obj);
                continue;
            }

            // 8. 다른 물체와 충돌하는지 검사
            if (avoidCollisions &&
                HasCollision(obj, bounds))
            {
                Reject(obj);
                continue;
            }

            // 9. 이미 생성된 물체와 간격 검사
            if (OverlapsSpawnedObjects(bounds))
            {
                Reject(obj);
                continue;
            }

            spawnedObjects.Add(obj);
            created++;
        }

        if (showDebugLogs)
        {
            Debug.Log(
                $"Spawned {created}/{objectCount} objects " +
                $"in {targetRegion}. Attempts: {attempts}"
            );
        }

        if (created < objectCount)
        {
            Debug.LogWarning(
                "Could not find enough valid positions. " +
                "Try increasing Max Distance, " +
                "reducing Object Spacing, or " +
                "increasing Max Attempts Per Object."
            );
        }
    }

    // 경도와 위도를 3D 방향으로 변환
    private Vector3 DirectionFromAngles(
        float longitude,
        float latitude)
    {
        float lon = longitude * Mathf.Deg2Rad;
        float lat = latitude * Mathf.Deg2Rad;

        return new Vector3(
            Mathf.Sin(lon) * Mathf.Cos(lat),
            Mathf.Sin(lat),
            Mathf.Cos(lon) * Mathf.Cos(lat)
        ).normalized;
    }

    // 원하는 영역의 각도인지 확인
    private bool IsInsideRegion(float eccentricity)
    {
        switch (targetRegion)
        {
            case VisionRegion.Central:
                return eccentricity >= 0f &&
                       eccentricity <= centralAngle;

            case VisionRegion.NearPeripheral:
                return eccentricity > centralAngle &&
                       eccentricity <= nearAngle;

            case VisionRegion.MidPeripheral:
                return eccentricity > nearAngle &&
                       eccentricity <= midAngle;

            case VisionRegion.FarPeripheral:
                return eccentricity > midAngle;

            default:
                return false;
        }
    }

    // 실제 물체 중심이 파노라마와 영역 안에 있는지 확인
    private bool IsPositionInRegion(Vector3 worldPosition)
    {
        Vector3 direction =
            worldPosition - agentViewPoint.position;

        if (direction.sqrMagnitude < 0.000001f)
            return false;

        Vector3 localDirection =
            agentViewPoint.InverseTransformDirection(
                direction.normalized
            );

        float longitude = Mathf.Atan2(
            localDirection.x,
            localDirection.z
        ) * Mathf.Rad2Deg;

        float latitude = Mathf.Asin(
            Mathf.Clamp(localDirection.y, -1f, 1f)
        ) * Mathf.Rad2Deg;

        if (Mathf.Abs(longitude) > horizontalFOV * 0.5f)
            return false;

        if (latitude > topFOV || latitude < -bottomFOV)
            return false;

        float eccentricity = Vector3.Angle(
            Vector3.forward,
            localDirection
        );

        return IsInsideRegion(eccentricity);
    }

    // 기존 Scene Collider와 충돌하는지 확인
    private bool HasCollision(GameObject obj, Bounds bounds)
    {
        Vector3 halfExtents =
            bounds.extents * 0.98f;

        Collider[] hits = Physics.OverlapBox(
            bounds.center,
            halfExtents,
            Quaternion.identity,
            collisionLayers,
            QueryTriggerInteraction.Ignore
        );

        foreach (Collider hit in hits)
        {
            if (hit == null)
                continue;

            // 자기 자신의 Collider는 제외
            if (hit.transform.IsChildOf(obj.transform))
                continue;

            return true;
        }

        return false;
    }

    // 자동 생성한 오브젝트끼리 겹치는지 검사
    private bool OverlapsSpawnedObjects(Bounds bounds)
    {
        Bounds expandedBounds = bounds;
        expandedBounds.Expand(objectSpacing);

        foreach (GameObject existing in spawnedObjects)
        {
            if (existing == null)
                continue;

            if (!TryGetBounds(
                existing,
                out Bounds existingBounds))
                continue;

            if (expandedBounds.Intersects(existingBounds))
                return true;
        }

        return false;
    }

    // 전체 Renderer Bounds 계산
    private bool TryGetBounds(
        GameObject obj,
        out Bounds bounds)
    {
        Renderer[] renderers =
            obj.GetComponentsInChildren<Renderer>();

        if (renderers.Length > 0)
        {
            bounds = renderers[0].bounds;

            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            return true;
        }

        Collider[] colliders =
            obj.GetComponentsInChildren<Collider>();

        if (colliders.Length > 0)
        {
            bounds = colliders[0].bounds;

            for (int i = 1; i < colliders.Length; i++)
            {
                bounds.Encapsulate(colliders[i].bounds);
            }

            return true;
        }

        bounds = new Bounds();
        return false;
    }

    private void Reject(GameObject obj)
    {
        obj.SetActive(false);
        Destroy(obj);
    }

    public void ClearObjects()
    {
        foreach (GameObject obj in spawnedObjects)
        {
            if (obj != null)
            {
                obj.SetActive(false);
                Destroy(obj);
            }
        }

        spawnedObjects.Clear();
    }
}

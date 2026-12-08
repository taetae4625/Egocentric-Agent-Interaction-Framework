
using UnityEngine;

public class ObjectOrbitController : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Camera used as the orbit center")]
    public Transform userCamera;

    [Tooltip("Object that the agent looks at")]
    public Transform agentViewPoint;

    [Tooltip("Prefab to spawn")]
    public GameObject objectPrefab;

    [Header("Orbit Settings")]
    [Tooltip("Horizontal distance from camera in meters")]
    [Min(0.1f)]
    public float distance = 2f;

    [Tooltip("Total angular range. 200 = -100 to +100 degrees")]
    [Range(0f, 360f)]
    public float totalAngle = 200f;

    [Tooltip("Degrees moved per step")]
    [Min(0.01f)]
    public float degreesPerStep = 10f;

    [Tooltip("Seconds between steps")]
    [Min(0.01f)]
    public float secondsPerStep = 1f;

    [Header("Ground Settings")]
    [Tooltip("Layer containing the floor collider")]
    public LayerMask groundLayer;

    [Min(0.1f)]
    public float raycastHeight = 5f;

    public float groundOffset = 0.01f;

    [Header("Keyboard Shortcuts")]
    public KeyCode toggleKey = KeyCode.O;
    public KeyCode resetKey = KeyCode.R;

    // Runtime object
    private GameObject objectInstance;

    // Orbit state
    private float currentAngle;
    private float elapsed;
    private float keyboardStartAt = -1f;

    private bool isRunning;
    private bool isFinished;
    private bool hasOrbitReference;

    // SideTester2 integration
    private bool testMode = false;

    // Fixed orbit reference
    private Vector3 orbitCenter;
    private Vector3 orbitForward;

    private float HalfAngle => totalAngle * 0.5f;

    public GameObject SpawnedObject => objectInstance;
    public float CurrentAngle => currentAngle;
    public bool IsTestMode => testMode;
    public bool IsRunning => isRunning;

    private void Start()
    {
        currentAngle = -HalfAngle;
        elapsed = 0f;

        isRunning = false;
        isFinished = false;
        hasOrbitReference = false;
        testMode = false;
    }

    private void Update()
    {
        // Disable manual shortcuts while SideTester2 is running.
        if (!testMode && Input.GetKeyDown(toggleKey))
        {
            if (isRunning)
                StopOrbit();
            else if (keyboardStartAt >= 0f)
                keyboardStartAt = -1f;
            else
                keyboardStartAt = Time.unscaledTime + 1f;
        }

        if (!testMode && Input.GetKeyDown(resetKey))
        {
            ResetOrbit();
        }

        if (!testMode && keyboardStartAt >= 0f && Time.unscaledTime >= keyboardStartAt)
            StartOrbit();

        if (!isRunning || testMode || objectInstance == null)
            return;

        elapsed += Time.deltaTime;

        while (elapsed >= secondsPerStep && isRunning)
        {
            elapsed -= secondsPerStep;

            float nextAngle = Mathf.Min(
                currentAngle + degreesPerStep,
                HalfAngle
            );

            float previousAngle = currentAngle;
            currentAngle = nextAngle;

            if (!PlaceObject())
            {
                currentAngle = previousAngle;
                isRunning = false;

                Debug.LogWarning(
                    "[ObjectOrbitController] " +
                    "Orbit stopped because object placement failed.",
                    this
                );

                break;
            }

            Debug.Log(
                "[ObjectOrbitController] Current Angle: " +
                currentAngle.ToString("F2") + " degrees",
                this
            );

            if (currentAngle >= HalfAngle)
            {
                isRunning = false;
                isFinished = true;

                Debug.Log(
                    "[ObjectOrbitController] Orbit finished.",
                    this
                );
            }
        }
    }

    // =========================================================
    // Manual Orbit Control
    // =========================================================

    public void StartOrbit()
    {
        keyboardStartAt = -1f;
        if (testMode)
        {
            Debug.LogWarning(
                "[ObjectOrbitController] " +
                "Cannot start manual orbit during test mode.",
                this
            );
            return;
        }

        if (!ValidateReferences())
            return;

        // Start a new sweep on first run or after finishing.
        if (!hasOrbitReference || isFinished)
        {
            CaptureOrbitReference();
            PlaceAgentViewPointAtZero();

            currentAngle = -HalfAngle;
            elapsed = 0f;
            isFinished = false;
        }

        if (!PlaceObject())
        {
            isRunning = false;
            return;
        }

        // Avoid running indefinitely when range is zero.
        if (HalfAngle <= 0f)
        {
            isRunning = false;
            isFinished = true;
            return;
        }

        elapsed = 0f;
        isRunning = true;

        Debug.Log(
            "[ObjectOrbitController] Started at " +
            currentAngle.ToString("F2") + " degrees.",
            this
        );
    }

    public void StopOrbit()
    {
        keyboardStartAt = -1f;
        isRunning = false;
        elapsed = 0f;

        Debug.Log(
            "[ObjectOrbitController] Paused.",
            this
        );
    }

    public void ResetOrbit()
    {
        keyboardStartAt = -1f;
        if (testMode)
            return;

        isRunning = false;
        isFinished = false;
        elapsed = 0f;
        currentAngle = -HalfAngle;

        if (userCamera != null && agentViewPoint != null)
        {
            CaptureOrbitReference();
            PlaceAgentViewPointAtZero();
        }

        if (objectInstance != null)
            PlaceObject();

        Debug.Log(
            "[ObjectOrbitController] Reset to " +
            currentAngle.ToString("F2") + " degrees.",
            this
        );
    }

    // =========================================================
    // SideTester2 Integration
    // =========================================================

    // Called once before SideTester2 starts.
    public bool PrepareForTest()
    {
        if (testMode)
        {
            Debug.LogWarning(
                "[ObjectOrbitController] Test mode is already active.",
                this
            );
            return false;
        }

        if (!ValidateReferences())
            return false;

        StopOrbit();

        testMode = true;

        // Fix the center and 0-degree direction
        // for the entire test.
        CaptureOrbitReference();
        PlaceAgentViewPointAtZero();

        currentAngle = -HalfAngle;
        elapsed = 0f;
        isFinished = false;

        if (!PlaceObject())
        {
            testMode = false;
            return false;
        }

        Debug.Log(
            "[ObjectOrbitController] Test mode prepared.",
            this
        );

        return true;
    }

    // SideTester2 calls this for each test angle.
    public bool SetAngleForTest(float angle)
    {
        if (!testMode ||
            objectInstance == null ||
            !hasOrbitReference)
        {
            Debug.LogWarning(
                "[ObjectOrbitController] " +
                "Call PrepareForTest() first.",
                this
            );
            return false;
        }

        float clampedAngle = Mathf.Clamp(
            angle,
            -HalfAngle,
            HalfAngle
        );

        float previousAngle = currentAngle;
        currentAngle = clampedAngle;

        if (!PlaceObject())
        {
            currentAngle = previousAngle;
            return false;
        }

        Debug.Log(
            "[ObjectOrbitController] Test angle: " +
            currentAngle.ToString("F2") + " degrees.",
            this
        );

        return true;
    }

    // Called when SideTester2 finishes or is cancelled.
    public void EndTestMode()
    {
        isRunning = false;
        testMode = false;
        elapsed = 0f;

        // Restart from the beginning on the next O press.
        isFinished = true;

        Debug.Log(
            "[ObjectOrbitController] Test mode ended.",
            this
        );
    }

    // =========================================================
    // Object Initialization
    // =========================================================

    private bool ValidateReferences()
    {
        if (userCamera == null ||
            agentViewPoint == null ||
            objectPrefab == null)
        {
            Debug.LogError(
                "[ObjectOrbitController] " +
                "Assign User Camera, Agent View Point, " +
                "and Object Prefab.",
                this
            );

            return false;
        }

        return true;
    }

    private void SpawnObjectIfNeeded()
    {
        if (objectInstance != null)
            return;

        objectInstance = Instantiate(objectPrefab);

        objectInstance.name =
            objectPrefab.name + "_Orbit";

        // Prevent physics from moving the object.
        Rigidbody[] rigidbodies =
            objectInstance.GetComponentsInChildren<Rigidbody>();

        foreach (Rigidbody rb in rigidbodies)
        {
            rb.isKinematic = true;
        }
    }

    // =========================================================
    // Orbit Reference
    // =========================================================

    private void CaptureOrbitReference()
    {
        // Fix the camera position as the orbit center.
        orbitCenter = userCamera.position;

        // AgentViewPoint direction becomes 0 degrees.
        orbitForward =
            agentViewPoint.position - orbitCenter;

        orbitForward.y = 0f;

        // Fallback when target is vertically aligned.
        if (orbitForward.sqrMagnitude < 0.0001f)
        {
            orbitForward = userCamera.forward;
            orbitForward.y = 0f;
        }

        if (orbitForward.sqrMagnitude < 0.0001f)
        {
            orbitForward = Vector3.forward;
        }

        orbitForward.Normalize();

        hasOrbitReference = true;
    }

    private void PlaceAgentViewPointAtZero()
    {
        if (agentViewPoint == null ||
            !hasOrbitReference)
            return;

        // Keep its original vertical position.
        float originalY = agentViewPoint.position.y;

        Vector3 zeroPosition =
            orbitCenter + orbitForward * distance;

        zeroPosition.y = originalY;

        agentViewPoint.position = zeroPosition;

        Debug.Log(
            "[ObjectOrbitController] " +
            "AgentViewPoint placed at 0 degrees.",
            this
        );
    }

    // =========================================================
    // Ground Placement
    // =========================================================

    private bool PlaceObject()
    {
        if (!hasOrbitReference)
            return false;

        // Rotate around the fixed camera center.
        Quaternion orbitRotation = Quaternion.AngleAxis(
            currentAngle,
            Vector3.up
        );

        Vector3 direction =
            orbitRotation * orbitForward;

        // Horizontal target position.
        Vector3 targetPosition =
            orbitCenter + direction * distance;

        // Raycast from above the target.
        Vector3 rayOrigin = new Vector3(
            targetPosition.x,
            orbitCenter.y + raycastHeight,
            targetPosition.z
        );

        float rayDistance =
            raycastHeight * 2f + 10f;

        if (!Physics.Raycast(
            rayOrigin,
            Vector3.down,
            out RaycastHit hit,
            rayDistance,
            groundLayer,
            QueryTriggerInteraction.Ignore))
        {
            Debug.LogWarning(
                "[ObjectOrbitController] " +
                "Ground not found. Check Ground Layer.",
                this
            );

            return false;
        }

        SpawnObjectIfNeeded();

        // Move object to the desired XZ position.
        Vector3 currentPosition =
            objectInstance.transform.position;

        objectInstance.transform.position = new Vector3(
            targetPosition.x,
            currentPosition.y,
            targetPosition.z
        );

        // Find the object's lowest visible point.
        float bottomY = float.PositiveInfinity;

        Renderer[] renderers =
            objectInstance.GetComponentsInChildren<Renderer>();

        foreach (Renderer renderer in renderers)
        {
            if (!renderer.enabled)
                continue;

            bottomY = Mathf.Min(
                bottomY,
                renderer.bounds.min.y
            );
        }

        // Collider fallback.
        if (float.IsPositiveInfinity(bottomY))
        {
            Collider[] colliders =
                objectInstance.GetComponentsInChildren<Collider>();

            foreach (Collider col in colliders)
            {
                if (!col.enabled)
                    continue;

                bottomY = Mathf.Min(
                    bottomY,
                    col.bounds.min.y
                );
            }
        }

        if (float.IsPositiveInfinity(bottomY))
        {
            bottomY = objectInstance.transform.position.y;
        }

        // Align the object's bottom with the ground.
        float heightAdjustment =
            hit.point.y + groundOffset - bottomY;

        objectInstance.transform.position +=
            Vector3.up * heightAdjustment;

        return true;
    }

    private void OnDestroy()
    {
        if (objectInstance != null)
        {
            Destroy(objectInstance);
        }
    }
}

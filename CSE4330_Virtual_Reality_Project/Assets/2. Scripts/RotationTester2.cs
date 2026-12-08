using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;

public class RotationTester2 : NumberRotationTestBase
{
    [Header("Agent View")]
    [Tooltip("Eye position used to measure distance. If empty, use the active stitcher for the vision processor.")]
    public Transform AgentEyeView;

    [Tooltip("Gaze target used by the agent. If empty, use the Agent View Point Controller beside the vision processor.")]
    public Transform agentViewPoint;

    [Header("Rotation Step")]
    [Range(0.1f, 360f)]
    public float degreesPerStep = 10f;

    [Header("Keyboard Shortcuts")]
    [Tooltip("Start key matches NumberRotationTester in SampleScene.")]
    public KeyCode testStartKey = KeyCode.F4;
    [FormerlySerializedAs("manualOrbitKey")]
    public KeyCode numberPlaneManualOrbitKey = KeyCode.Alpha8;

    [Min(0.01f)]
    public float secondsPerStep = 1f;

    private Coroutine manualOrbit;
    private bool manualOrbitPaused;

    private Transform activeViewPoint;
    private Transform activeEyeView;
    private Vector3 originalViewPointPosition;

    protected override bool UseFullRotation => true;
    protected override bool HideTargetsAfterRun => true;
    protected override float FullRotationStep => degreesPerStep;
    protected override KeyCode StartShortcut => testStartKey;
    protected override float StartDelay => 1f;

    protected override void Update()
    {
        base.Update();

        if (Input.GetKeyDown(cancelKey) ||
            TesterSequenceRunner.IsRunning || Tester2SequenceRunner.IsRunning)
        {
            StopManualOrbit();
            return;
        }

        if (IsRunning)
            return;

        if (Input.GetKeyDown(numberPlaneManualOrbitKey))
            ToggleManualOrbit(numberPlane, localRotationAxis);
    }

    public override void StartTest()
    {
        StopManualOrbit();
        base.StartTest();
    }

    protected override void OnDisable()
    {
        StopManualOrbit();
        base.OnDisable();
    }

    private void ToggleManualOrbit(Transform target, Vector3 axis)
    {
        if (target == null || axis.sqrMagnitude < 0.00001f)
        {
            Debug.LogWarning("RotationTester2: Assign the Number Plane and a nonzero rotation axis.", this);
            return;
        }

        if (manualOrbit != null)
        {
            manualOrbitPaused = !manualOrbitPaused;
            return;
        }

        if (!PrepareViewPoint())
            return;

        SaveState();
        manualOrbit = StartCoroutine(RunManualOrbit(target, axis));
    }

    private IEnumerator RunManualOrbit(Transform target, Vector3 axis)
    {
        target.gameObject.SetActive(true);
        FocusView(target);

        Quaternion initialRotation = target.localRotation;
        var delay = new WaitForSecondsRealtime(Mathf.Max(0.01f, secondsPerStep));

        foreach (float angle in GenerateFullRotationAngles())
        {
            while (manualOrbitPaused)
                yield return null;

            target.localRotation = initialRotation * Quaternion.AngleAxis(angle, axis);
            yield return delay;
        }

        while (manualOrbitPaused)
            yield return null;

        FinishManualOrbit();
    }

    private void StopManualOrbit()
    {
        if (manualOrbit == null)
            return;

        StopCoroutine(manualOrbit);
        FinishManualOrbit();
    }

    private void FinishManualOrbit()
    {
        manualOrbit = null;
        manualOrbitPaused = false;
        RestoreState();
    }

    protected override bool PrepareView()
    {
        if (!PrepareViewPoint())
            return false;

        activeEyeView = AgentEyeView != null ? AgentEyeView : FindAgentEyeView();
        if (activeEyeView != null)
            return true;

        Debug.LogError("RotationTester2: Assign Agent Eye View for distance measurements.", this);
        RestoreView();
        return false;
    }

    private bool PrepareViewPoint()
    {
        activeViewPoint = agentViewPoint;
        if (activeViewPoint == null &&
            testManager != null && testManager.visionProcessor != null &&
            testManager.visionProcessor.TryGetComponent(out AgentViewPointController controller))
        {
            activeViewPoint = controller.agentViewPoint;
        }

        if (activeViewPoint == null)
        {
            Debug.LogError("RotationTester2: Assign Agent View Point.", this);
            return false;
        }

        originalViewPointPosition = activeViewPoint.localPosition;
        return true;
    }

    private Transform FindAgentEyeView()
    {
        if (testManager.visionProcessor == null || testManager.visionProcessor.source == null)
            return null;

        Transform match = null;
        foreach (MultiViewStitcher stitcher in FindObjectsByType<MultiViewStitcher>(FindObjectsSortMode.None))
        {
            if (!stitcher.isActiveAndEnabled || stitcher.output != testManager.visionProcessor.source)
                continue;

            if (match != null)
                return null;

            match = stitcher.transform;
        }

        return match;
    }

    protected override string MeasureDistance(Transform target)
    {
        return CaptureDistanceCsv.Measure(activeEyeView, target);
    }

    protected override void FocusView(Transform target)
    {
        if (activeViewPoint == null)
            return;

        Bounds bounds = new Bounds(target.position, Vector3.zero);
        bool hasBounds = false;
        foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled)
                continue;

            if (hasBounds)
                bounds.Encapsulate(renderer.bounds);
            else
                bounds = renderer.bounds;

            hasBounds = true;
        }

        activeViewPoint.position = bounds.center;
    }

    protected override void RestoreView()
    {
        if (activeViewPoint != null)
            activeViewPoint.localPosition = originalViewPointPosition;

        activeViewPoint = null;
        activeEyeView = null;
    }

    protected override (string Expected, string Alternate) GetExpectedNumbers(float angle)
    {
        if (Mathf.Approximately(angle, 90f) || Mathf.Approximately(angle, 270f))
            return ("6", "9");

        return angle > 90f && angle < 270f ? ("6", null) : ("9", null);
    }
}

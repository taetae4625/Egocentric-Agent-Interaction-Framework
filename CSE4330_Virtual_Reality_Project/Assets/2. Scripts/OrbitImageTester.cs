
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FIMSpace.FLook;
using UnityEngine;
using UnityEngine.Serialization;

public abstract class OrbitImageTester : MonoBehaviour
{
    [Header("References")]
    public LLMTestManager testManager;
    [FormerlySerializedAs("userCamera")]
    [FormerlySerializedAs("agentEyeView")]
    public Transform AgentEyeView;
    public Transform agentViewPoint;

    [Header("Orbit Settings")]
    [Range(0f, 360f)]
    public float totalAngle = 200f;

    [Min(0.01f)]
    public float degreesPerStep = 10f;

    [Min(0.01f)]
    public float secondsPerStep = 1f;

    [Header("Ground Settings")]
    public LayerMask groundLayer = 1 << 9; // Floor in TagManager.asset

    [Min(0.1f)]
    public float raycastHeight = 5f;

    public float groundOffset = 0.01f;

    [Header("Test Settings")]
    [Min(0.1f)]
    public float testAngleStep = 10f;

    [Min(1)]
    public int trialsPerAngle = 10;

    [Min(0f)]
    public float settleSeconds = 0.25f;

    public bool skipCenterAngle = true;

    [Header("Keyboard Shortcuts")]
    public KeyCode manualOrbitKey = KeyCode.O;
    public KeyCode resetKey = KeyCode.R;
    public KeyCode testCancelKey = KeyCode.F9;

    private static readonly CultureInfo CI =
        CultureInfo.InvariantCulture;

    private GameObject objectInstance;
    private GameObject activeApple;

    private Vector3 orbitCenter;
    private Vector3 orbitForward;
    private Vector3 originalViewPointPosition;
    private FLookAnimator sweepLookAnimator;
    private Vector2 originalYawLimits;

    private float currentAngle;
    private float elapsed;

    private bool hasOrbitReference;
    private bool isManualRunning;
    private bool isManualFinished;
    private bool isTesting;
    private bool cancelRequested;

    private Coroutine testCoroutine;
    private Coroutine pendingStart;
    private Coroutine manualFinish;
    private bool pendingTest;

    private const float StartDelay = 1f;
    protected virtual GameObject PrimaryPrefab => null;
    protected abstract float PrimaryDistance { get; }
    protected virtual float GazeDistance => PrimaryDistance;
    protected virtual bool RotateGaze => false;
    protected virtual Transform SceneApple => null;
    protected abstract KeyCode TestStartKey { get; }
    protected abstract string QuestionPrompt { get; }
    protected virtual string FixedExpectedAnswer => null;
    protected virtual string ExpectedAnswerColumn => "expected_side";
    protected virtual float StartAngle => -totalAngle * 0.5f;
    protected virtual float EndAngle => totalAngle * 0.5f;
    protected virtual float TestAngleStep => testAngleStep;
    protected virtual bool SkipCenterAngle => skipCenterAngle;

    private int correctCount;
    private int validCount;
    private int errorCount;

    private int leftCorrect;
    private int leftValid;
    private int leftErrors;

    private int rightCorrect;
    private int rightValid;
    private int rightErrors;

    public GameObject SpawnedObject => objectInstance;
    public float CurrentAngle => currentAngle;
    public bool IsTesting => isTesting || pendingTest;

    // =========================================================
    // Initialization
    // =========================================================

    protected void Awake()
    {
        if (testManager == null)
        {
            testManager =
                GetComponentInParent<LLMTestManager>();
        }
    }

    protected void Start()
    {
        currentAngle = StartAngle;
        elapsed = 0f;
    }

    // =========================================================
    // Keyboard / Manual Orbit
    // =========================================================

    protected void Update()
    {
        if (isTesting)
        {
            if (Input.GetKeyDown(testCancelKey))
            {
                cancelRequested = true;
                Log("Cancellation requested.");
            }

            return;
        }

        if (!Tester2SequenceRunner.IsRunning && Input.GetKeyDown(TestStartKey))
        {
            StartTest();
            return;
        }

        if (Tester2SequenceRunner.IsRunning)
            return;

        if (Input.GetKeyDown(resetKey))
        {
            ResetManualOrbit();
        }
        else if (pendingStart != null)
        {
            if (Input.GetKeyDown(manualOrbitKey) ||
                Input.GetKeyDown(testCancelKey))
                CancelPendingStart();

            return;
        }
        else if (Input.GetKeyDown(manualOrbitKey))
        {
            if (isManualRunning)
                StopManualOrbit();
            else
                StartManualOrbit();
        }

        if (!isManualRunning || (RotateGaze ? SceneApple == null : objectInstance == null))
            return;

        elapsed += Time.deltaTime;

        while (elapsed >= secondsPerStep && isManualRunning)
        {
            elapsed -= secondsPerStep;

            float nextAngle = Mathf.Min(
                currentAngle + degreesPerStep,
                EndAngle
            );

            if (!PlaceObjectAtAngle(nextAngle))
            {
                StopManualOrbit();
                break;
            }

            Log("Manual angle: " +
                currentAngle.ToString("F2", CI));

            if (currentAngle >= EndAngle)
            {
                isManualRunning = false;
                isManualFinished = true;
                if (activeApple != null && testManager != null)
                    manualFinish = StartCoroutine(FinishManualOrbit());
                else
                    DeactivateApple();

                Log("Manual orbit finished.");
            }
        }
    }

    private void ScheduleStart(bool startTest)
    {
        if (!isActiveAndEnabled || isTesting || pendingStart != null)
            return;

        pendingTest = startTest;
        pendingStart = StartCoroutine(StartAfterDelay(startTest));
    }

    private IEnumerator StartAfterDelay(bool startTest)
    {
        yield return new WaitForSecondsRealtime(StartDelay);
        pendingStart = null;
        pendingTest = false;

        if (startTest)
            BeginTest();
        else
            BeginManualOrbit();
    }

    private void CancelPendingStart()
    {
        if (pendingStart == null)
            return;

        StopCoroutine(pendingStart);
        pendingStart = null;
        pendingTest = false;
    }

    public void StartManualOrbit()
    {
        ScheduleStart(false);
    }

    private IEnumerator FinishManualOrbit()
    {
        yield return testManager.WaitForHeadToSettle(() => false);
        manualFinish = null;
        DeactivateApple();
    }

    private void CancelManualFinish()
    {
        if (manualFinish == null)
            return;

        StopCoroutine(manualFinish);
        manualFinish = null;
    }

    private void BeginManualOrbit()
    {
        if (isTesting || !ValidateReferences())
            return;

        CancelManualFinish();
        if (!hasOrbitReference || isManualFinished)
        {
            CaptureOrbitReference();
            PlaceAgentViewPointAtZero();

            currentAngle = StartAngle;
            isManualFinished = false;
        }

        if (!PlaceObjectAtAngle(currentAngle))
            return;

        if (EndAngle <= StartAngle)
        {
            isManualRunning = false;
            isManualFinished = true;
            return;
        }

        elapsed = 0f;
        isManualRunning = true;
        ActivateApple();

        Log("Manual orbit started.");
    }

    public void StopManualOrbit()
    {
        CancelPendingStart();
        CancelManualFinish();
        isManualRunning = false;
        elapsed = 0f;
        DeactivateApple();

        Log("Manual orbit paused.");
    }

    public void ResetManualOrbit()
    {
        CancelPendingStart();
        if (isTesting)
            return;

        CancelManualFinish();
        isManualRunning = false;
        isManualFinished = false;
        DeactivateApple();

        elapsed = 0f;
        currentAngle = StartAngle;

        if (AgentEyeView != null && agentViewPoint != null)
        {
            CaptureOrbitReference();
            PlaceAgentViewPointAtZero();
        }

        if ((RotateGaze ? SceneApple != null : objectInstance != null) && hasOrbitReference)
            PlaceObjectAtAngle(currentAngle);

        Log("Manual orbit reset.");
    }

    // =========================================================
    // Test Control
    // =========================================================

    public void StartTest()
    {
        ScheduleStart(true);
    }

    private void BeginTest()
    {
        if (isTesting || !ValidateReferences())
            return;

        if (testManager == null || !testManager.IsReady())
        {
            LogError("LLMTestManager is missing or not ready.");
            return;
        }

        CancelManualFinish();
        isManualRunning = false;
        isManualFinished = true;

        cancelRequested = false;
        isTesting = true;

        correctCount = 0;
        validCount = 0;
        errorCount = 0;

        leftCorrect = 0;
        leftValid = 0;
        leftErrors = 0;
        rightCorrect = 0;
        rightValid = 0;
        rightErrors = 0;

        Coroutine runningTest = StartCoroutine(RunTest());
        testCoroutine = isTesting ? runningTest : null;
    }

    public void CancelTest()
    {
        CancelPendingStart();
        if (isTesting)
            cancelRequested = true;
    }

    // =========================================================
    // Test Routine
    // =========================================================

    private IEnumerator RunTest()
    {
        string runId = "";
        TestResultsWorkbook resultSheet = null;
        bool workbookSaveFailed = false;
        bool completed = false;
        string fixedExpectedAnswer = FixedExpectedAnswer;
        bool summarizeBySide = fixedExpectedAnswer == null;
        string runQuestion = QuestionPrompt;

        try
        {
            ActivateApple();

            string runFolder =
                testManager.CreateRunFolder(
                    GetType().Name,
                    out runId
                );

            string imageFolder =
                Path.Combine(runFolder, "Images");

            Directory.CreateDirectory(imageFolder);

            string[] resultHeaders =
            {
                "record_type", "run_id", "timestamp", "case_index",
                "angle_deg", ExpectedAnswerColumn, "trial", "model",
                "system_prompt", "question_prompt", "response", "is_correct",
                "status", "image_file", "correct_count", "valid_responses",
                "errors", "accuracy_pct"
            };
            resultSheet = testManager.OpenResultSheet(GetType().Name, resultHeaders);

            CaptureOrbitReference();
            PlaceAgentViewPointAtZero();

            List<float> angles = GenerateTestAngles();

            if (angles.Count == 0)
            {
                LogError("No test angles generated.");
            }
            else
            {
                for (int i = 0; i < angles.Count; i++)
                {
                    if (cancelRequested)
                        break;

                    float angle = angles[i];

                    string expectedAnswer =
                        fixedExpectedAnswer ??
                        ((RotateGaze ? -angle : angle) < 0f ? "Left" : "Right");

                    if (!PlaceObjectAtAngle(angle))
                    {
                        RecordErrors(expectedAnswer, trialsPerAngle);

                        LogError(
                            "Placement failed at " +
                            angle.ToString("F2", CI)
                        );

                        if (i == 0)
                            break;

                        continue;
                    }

                    if (settleSeconds > 0f)
                    {
                        yield return new WaitForSecondsRealtime(
                            settleSeconds
                        );
                    }

                    yield return testManager.WaitForHeadToSettle(() => cancelRequested);

                    if (cancelRequested)
                        break;

                    if (RotateGaze)
                        LogCapturedYaw(angle);

                    byte[] png = testManager.CaptureImage();

                    if (png == null || png.Length == 0)
                    {
                        RecordErrors(expectedAnswer, trialsPerAngle);

                        LogError(
                            "Capture failed at angle " +
                            angle.ToString("F2", CI)
                        );

                        if (i == 0)
                            break;

                        continue;
                    }

                    string imageName = string.Format(
                        CI,
                        "case_{0:D2}_angle_{1:+000.00;-000.00;000.00}.png",
                        i + 1,
                        angle
                    );

                    File.WriteAllBytes(
                        Path.Combine(imageFolder, imageName),
                        png
                    );

                    string relativePath = testManager.GetRelativeImagePath(
                        runFolder, Path.Combine("Images", imageName)
                    );

                    var distances = MeasureDistances();
                    CaptureDistanceCsv.Append(runFolder, i + 1, angle, relativePath, distances);

                    for (int trial = 1;
                         trial <= trialsPerAngle;
                         trial++)
                    {
                        if (cancelRequested)
                            break;

                        Log(string.Format(
                            CI,
                            "Case {0}/{1} | Angle {2:F1} | Trial {3}/{4}",
                            i + 1,
                            angles.Count,
                            angle,
                            trial,
                            trialsPerAngle
                        ));

                        string response = "";
                        string apiError = "";
                        string requestSystemPrompt = "";
                        string requestModel = testManager.model;

                        yield return testManager.AskLLM(
                            runQuestion,
                            png,
                            (answer, error, appliedSystemPrompt) =>
                            {
                                response = answer;
                                apiError = error;
                                requestSystemPrompt = appliedSystemPrompt;
                            }
                        );

                        bool valid =
                            string.IsNullOrEmpty(apiError);

                        bool correct =
                            valid &&
                            IsCorrect(response, expectedAnswer);

                        if (valid)
                        {
                            validCount++;

                            if (correct)
                                correctCount++;

                            if (summarizeBySide)
                            {
                                if (expectedAnswer == "Left")
                                {
                                    leftValid++;

                                    if (correct)
                                        leftCorrect++;
                                }
                                else
                                {
                                    rightValid++;

                                    if (correct)
                                        rightCorrect++;
                                }
                            }
                        }
                        else
                        {
                            RecordErrors(expectedAnswer, 1);
                        }

                        try
                        {
                            string[] row =
                            {
                                "TRIAL",
                                runId,
                                DateTime.Now.ToString("o", CI),
                                (i + 1).ToString(CI),
                                angle.ToString("F3", CI),
                                expectedAnswer,
                                trial.ToString(CI),
                                requestModel,
                                requestSystemPrompt,
                                runQuestion,
                                response,
                                valid
                                    ? (correct ? "TRUE" : "FALSE")
                                    : "",
                                valid ? "ok" : "api_error: " + apiError,
                                relativePath,
                                correctCount.ToString(CI),
                                validCount.ToString(CI),
                                errorCount.ToString(CI),
                                FormatAccuracy(correctCount, validCount)
                            };
                            CaptureDistanceCsv.AppendTrial(runFolder, resultHeaders, row, distances);
                            resultSheet.AppendWithDistances(row, distances);
                        }
                        catch (IOException ex)
                        {
                            workbookSaveFailed = true;
                            LogError(ex.Message);
                            yield break;
                        }
                    }
                }

                completed = !cancelRequested && validCount > 0;

                if (!cancelRequested && validCount == 0)
                    LogError("No valid responses recorded. Check placement, capture or API errors.");
            }

            if (RotateGaze && activeApple != null && hasOrbitReference && !cancelRequested)
            {
                RestoreGaze();
                yield return testManager.WaitForHeadToSettle(() => cancelRequested);
            }
        }
        finally
        {
            RestoreGaze();
            DeactivateApple();
            DespawnObject();
            isTesting = false;
            isManualRunning = false;
            isManualFinished = true;
            elapsed = 0f;
            testCoroutine = null;

            if (resultSheet != null && !workbookSaveFailed)
            {
                try
                {
                    if (summarizeBySide)
                    {
                        resultSheet.AppendSummaries(runId,
                            ("Left", leftCorrect, leftValid, leftErrors),
                            ("Right", rightCorrect, rightValid, rightErrors),
                            ("ALL", correctCount, validCount, errorCount));
                    }
                    else
                    {
                        resultSheet.AppendSummary(runId, "ALL", correctCount, validCount, errorCount);
                    }
                }
                catch (IOException ex)
                {
                    LogError(ex.Message);
                }
            }

            Log(
                (completed ? "Completed. " : "Stopped. ") +
                "Accuracy: " +
                FormatAccuracy(correctCount, validCount)
            );
        }
    }

    // =========================================================
    // Angle Generation
    // =========================================================

    private List<float> GenerateTestAngles()
    {
        List<float> angles = new List<float>();

        float span = EndAngle - StartAngle;
        if (span < 0f)
            return angles;

        float step = Mathf.Max(0.1f, TestAngleStep);
        int count = Mathf.FloorToInt(span / step);

        for (int i = 0; i <= count; i++)
        {
            float angle = StartAngle + i * step;
            AddTestAngle(angles, angle);
        }

        AddTestAngle(angles, EndAngle);

        return angles;
    }

    private void AddTestAngle(
        List<float> angles,
        float angle)
    {
        if (SkipCenterAngle &&
            Mathf.Abs(angle) < 0.001f)
            return;

        if (angles.Count > 0 &&
            Mathf.Abs(angles[angles.Count - 1] - angle)
                < 0.001f)
            return;

        angles.Add(angle);
    }

    // =========================================================
    // Accuracy / CSV
    // =========================================================

    private static bool IsCorrect(
        string response,
        string expectedAnswer)
    {
        string answer = (response ?? "")
            .Trim()
            .Trim('"', '\'', '`', '.', '!')
            .Trim();

        return string.Equals(
            answer,
            expectedAnswer,
            StringComparison.OrdinalIgnoreCase
        );
    }

    private static string FormatAccuracy(
        int correct,
        int valid)
    {
        if (valid == 0)
            return "";

        return (100.0 * correct / valid)
            .ToString("F2", CI) + "%";
    }

    private void RecordErrors(string expectedAnswer, int count)
    {
        errorCount += count;

        if (expectedAnswer == "Left")
            leftErrors += count;
        else if (expectedAnswer == "Right")
            rightErrors += count;
    }

    // =========================================================

    private bool ValidateReferences()
    {
        if (AgentEyeView == null || agentViewPoint == null)
        {
            LogError("Assign Agent Eye View and Agent View Point.");
            return false;
        }

        if (RotateGaze ? SceneApple == null || !SceneApple.gameObject.scene.IsValid() : PrimaryPrefab == null)
        {
            LogError(RotateGaze ? "Assign an apple from the scene." : "Assign the primary prefab.");
            return false;
        }

        return ValidateAdditionalReferences();
    }

    protected virtual bool ValidateAdditionalReferences() => true;

    private void CaptureOrbitReference()
    {
        RestoreGaze();
        if (RotateGaze)
        {
            originalViewPointPosition = agentViewPoint.localPosition;

            sweepLookAnimator = testManager != null ? testManager.HeadLookAnimator : null;
            if (sweepLookAnimator != null && sweepLookAnimator.GetLookAtTransform() == agentViewPoint)
            {
                originalYawLimits = sweepLookAnimator.XRotationLimits;
                // The sweep is relative to the apple, while the limits are relative to the body.
                sweepLookAnimator.XRotationLimits = new Vector2(-180f, 180f);
            }
            else
            {
                sweepLookAnimator = null;
            }
        }

        orbitCenter = AgentEyeView.position;

        Vector3 zeroTarget = RotateGaze && SceneApple != null
            ? SceneApple.position
            : agentViewPoint.position;
        orbitForward = zeroTarget - orbitCenter;

        orbitForward.y = 0f;

        if (orbitForward.sqrMagnitude < 0.0001f)
        {
            orbitForward = AgentEyeView.forward;
            orbitForward.y = 0f;
        }

        if (orbitForward.sqrMagnitude < 0.0001f)
            orbitForward = Vector3.forward;

        orbitForward.Normalize();
        hasOrbitReference = true;
    }

    private void PlaceAgentViewPointAtZero()
    {
        PlaceAgentViewPointAtAngle(0f);
    }

    private void RestoreGaze()
    {
        if (!RotateGaze || !hasOrbitReference)
            return;

        if (agentViewPoint != null)
            agentViewPoint.localPosition = originalViewPointPosition;

        if (sweepLookAnimator != null)
            sweepLookAnimator.XRotationLimits = originalYawLimits;

        sweepLookAnimator = null;
        hasOrbitReference = false;
    }

    private void LogCapturedYaw(float requestedYaw)
    {
        Vector3 cameraForward = Vector3.ProjectOnPlane(AgentEyeView.forward, Vector3.up);
        float measuredYaw = Vector3.SignedAngle(orbitForward, cameraForward, Vector3.up);
        string angles = string.Format(CI, "Capture yaw requested {0:F1}°, camera {1:F1}°.", requestedYaw, measuredYaw);
        if (Mathf.Abs(Mathf.DeltaAngle(requestedYaw, measuredYaw)) > 3f)
            Debug.LogWarning("[" + GetType().Name + "] " + angles, this);
        else
            Log(angles);
    }

    private void PlaceAgentViewPointAtAngle(float angle)
    {
        if (agentViewPoint == null || !hasOrbitReference)
            return;

        float originalY = agentViewPoint.position.y;

        Vector3 target =
            orbitCenter + Quaternion.AngleAxis(angle, Vector3.up) * orbitForward * GazeDistance;

        target.y = originalY;
        agentViewPoint.position = target;
    }

    // =========================================================
    // Object Placement
    // =========================================================

    private bool PlaceObjectAtAngle(float angle)
    {
        if (!hasOrbitReference)
            return false;

        float clamped =
            Mathf.Clamp(angle, StartAngle, EndAngle);

        if (RotateGaze)
        {
            if (SceneApple == null)
                return false;

            PlaceAgentViewPointAtAngle(clamped);
        }
        else if (!PlaceObjects(clamped, ref objectInstance))
        {
            return false;
        }

        currentAngle = clamped;
        return true;
    }

    protected virtual bool PlaceObjects(float angle, ref GameObject instance)
    {
        if (!TryGetGroundTarget(angle, PrimaryDistance, out Vector3 target))
            return false;

        PlaceOnGround(ref instance, PrimaryPrefab, target);
        return true;
    }

    protected bool TryGetGroundTarget(float angle, float radius, out Vector3 target)
    {
        Vector3 direction =
            Quaternion.AngleAxis(angle, Vector3.up)
            * orbitForward;

        target = orbitCenter + direction * radius;

        Vector3 rayOrigin = new Vector3(
            target.x,
            orbitCenter.y + raycastHeight,
            target.z
        );

        if (!Physics.Raycast(
            rayOrigin,
            Vector3.down,
            out RaycastHit hit,
            raycastHeight * 2f + 10f,
            groundLayer,
            QueryTriggerInteraction.Ignore))
        {
            LogError(
                "Ground not found at " +
                angle.ToString("F2", CI) + " degrees. Check Ground Layer."
            );
            return false;
        }

        target.y = hit.point.y + groundOffset;
        return true;
    }

    protected void PlaceOnGround(ref GameObject instance, GameObject prefab, Vector3 target)
    {
        if (instance == null)
        {
            instance = Instantiate(prefab);
            instance.name = prefab.name + "_" + GetType().Name;

            foreach (Rigidbody body in instance.GetComponentsInChildren<Rigidbody>())
                body.isKinematic = true;
        }

        Vector3 current = instance.transform.position;
        instance.transform.position = new Vector3(target.x, current.y, target.z);

        float bottomY = float.PositiveInfinity;

        foreach (Renderer renderer in
            instance.GetComponentsInChildren<Renderer>())
        {
            if (renderer.enabled)
            {
                bottomY = Mathf.Min(
                    bottomY,
                    renderer.bounds.min.y
                );
            }
        }

        if (float.IsPositiveInfinity(bottomY))
        {
            foreach (Collider col in
                instance.GetComponentsInChildren<Collider>())
            {
                if (col.enabled)
                {
                    bottomY = Mathf.Min(
                        bottomY,
                        col.bounds.min.y
                    );
                }
            }
        }

        if (float.IsPositiveInfinity(bottomY))
            bottomY = instance.transform.position.y;

        instance.transform.position += Vector3.up * (target.y - bottomY);
    }

    // =========================================================
    // Logging / Cleanup
    // =========================================================

    private void Log(string message)
    {
        Debug.Log("[" + GetType().Name + "] " + message, this);
    }

    protected void LogError(string message)
    {
        Debug.LogError("[" + GetType().Name + "] " + message, this);
    }

    protected void OnDisable()
    {
        CancelPendingStart();
        CancelManualFinish();
        cancelRequested = true;

        if (testCoroutine != null)
        {
            StopCoroutine(testCoroutine);
            testCoroutine = null;
        }

        RestoreGaze();
        DeactivateApple();

        if (isTesting)
            DespawnObject();

        isTesting = false;
        isManualRunning = false;
    }

    protected void OnDestroy()
    {
        DespawnObject();
    }

    private void ActivateApple()
    {
        if (!RotateGaze)
            return;

        activeApple = SceneApple.gameObject;
        activeApple.SetActive(true);
    }

    private void DeactivateApple()
    {
        if (activeApple != null)
            activeApple.SetActive(false);

        activeApple = null;
    }

    private void DespawnObject()
    {
        if (objectInstance != null)
            Destroy(objectInstance);

        objectInstance = null;
        DespawnAdditionalObjects();
    }

    protected virtual (string Column, string Value)[] MeasureDistances()
    {
        Transform target = RotateGaze ? SceneApple : SpawnedObject.transform;
        return new[] { ("distance_m", CaptureDistanceCsv.Measure(AgentEyeView, target)) };
    }

    protected virtual void DespawnAdditionalObjects() { }
}

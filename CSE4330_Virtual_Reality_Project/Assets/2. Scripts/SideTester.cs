
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class SideTester : MonoBehaviour
{
    [Header("References")]
    public Transform appleSet;
    public Transform agentViewPoint;
    public TMP_Text statusText;

    [Header("Experiment Settings")]
    [Min(1)]
    public int caseCount = 10;

    [Min(1)]
    public int trialsPerCase = 10;

    [Min(0f)]
    public float settleSeconds = 0.25f;

    [Header("Field of View")]
    public bool requireWithinFieldOfView = true;

    public float horizontalFOV = 200f;
    public float topFOV = 60f;
    public float bottomFOV = 75f;

    [Min(0f)]
    public float centerTolerance = 0.01f;

    [Header("Occlusion Check")]
    public bool requireNotOccluded = true;

    [Tooltip("Layers treated as obstacles.")]
    public LayerMask occluderLayers = ~0;

    [Tooltip("Distance margin before the sample point.")]
    [Min(0f)]
    public float raycastMargin = 0.02f;

    [Header("Experiment Prompts")]
    [TextArea(3, 8)]
    public string questionPrompt =
        "이미지에 보이는 사과는 에이전트의 시점에서 " +
        "왼쪽에 있나요, 오른쪽에 있나요? " +
        "Left 또는 Right 중 하나로 답변하세요. " +
        "판단할 수 없다면 Unknown이라고 답변하세요.";

    [Header("Controls")]
    public KeyCode startKey = KeyCode.F7;
    public KeyCode cancelKey = KeyCode.F9;

    [Header("Results")]
    public bool saveCaseImages = true;

    public bool IsRunning { get; private set; }

    private const string TesterName = "SideTester";
    private const string LeftTag = "Left";

    private static readonly string[] ResultHeaders =
    {
        "run_id",
        "timestamp",
        "case",
        "apple_name",
        "apple_index",
        "trial",
        "model",
        "ground_truth",
        "horizontal_angle_deg",
        "system_prompt",
        "question_prompt",
        "response",
        "status",
        "image_file",
        "is_correct",
        "record_type",
        "correct_count",
        "valid_responses",
        "errors",
        "accuracy_pct"
    };

    private LLMTestManager testManager;

    private readonly List<Transform> allApples =
        new List<Transform>();

    private readonly List<bool> originalActiveStates =
        new List<bool>();

    private readonly List<Transform> selectedApples =
        new List<Transform>();

    private bool cancelRequested;
    private bool experimentFailed;

    private string runId;
    private string runFolder;
    private TestResultsWorkbook resultSheet;

    private int completedTrials;
    private LLMTestManager.TrialStats trialStats;
    private int totalTrials;

    // -----------------------------------------
    // Initialization
    // -----------------------------------------

    private void Awake()
    {
        FindTestManager();
    }

    private void FindTestManager()
    {
        testManager =
            GetComponentInParent<LLMTestManager>();
    }

    // -----------------------------------------
    // Keyboard Input
    // -----------------------------------------

    private void Update()
    {
        if (EventSystem.current != null)
        {
            GameObject selected =
                EventSystem.current.currentSelectedGameObject;

            if (selected != null &&
                selected.GetComponentInParent<TMP_InputField>()
                    != null)
            {
                return;
            }
        }

        if (!TesterSequenceRunner.IsRunning && Input.GetKeyDown(startKey) && !IsRunning)
        {
            StartExperiment();
        }

        if (Input.GetKeyDown(cancelKey) && IsRunning)
        {
            cancelRequested = true;

            SetStatus(
                "Cancelling after current request..."
            );
        }
    }

    // -----------------------------------------
    // Experiment Initialization
    // -----------------------------------------

    internal void RequestCancel()
    {
        cancelRequested = true;
    }

    public void StartExperiment()
    {
        if (IsRunning)
            return;

        if (testManager == null)
            FindTestManager();

        if (testManager == null)
        {
            Debug.LogError(
                "AppleSideTester: " +
                "Parent LLMTestManager is missing."
            );
            return;
        }

        if (appleSet == null)
        {
            Debug.LogError(
                "AppleSideTester: Apple Set is missing."
            );
            return;
        }

        if (agentViewPoint == null)
        {
            Debug.LogError(
                "AppleSideTester: Agent View Point is missing."
            );
            return;
        }

        if (!appleSet.gameObject.activeInHierarchy)
        {
            Debug.LogError(
                "AppleSideTester: Apple Set is inactive."
            );
            return;
        }

        if (!testManager.IsReady())
            return;

        if (trialsPerCase < 1)
        {
            Debug.LogError(
                "AppleSideTester: Trials Per Case must be >= 1."
            );
            return;
        }

        CollectApples();

        if (allApples.Count < caseCount)
        {
            Debug.LogError(
                "AppleSideTester: Need at least " +
                caseCount + " apples. Found " +
                allApples.Count + "."
            );
            return;
        }

        // Temporarily deactivate all apples while
        // checking candidates, so one apple does
        // not obstruct another apple's raycast.
        List<Transform> candidates;

        try
        {
            DeactivateAllApples();

            Physics.SyncTransforms();

            candidates = GetValidCandidates();
        }
        finally
        {
            RestoreAppleStates();
        }

        if (candidates.Count < caseCount)
        {
            Debug.LogError(
                "AppleSideTester: Not enough visible apples. " +
                "Valid: " + candidates.Count +
                ", Required: " + caseCount + ". " +
                "Check FOV, occlusion and colliders."
            );

            return;
        }

        // Fisher-Yates random shuffle.
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);

            Transform temp = candidates[i];
            candidates[i] = candidates[j];
            candidates[j] = temp;
        }

        selectedApples.Clear();

        // Always select exactly 10 different apples.
        for (int i = 0; i < caseCount; i++)
        {
            selectedApples.Add(candidates[i]);
        }

        // Each run gets its own capture folder.
        try
        {
            runFolder = testManager.CreateRunFolder(
                TesterName,
                out runId
            );

            resultSheet = testManager.OpenResultSheet(
                "SideTester",
                ResultHeaders
            );
        }
        catch (Exception ex)
        {
            Debug.LogError(
                "AppleSideTester: " +
                "Result storage initialization failed.\n" +
                ex.Message
            );

            return;
        }

        cancelRequested = false;
        experimentFailed = false;

        completedTrials = 0;
        trialStats = default;
        totalTrials = caseCount * trialsPerCase;

        IsRunning = true;

        StartCoroutine(RunExperiment());
    }

    // -----------------------------------------
    // Collect Apples
    // -----------------------------------------

    private void CollectApples()
    {
        allApples.Clear();
        originalActiveStates.Clear();

        // Only direct children named Apple...
        for (int i = 0; i < appleSet.childCount; i++)
        {
            Transform child = appleSet.GetChild(i);

            if (!child.name.StartsWith(
                "Apple",
                StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            allApples.Add(child);

            originalActiveStates.Add(
                child.gameObject.activeSelf
            );
        }
    }

    // -----------------------------------------
    // Candidate Selection
    // -----------------------------------------

    private List<Transform> GetValidCandidates()
    {
        List<Transform> candidates =
            new List<Transform>();

        int rejectedByFOV = 0;
        int rejectedByOcclusion = 0;
        int rejectedByCenter = 0;

        foreach (Transform apple in allApples)
        {
            if (apple == null)
                continue;

            Vector3 center = GetObjectCenter(apple);

            Vector3 direction =
                center - agentViewPoint.position;

            if (direction.sqrMagnitude < 0.000001f)
                continue;

            Vector3 localDirection =
                agentViewPoint.InverseTransformDirection(
                    direction.normalized
                );

            // Exclude objects near the central line.
            if (Mathf.Abs(localDirection.x)
                <= centerTolerance)
            {
                rejectedByCenter++;
                continue;
            }

            // FOV filtering.
            if (requireWithinFieldOfView &&
                !IsWithinFieldOfView(center))
            {
                rejectedByFOV++;
                continue;
            }

            // Occlusion filtering.
            if (requireNotOccluded &&
                !IsAppleVisible(apple))
            {
                rejectedByOcclusion++;
                continue;
            }

            candidates.Add(apple);
        }

        Debug.Log(
            "[AppleSideTester] Candidate check:\n" +
            "Total: " + allApples.Count + "\n" +
            "Valid: " + candidates.Count + "\n" +
            "Outside FOV: " + rejectedByFOV + "\n" +
            "Occluded: " + rejectedByOcclusion + "\n" +
            "Near center: " + rejectedByCenter
        );

        return candidates;
    }

    // -----------------------------------------
    // Field of View Test
    // -----------------------------------------

    private bool IsWithinFieldOfView(
        Vector3 worldPosition)
    {
        Vector3 direction =
            worldPosition - agentViewPoint.position;

        if (direction.sqrMagnitude < 0.000001f)
            return false;

        Vector3 localDirection =
            agentViewPoint.InverseTransformDirection(
                direction.normalized
            );

        float longitude =
            Mathf.Atan2(
                localDirection.x,
                localDirection.z
            ) * Mathf.Rad2Deg;

        float latitude =
            Mathf.Asin(
                Mathf.Clamp(
                    localDirection.y,
                    -1f,
                    1f
                )
            ) * Mathf.Rad2Deg;

        return
            Mathf.Abs(longitude)
                <= horizontalFOV * 0.5f &&
            latitude <= topFOV &&
            latitude >= -bottomFOV;
    }

    // -----------------------------------------
    // Occlusion Check
    // -----------------------------------------

    private bool IsAppleVisible(Transform apple)
    {
        Vector3 origin = agentViewPoint.position;

        Bounds bounds;

        if (!TryGetObjectBounds(apple, out bounds))
        {
            // Without a renderer, use transform position.
            return IsPointUnobstructed(
                origin,
                apple.position
            );
        }

        Vector3 center = bounds.center;
        Vector3 extent = bounds.extents * 0.7f;

        // Center + 6 surrounding points.
        Vector3[] samplePoints =
        {
            center,

            center + Vector3.right * extent.x,
            center - Vector3.right * extent.x,

            center + Vector3.up * extent.y,
            center - Vector3.up * extent.y,

            center + Vector3.forward * extent.z,
            center - Vector3.forward * extent.z
        };

        // At least one unobstructed sample
        // means the apple is potentially visible.
        foreach (Vector3 point in samplePoints)
        {
            // Each visible point should be in FOV
            // if FOV filtering is enabled.
            if (requireWithinFieldOfView &&
                !IsWithinFieldOfView(point))
            {
                continue;
            }

            if (IsPointUnobstructed(origin, point))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsPointUnobstructed(
        Vector3 origin,
        Vector3 target)
    {
        Vector3 direction = target - origin;

        float distance = direction.magnitude;

        if (distance <= 0.0001f)
            return false;

        float rayDistance =
            Mathf.Max(0f, distance - raycastMargin);

        if (rayDistance <= 0f)
            return true;

        // During candidate selection all apples
        // are inactive. Thus their colliders
        // cannot interfere with this test.
        bool hitObstacle = Physics.Raycast(
            origin,
            direction / distance,
            rayDistance,
            occluderLayers,
            QueryTriggerInteraction.Ignore
        );

        return !hitObstacle;
    }

    // -----------------------------------------
    // Bounds Helpers
    // -----------------------------------------

    private bool TryGetObjectBounds(
        Transform obj,
        out Bounds result)
    {
        Renderer[] renderers =
            obj.GetComponentsInChildren<Renderer>(true);

        if (renderers.Length == 0)
        {
            result = new Bounds();
            return false;
        }

        result = renderers[0].bounds;

        for (int i = 1; i < renderers.Length; i++)
        {
            result.Encapsulate(
                renderers[i].bounds
            );
        }

        return true;
    }

    private Vector3 GetObjectCenter(Transform obj)
    {
        Bounds bounds;

        if (TryGetObjectBounds(obj, out bounds))
            return bounds.center;

        return obj.position;
    }

    // -----------------------------------------
    // Main Experiment
    // -----------------------------------------

    private IEnumerator RunExperiment()
    {
        string fixedQuestionPrompt =
            questionPrompt ?? "";

        string fixedModel = testManager.model;

        DeactivateAllApples();

        for (int caseIndex = 0;
             caseIndex < selectedApples.Count &&
             !cancelRequested;
             caseIndex++)
        {
            // Ensure only ONE apple is active.
            DeactivateAllApples();

            Transform selectedApple =
                selectedApples[caseIndex];

            if (selectedApple == null)
            {
                experimentFailed = true;
                break;
            }

            selectedApple.gameObject.SetActive(true);

            Physics.SyncTransforms();

            yield return new WaitForSeconds(
                settleSeconds
            );

            yield return testManager.WaitForHeadToSettle(() => cancelRequested);

            if (cancelRequested)
                break;

            // Keep the angle in agent space for the result sheet.
            Vector3 center =
                GetObjectCenter(selectedApple);

            Vector3 direction =
                center - agentViewPoint.position;

            Vector3 localDirection =
                agentViewPoint.InverseTransformDirection(
                    direction.normalized
                );

            string groundTruth =
                selectedApple.CompareTag(LeftTag)
                    ? "Left"
                    : "Right";

            float horizontalAngle =
                Mathf.Atan2(
                    localDirection.x,
                    localDirection.z
                ) * Mathf.Rad2Deg;

            // One PNG for each case.
            byte[] imagePng =
                testManager.CaptureImage();

            if (imagePng == null ||
                imagePng.Length == 0)
            {
                trialStats.RecordErrors(trialsPerCase);
                Debug.LogError(
                    "AppleSideTester: Image capture failed."
                );

                experimentFailed = true;
                break;
            }

            int caseNumber = caseIndex + 1;
            int appleIndex =
                selectedApple.GetSiblingIndex();

            string imageFile = "";

            if (saveCaseImages)
            {
                imageFile =
                    $"case_{caseNumber:D2}_apple_{appleIndex:D3}.png";

                try
                {
                    File.WriteAllBytes(
                        Path.Combine(
                            runFolder,
                            imageFile
                        ),
                        imagePng
                    );
                }
                catch (Exception ex)
                {
                    Debug.LogError(
                        "AppleSideTester: PNG save failed.\n" +
                        ex.Message
                    );

                    experimentFailed = true;
                    break;
                }
            }

            // Ask 10 independent questions per case.
            for (int trial = 1;
                 trial <= trialsPerCase &&
                 !cancelRequested;
                 trial++)
            {
                string prompt =
                    fixedQuestionPrompt
                    .Replace(
                        "{case}",
                        caseNumber.ToString()
                    )
                    .Replace(
                        "{trial}",
                        trial.ToString()
                    );

                SetStatus(
                    $"Case: {caseNumber}/{caseCount}\n" +
                    $"Trial: {trial}/{trialsPerCase}\n" +
                    $"Completed: {completedTrials}/{totalTrials}"
                );

                string answer = "";
                string error = "";
                string requestSystemPrompt = "";

                yield return StartCoroutine(
                    testManager.AskLLM(
                        prompt,
                        imagePng,
                        (result, requestError, appliedSystemPrompt) =>
                        {
                            requestSystemPrompt = appliedSystemPrompt;
                            answer = result;
                            error = requestError;
                        }
                    )
                );

                string status =
                    string.IsNullOrEmpty(error)
                        ? "OK"
                        : error;

                string isCorrect = string.IsNullOrEmpty(error)
                    ? (string.Equals(answer?.Trim(), groundTruth,
                        StringComparison.OrdinalIgnoreCase) ? "TRUE" : "FALSE")
                    : "";

                try
                {
                    resultSheet.Append(
                        runId,
                        DateTime.Now.ToString("o"),
                        caseNumber.ToString(),
                        selectedApple.name,
                        appleIndex.ToString(),
                        trial.ToString(),
                        fixedModel,
                        groundTruth,
                        horizontalAngle.ToString(
                            "F3",
                            CultureInfo.InvariantCulture
                        ),
                        requestSystemPrompt,
                        prompt,
                        answer,
                        status,
                        testManager.GetRelativeImagePath(runFolder, imageFile),
                        isCorrect,
                        "TRIAL", "", "", "", ""
                    );
                }
                catch (Exception ex)
                {
                    Debug.LogError(
                        "AppleSideTester: Workbook save failed.\n" +
                        ex.Message
                    );

                    experimentFailed = true;
                    break;
                }

                trialStats.RecordResponse(status == "OK", isCorrect == "TRUE");
                completedTrials++;

                Debug.Log(
                    "[AppleSideTester] " +
                    $"Case={caseNumber}, " +
                    $"Apple={selectedApple.name}, " +
                    $"Trial={trial}, " +
                    $"Truth={groundTruth}, " +
                    $"Answer={answer}, " +
                    $"Status={status}"
                );

                // Stop after an API failure.
                if (status != "OK")
                {
                    experimentFailed = true;
                    break;
                }
            }

            if (experimentFailed)
                break;
        }

        testManager.AppendResultSummary(resultSheet, runId, trialStats);

        RestoreAppleStates();

        IsRunning = false;

        string finalStatus =
            cancelRequested
                ? "Cancelled"
                : experimentFailed
                    ? "Stopped: Error"
                    : "Finished";

        SetStatus(
            "Apple Side Test " + finalStatus +
            "\nCompleted: " +
            completedTrials + "/" + totalTrials
        );

        Debug.Log(
            "AppleSideTester " + finalStatus + "\n" +
            "Workbook: " + resultSheet.FilePath + "\n" +
            "Images: " + runFolder
        );
    }

    // -----------------------------------------
    // Apple Active States
    // -----------------------------------------

    private void DeactivateAllApples()
    {
        foreach (Transform apple in allApples)
        {
            if (apple != null)
            {
                apple.gameObject.SetActive(false);
            }
        }
    }

    private void RestoreAppleStates()
    {
        for (int i = 0; i < allApples.Count; i++)
        {
            if (allApples[i] != null &&
                i < originalActiveStates.Count)
            {
                allApples[i].gameObject.SetActive(
                    originalActiveStates[i]
                );
            }
        }
    }

    // -----------------------------------------
    // UI
    // -----------------------------------------

    private void SetStatus(string message)
    {
        if (statusText != null)
        {
            statusText.text = message;
        }
    }

    // -----------------------------------------
    // Cleanup
    // -----------------------------------------

    private void OnDisable()
    {
        if (!IsRunning)
            return;

        cancelRequested = true;

        StopAllCoroutines();
        testManager.AppendResultSummary(resultSheet, runId, trialStats);
        RestoreAppleStates();

        IsRunning = false;
    }
}

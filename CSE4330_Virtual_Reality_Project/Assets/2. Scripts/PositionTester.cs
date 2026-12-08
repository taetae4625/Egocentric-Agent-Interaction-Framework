
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class PositionTester : MonoBehaviour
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

    [Header("Occlusion Check")]
    public bool requireNotOccluded = true;
    public LayerMask occluderLayers = ~0;

    [Min(0f)]
    public float raycastMargin = 0.02f;

    [Header("Experiment Prompts")]
    [TextArea(3, 8)]
    public string questionPrompt =
        "Is the apple above or below the table?\n" +
        "Answer only Above, Below, or Unknown.";

    [Header("Controls")]
    public KeyCode startKey = KeyCode.F6;
    public KeyCode cancelKey = KeyCode.F9;

    [Header("Results")]
    public bool saveCaseImages = true;

    public bool IsRunning { get; private set; }

    private const string TesterName = "PositionTester";
    private const string OnTableLayerName = "OnTable";

    private static readonly string[] ResultHeaders =
    {
        "run_id",
        "timestamp",
        "case",
        "apple_index",
        "trial",
        "model",
        "response",
        "raw_response",
        "status",
        "system_prompt",
        "question_prompt",
        "image_file",
        "ground_truth",
        "is_correct",
        "record_type",
        "correct_count",
        "valid_responses",
        "errors",
        "accuracy_pct"
    };

    private LLMTestManager manager;

    private readonly List<Transform> allApples =
        new List<Transform>();

    private readonly List<bool> originalStates =
        new List<bool>();

    private readonly List<Transform> selectedApples =
        new List<Transform>();

    private bool cancelRequested;
    private bool failed;

    private int completedTrials;
    private LLMTestManager.TrialStats trialStats;

    private string runId;
    private string runFolder;
    private TestResultsWorkbook resultSheet;

    // -----------------------------------------
    // Initialization
    // -----------------------------------------

    private void Awake()
    {
        manager = GetComponentInParent<LLMTestManager>();
    }

    private void Update()
    {
        if (IsInputFocused())
            return;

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

    private bool IsInputFocused()
    {
        if (EventSystem.current == null)
            return false;

        GameObject selected =
            EventSystem.current.currentSelectedGameObject;

        return selected != null &&
            selected.GetComponentInParent<TMP_InputField>() != null;
    }

    // -----------------------------------------
    // Start Experiment
    // -----------------------------------------

    internal void RequestCancel()
    {
        cancelRequested = true;
    }

    public void StartExperiment()
    {
        if (IsRunning)
            return;

        if (manager == null)
        {
            manager =
                GetComponentInParent<LLMTestManager>();
        }

        if (manager == null)
        {
            Debug.LogError(
                "PositionTester: LLMTestManager missing."
            );
            return;
        }

        if (appleSet == null || agentViewPoint == null)
        {
            Debug.LogError(
                "PositionTester: Assign Apple Set " +
                "and Agent View Point."
            );
            return;
        }

        if (!appleSet.gameObject.activeInHierarchy)
        {
            Debug.LogError(
                "PositionTester: Apple Set is inactive."
            );
            return;
        }

        int onTableLayer = LayerMask.NameToLayer(OnTableLayerName);
        if (onTableLayer < 0)
        {
            Debug.LogError("PositionTester: OnTable layer is missing.");
            return;
        }

        if (!manager.IsReady())
            return;

        if (caseCount < 1 || trialsPerCase < 1)
        {
            Debug.LogError(
                "PositionTester: Invalid experiment settings."
            );
            return;
        }

        CollectApples();

        List<Transform> candidates;

        // Hide apples temporarily so they do not
        // interfere with each other's raycasts.
        try
        {
            DeactivateAllApples();
            Physics.SyncTransforms();

            candidates = GetValidCandidates();
        }
        finally
        {
            RestoreAppleStates();
            Physics.SyncTransforms();
        }

        if (candidates.Count < caseCount)
        {
            Debug.LogError(
                "PositionTester: Not enough valid apples. " +
                $"Found {candidates.Count}, need {caseCount}. " +
                "Check FOV and occlusion settings."
            );
            return;
        }

        // Fisher-Yates shuffle.
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);

            Transform temp = candidates[i];
            candidates[i] = candidates[j];
            candidates[j] = temp;
        }

        selectedApples.Clear();

        // Choose different apples without replacement.
        for (int i = 0; i < caseCount; i++)
        {
            selectedApples.Add(candidates[i]);
        }

        // Each run has its own results.csv.
        try
        {
            runFolder = manager.CreateRunFolder(
                TesterName,
                out runId
            );

            resultSheet = manager.OpenResultSheet(
                "PositionTester",
                ResultHeaders
            );
        }
        catch (Exception ex)
        {
            Debug.LogError(
                "PositionTester: Result initialization failed.\n" +
                ex.Message
            );
            return;
        }

        completedTrials = 0;
        trialStats = default;
        cancelRequested = false;
        failed = false;

        IsRunning = true;

        StartCoroutine(RunExperiment(onTableLayer));
    }

    // -----------------------------------------
    // Collect Apples
    // -----------------------------------------

    private void CollectApples()
    {
        allApples.Clear();
        originalStates.Clear();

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

            originalStates.Add(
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

        int outsideFOV = 0;
        int occluded = 0;
        int missingRenderer = 0;

        foreach (Transform apple in allApples)
        {
            if (apple == null)
                continue;

            Bounds bounds;

            if (!TryGetBounds(apple, out bounds))
            {
                missingRenderer++;
                continue;
            }

            if (requireWithinFieldOfView &&
                !IsWithinFOV(bounds.center))
            {
                outsideFOV++;
                continue;
            }

            if (requireNotOccluded &&
                !IsAppleVisible(bounds))
            {
                occluded++;
                continue;
            }

            candidates.Add(apple);
        }

        Debug.Log(
            "[PositionTester] Candidate Check\n" +
            $"Total: {allApples.Count}\n" +
            $"Valid: {candidates.Count}\n" +
            $"Outside FOV: {outsideFOV}\n" +
            $"Occluded: {occluded}\n" +
            $"Missing Renderer: {missingRenderer}"
        );

        return candidates;
    }

    // -----------------------------------------
    // FOV Check
    // -----------------------------------------

    private bool IsWithinFOV(Vector3 point)
    {
        Vector3 delta =
            point - agentViewPoint.position;

        if (delta.sqrMagnitude < 0.000001f)
            return false;

        Vector3 local =
            agentViewPoint.InverseTransformDirection(
                delta.normalized
            );

        float longitude =
            Mathf.Atan2(
                local.x,
                local.z
            ) * Mathf.Rad2Deg;

        float latitude =
            Mathf.Asin(
                Mathf.Clamp(local.y, -1f, 1f)
            ) * Mathf.Rad2Deg;

        return
            Mathf.Abs(longitude) <= horizontalFOV * 0.5f &&
            latitude <= topFOV &&
            latitude >= -bottomFOV;
    }

    // -----------------------------------------
    // Occlusion Check
    // -----------------------------------------

    private bool IsAppleVisible(Bounds bounds)
    {
        Vector3 center = bounds.center;
        Vector3 e = bounds.extents * 0.7f;

        Vector3[] samplePoints =
        {
            center,

            center + Vector3.right * e.x,
            center - Vector3.right * e.x,

            center + Vector3.up * e.y,
            center - Vector3.up * e.y,

            center + Vector3.forward * e.z,
            center - Vector3.forward * e.z
        };

        foreach (Vector3 point in samplePoints)
        {
            if (requireWithinFieldOfView &&
                !IsWithinFOV(point))
            {
                continue;
            }

            Vector3 delta =
                point - agentViewPoint.position;

            float distance = delta.magnitude;

            if (distance < 0.0001f)
                continue;

            float rayDistance = Mathf.Max(
                0f,
                distance - raycastMargin
            );

            bool blocked =
                rayDistance > 0f &&
                Physics.Raycast(
                    agentViewPoint.position,
                    delta / distance,
                    rayDistance,
                    occluderLayers,
                    QueryTriggerInteraction.Ignore
                );

            if (!blocked)
            {
                return true;
            }
        }

        return false;
    }

    // -----------------------------------------
    // Bounds Helper
    // -----------------------------------------

    private bool TryGetBounds(
        Transform obj,
        out Bounds bounds)
    {
        Renderer[] renderers =
            obj.GetComponentsInChildren<Renderer>(true);

        if (renderers.Length == 0)
        {
            bounds = new Bounds();
            return false;
        }

        bounds = renderers[0].bounds;

        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(
                renderers[i].bounds
            );
        }

        return true;
    }

    // -----------------------------------------
    // Response Parsing
    // -----------------------------------------

    private string ParseResponse(string response)
    {
        if (string.IsNullOrWhiteSpace(response))
            return "Unknown";

        string normalized = response.Trim().Trim(
            ' ', '\t', '\r', '\n',
            '.', '!', '?', '"', '\''
        );

        if (normalized.Equals(
            "Above",
            StringComparison.OrdinalIgnoreCase))
        {
            return "Above";
        }

        if (normalized.Equals(
            "Below",
            StringComparison.OrdinalIgnoreCase))
        {
            return "Below";
        }

        if (normalized.Equals(
            "Unknown",
            StringComparison.OrdinalIgnoreCase))
        {
            return "Unknown";
        }

        return "InvalidResponse";
    }

    // -----------------------------------------
    // Experiment
    // -----------------------------------------

    private IEnumerator RunExperiment(int onTableLayer)
    {
        string fixedQuestion = questionPrompt ?? "";
        string fixedModel = manager.model;

        DeactivateAllApples();
        Physics.SyncTransforms();

        for (int caseIndex = 0;
             caseIndex < selectedApples.Count &&
             !cancelRequested;
             caseIndex++)
        {
            // Only one apple active at a time.
            DeactivateAllApples();

            Transform apple = selectedApples[caseIndex];

            if (apple == null)
            {
                failed = true;
                break;
            }

            string groundTruth = apple.gameObject.layer == onTableLayer
                ? "Above"
                : "Below";

            apple.gameObject.SetActive(true);
            Physics.SyncTransforms();

            yield return new WaitForSeconds(
                settleSeconds
            );

            yield return manager.WaitForHeadToSettle(() => cancelRequested);

            if (cancelRequested)
                break;

            int caseNumber = caseIndex + 1;

            // Capture one image per case.
            byte[] imagePng = manager.CaptureImage();

            if (imagePng == null ||
                imagePng.Length == 0)
            {
                trialStats.RecordErrors(trialsPerCase);
                Debug.LogError(
                    "PositionTester: Image capture failed."
                );

                failed = true;
                break;
            }

            string imageFile = "";

            if (saveCaseImages)
            {
                imageFile =
                    $"case_{caseNumber:D2}_apple_" +
                    $"{apple.GetSiblingIndex():D3}.png";

                try
                {
                    File.WriteAllBytes(
                        Path.Combine(runFolder, imageFile),
                        imagePng
                    );
                }
                catch (Exception ex)
                {
                    Debug.LogError(
                        "PositionTester: PNG save failed.\n" +
                        ex.Message
                    );

                    failed = true;
                    break;
                }
            }

            // Independent API calls using same image.
            for (int trial = 1;
                 trial <= trialsPerCase &&
                 !cancelRequested;
                 trial++)
            {
                string actualPrompt = fixedQuestion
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
                    $"Completed: {completedTrials}/" +
                    $"{caseCount * trialsPerCase}"
                );

                string rawResponse = "";
                string error = "";
                string requestSystemPrompt = "";

                yield return StartCoroutine(
                    manager.AskLLM(
                        actualPrompt,
                        imagePng,
                        (answer, requestError, appliedSystemPrompt) =>
                        {
                            requestSystemPrompt = appliedSystemPrompt;
                            rawResponse = answer;
                            error = requestError;
                        }
                    )
                );

                string response =
                    ParseResponse(rawResponse);

                string status =
                    string.IsNullOrEmpty(error)
                        ? "OK"
                        : error;

                string isCorrect = status == "OK"
                    ? (response == groundTruth ? "TRUE" : "FALSE")
                    : "";

                try
                {
                    resultSheet.Append(
                        runId,
                        DateTime.Now.ToString("o"),
                        caseNumber.ToString(),
                        apple.GetSiblingIndex().ToString(),
                        trial.ToString(),
                        fixedModel,
                        response,
                        rawResponse,
                        status,
                        requestSystemPrompt,
                        actualPrompt,
                        manager.GetRelativeImagePath(runFolder, imageFile),
                        groundTruth,
                        isCorrect,
                        "TRIAL", "", "", "", ""
                    );
                }
                catch (Exception ex)
                {
                    Debug.LogError(
                        "PositionTester: Workbook save failed.\n" +
                        ex.Message
                    );

                    failed = true;
                    break;
                }

                trialStats.RecordResponse(status == "OK", isCorrect == "TRUE");
                completedTrials++;

                Debug.Log(
                    "[PositionTester] " +
                    $"Case={caseNumber}, " +
                    $"Trial={trial}, " +
                    $"Response={response}, " +
                    $"Status={status}"
                );

                if (status != "OK")
                {
                    failed = true;
                    break;
                }
            }

            if (failed)
                break;
        }

        manager.AppendResultSummary(resultSheet, runId, trialStats);

        RestoreAppleStates();
        Physics.SyncTransforms();

        IsRunning = false;

        string finalStatus =
            cancelRequested
                ? "Cancelled"
                : failed
                    ? "Stopped: Error"
                    : "Finished";

        SetStatus(
            $"Position Test {finalStatus}\n" +
            $"Completed: {completedTrials}/" +
            $"{caseCount * trialsPerCase}"
        );

        Debug.Log(
            $"PositionTester {finalStatus}\n" +
            $"Workbook: {resultSheet.FilePath}\n" +
            $"Images: {runFolder}"
        );
    }

    // -----------------------------------------
    // Apple Activation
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
                i < originalStates.Count)
            {
                allApples[i].gameObject.SetActive(
                    originalStates[i]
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

        manager.AppendResultSummary(resultSheet, runId, trialStats);
        RestoreAppleStates();
        Physics.SyncTransforms();

        IsRunning = false;
    }
}

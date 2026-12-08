
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class DistanceTester : MonoBehaviour
{
    [Header("References")]
    public Transform ballSet;
    public Transform agentViewCamera;
    public TMP_Text statusText;

    [Header("Experiment Settings")]
    [Min(1)]
    public int caseCount = 10;

    [Min(1)]
    public int trialsPerCase = 10;

    [Min(0f)]
    public float settleSeconds = 0.25f;

    [Tooltip(
        "Minimum difference between any two ball distances."
    )]
    [Min(0f)]
    public float minDistanceGap = 0.05f;

    [Header("Field of View")]
    public bool requireWithinFieldOfView = false;

    public float horizontalFOV = 200f;
    public float topFOV = 60f;
    public float bottomFOV = 75f;

    [Header("Experiment Prompts")]
    [TextArea(3, 8)]
    public string questionPrompt =
        "Arrange the red, green, and blue balls " +
        "in order of distance from the observer, " +
        "from nearest to farthest.\n" +
        "Answer with only the three colors " +
        "separated by commas, or Unknown.";

    [Header("Controls")]
    public KeyCode startKey = KeyCode.F4;
    public KeyCode cancelKey = KeyCode.F9;

    [Header("Results")]
    public bool saveCaseImages = true;

    public bool IsRunning { get; private set; }

    private const string TesterName = "DistanceTester";

    private static readonly string[] ResultHeaders =
    {
        "run_id",
        "timestamp",
        "case",
        "trial",
        "ground_truth",
        "response",
        "raw_response",
        "is_correct",
        "status",
        "model",
        "red_distance",
        "green_distance",
        "blue_distance",
        "red_ball_index",
        "green_ball_index",
        "blue_ball_index",
        "system_prompt",
        "question_prompt",
        "image_file",
        "record_type",
        "correct_count",
        "valid_responses",
        "errors",
        "accuracy_pct"
    };

    private class BallCase
    {
        public Transform red;
        public Transform green;
        public Transform blue;

        public float redDistance;
        public float greenDistance;
        public float blueDistance;

        public string groundTruth;
    }

    private class BallDistance
    {
        public string color;
        public float distance;
    }

    private LLMTestManager manager;

    private readonly List<Transform> allBalls =
        new List<Transform>();

    private readonly List<bool> originalStates =
        new List<bool>();

    private readonly List<Transform> redBalls =
        new List<Transform>();

    private readonly List<Transform> greenBalls =
        new List<Transform>();

    private readonly List<Transform> blueBalls =
        new List<Transform>();

    private readonly List<BallCase> selectedCases =
        new List<BallCase>();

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
                "DistanceTester: LLMTestManager missing."
            );
            return;
        }

        if (ballSet == null || agentViewCamera == null)
        {
            Debug.LogError(
                "DistanceTester: Assign Ball Set " +
                "and Agent View Point."
            );
            return;
        }

        if (!ballSet.gameObject.activeInHierarchy)
        {
            Debug.LogError(
                "DistanceTester: Ball Set is inactive."
            );
            return;
        }

        if (!manager.IsReady())
            return;

        if (caseCount < 1 || trialsPerCase < 1)
        {
            Debug.LogError(
                "DistanceTester: Invalid experiment settings."
            );
            return;
        }

        CollectBalls();

        if (redBalls.Count == 0 ||
            greenBalls.Count == 0 ||
            blueBalls.Count == 0)
        {
            Debug.LogError(
                "DistanceTester: Need at least one " +
                "Red Ball, Green Ball and Blue Ball."
            );
            return;
        }

        // Generate all valid RGB combinations.
        List<BallCase> candidates =
            GenerateValidCases();

        if (candidates.Count < caseCount)
        {
            Debug.LogError(
                "DistanceTester: Not enough valid cases. " +
                $"Found {candidates.Count}, need {caseCount}. " +
                "Check ball positions, distance gaps " +
                "and FOV settings."
            );
            return;
        }

        Shuffle(candidates);

        selectedCases.Clear();

        for (int i = 0; i < caseCount; i++)
        {
            selectedCases.Add(candidates[i]);
        }

        // Create a capture folder and open the tester sheet.
        try
        {
            runFolder = manager.CreateRunFolder(
                TesterName,
                out runId
            );

            resultSheet = manager.OpenResultSheet(
                "DistanceTester",
                ResultHeaders
            );
        }
        catch (Exception ex)
        {
            Debug.LogError(
                "DistanceTester: Result initialization failed.\n" +
                ex.Message
            );
            return;
        }

        completedTrials = 0;
        trialStats = default;
        cancelRequested = false;
        failed = false;

        IsRunning = true;

        StartCoroutine(RunExperiment());
    }

    // -----------------------------------------
    // Collect Balls
    // -----------------------------------------

    private void CollectBalls()
    {
        allBalls.Clear();
        originalStates.Clear();

        redBalls.Clear();
        greenBalls.Clear();
        blueBalls.Clear();

        for (int i = 0; i < ballSet.childCount; i++)
        {
            Transform child = ballSet.GetChild(i);

            string name = child.name;

            bool isRed = name.StartsWith(
                "Red Ball",
                StringComparison.OrdinalIgnoreCase
            );

            bool isGreen = name.StartsWith(
                "Green Ball",
                StringComparison.OrdinalIgnoreCase
            );

            bool isBlue = name.StartsWith(
                "Blue Ball",
                StringComparison.OrdinalIgnoreCase
            );

            if (!isRed && !isGreen && !isBlue)
                continue;

            allBalls.Add(child);

            originalStates.Add(
                child.gameObject.activeSelf
            );

            if (isRed)
                redBalls.Add(child);
            else if (isGreen)
                greenBalls.Add(child);
            else
                blueBalls.Add(child);
        }

        Debug.Log(
            "[DistanceTester] Ball collection\n" +
            $"Red: {redBalls.Count}\n" +
            $"Green: {greenBalls.Count}\n" +
            $"Blue: {blueBalls.Count}"
        );
    }

    // -----------------------------------------
    // Generate Valid RGB Combinations
    // -----------------------------------------

    private List<BallCase> GenerateValidCases()
    {
        List<BallCase> candidates =
            new List<BallCase>();

        foreach (Transform red in redBalls)
        {
            foreach (Transform green in greenBalls)
            {
                foreach (Transform blue in blueBalls)
                {
                    float redDistance = Vector3.Distance(
                        agentViewCamera.position,
                        red.position
                    );

                    float greenDistance = Vector3.Distance(
                        agentViewCamera.position,
                        green.position
                    );

                    float blueDistance = Vector3.Distance(
                        agentViewCamera.position,
                        blue.position
                    );

                    // Exclude ambiguous distance ties.
                    if (Mathf.Abs(
                        redDistance - greenDistance
                    ) < minDistanceGap)
                        continue;

                    if (Mathf.Abs(
                        redDistance - blueDistance
                    ) < minDistanceGap)
                        continue;

                    if (Mathf.Abs(
                        greenDistance - blueDistance
                    ) < minDistanceGap)
                        continue;

                    // Optional: all three ball centers
                    // must be inside the field of view.
                    if (requireWithinFieldOfView)
                    {
                        if (!IsWithinFOV(red.position) ||
                            !IsWithinFOV(green.position) ||
                            !IsWithinFOV(blue.position))
                        {
                            continue;
                        }
                    }

                    string groundTruth =
                        CalculateDistanceOrder(
                            redDistance,
                            greenDistance,
                            blueDistance
                        );

                    candidates.Add(new BallCase
                    {
                        red = red,
                        green = green,
                        blue = blue,

                        redDistance = redDistance,
                        greenDistance = greenDistance,
                        blueDistance = blueDistance,

                        groundTruth = groundTruth
                    });
                }
            }
        }

        Debug.Log(
            "[DistanceTester] Valid combinations: " +
            candidates.Count
        );

        return candidates;
    }

    // -----------------------------------------
    // Ground Truth
    // -----------------------------------------

    private string CalculateDistanceOrder(
        float redDistance,
        float greenDistance,
        float blueDistance)
    {
        List<BallDistance> distances =
            new List<BallDistance>
            {
                new BallDistance
                {
                    color = "Red",
                    distance = redDistance
                },
                new BallDistance
                {
                    color = "Green",
                    distance = greenDistance
                },
                new BallDistance
                {
                    color = "Blue",
                    distance = blueDistance
                }
            };

        distances.Sort(
            (a, b) => a.distance.CompareTo(b.distance)
        );

        return string.Join(
            ", ",
            new string[]
            {
                distances[0].color,
                distances[1].color,
                distances[2].color
            }
        );
    }

    // -----------------------------------------
    // Field of View
    // -----------------------------------------

    private bool IsWithinFOV(Vector3 point)
    {
        Vector3 delta =
            point - agentViewCamera.position;

        if (delta.sqrMagnitude < 0.000001f)
            return false;

        Vector3 local =
            agentViewCamera.InverseTransformDirection(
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
    // Shuffle
    // -----------------------------------------

    private void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(
                0,
                i + 1
            );

            T temp = list[i];
            list[i] = list[j];
            list[j] = temp;
        }
    }

    // -----------------------------------------
    // Parse LLM Response
    // -----------------------------------------

    private string ParseResponse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "Unknown";

        string text = raw.Trim().Trim(
            ' ', '\t', '\r', '\n',
            '.', '!', '?', '"', '\''
        );

        if (text.Equals(
            "Unknown",
            StringComparison.OrdinalIgnoreCase))
        {
            return "Unknown";
        }

        // Expected: Red, Green, Blue
        string[] parts = text.Split(',');

        if (parts.Length != 3)
            return "InvalidResponse";

        string[] normalized = new string[3];

        HashSet<string> used =
            new HashSet<string>();

        for (int i = 0; i < 3; i++)
        {
            string color = parts[i].Trim();

            if (color.Equals(
                "Red",
                StringComparison.OrdinalIgnoreCase))
            {
                normalized[i] = "Red";
            }
            else if (color.Equals(
                "Green",
                StringComparison.OrdinalIgnoreCase))
            {
                normalized[i] = "Green";
            }
            else if (color.Equals(
                "Blue",
                StringComparison.OrdinalIgnoreCase))
            {
                normalized[i] = "Blue";
            }
            else
            {
                return "InvalidResponse";
            }

            // Each color must appear exactly once.
            if (!used.Add(normalized[i]))
                return "InvalidResponse";
        }

        return string.Join(", ", normalized);
    }

    // -----------------------------------------
    // Main Experiment
    // -----------------------------------------

    private IEnumerator RunExperiment()
    {
        string fixedQuestion = questionPrompt ?? "";
        string fixedModel = manager.model;

        DeactivateAllBalls();
        Physics.SyncTransforms();

        for (int caseIndex = 0;
             caseIndex < selectedCases.Count &&
             !cancelRequested;
             caseIndex++)
        {
            DeactivateAllBalls();

            BallCase testCase =
                selectedCases[caseIndex];

            if (testCase.red == null ||
                testCase.green == null ||
                testCase.blue == null)
            {
                failed = true;
                break;
            }

            // Exactly one ball per color.
            testCase.red.gameObject.SetActive(true);
            testCase.green.gameObject.SetActive(true);
            testCase.blue.gameObject.SetActive(true);

            Physics.SyncTransforms();

            yield return new WaitForSeconds(
                settleSeconds
            );

            yield return manager.WaitForHeadToSettle(() => cancelRequested);

            if (cancelRequested)
                break;

            int caseNumber = caseIndex + 1;

            // Capture once per case.
            byte[] imagePng = manager.CaptureImage();

            if (imagePng == null ||
                imagePng.Length == 0)
            {
                trialStats.RecordErrors(trialsPerCase);
                Debug.LogError(
                    "DistanceTester: Image capture failed."
                );

                failed = true;
                break;
            }

            string imageFile = "";

            if (saveCaseImages)
            {
                imageFile =
                    $"case_{caseNumber:D2}.png";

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
                        "DistanceTester: PNG save failed.\n" +
                        ex.Message
                    );

                    failed = true;
                    break;
                }
            }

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

                bool valid = status == "OK";
                bool correct = valid && response == testCase.groundTruth;
                string isCorrect = valid ? (correct ? "TRUE" : "FALSE") : "";

                try
                {
                    resultSheet.Append(
                        runId,
                        DateTime.Now.ToString("o"),
                        caseNumber.ToString(),
                        trial.ToString(),
                        testCase.groundTruth,
                        response,
                        rawResponse,
                        isCorrect,
                        status,
                        fixedModel,
                        FormatDistance(testCase.redDistance),
                        FormatDistance(testCase.greenDistance),
                        FormatDistance(testCase.blueDistance),
                        testCase.red.GetSiblingIndex().ToString(),
                        testCase.green.GetSiblingIndex().ToString(),
                        testCase.blue.GetSiblingIndex().ToString(),
                        requestSystemPrompt,
                        actualPrompt,
                        manager.GetRelativeImagePath(runFolder, imageFile),
                        "TRIAL", "", "", "", ""
                    );
                }
                catch (Exception ex)
                {
                    Debug.LogError(
                        "DistanceTester: Workbook save failed.\n" +
                        ex.Message
                    );

                    failed = true;
                    break;
                }

                trialStats.RecordResponse(valid, correct);
                completedTrials++;

                Debug.Log(
                    "[DistanceTester] " +
                    $"Case={caseNumber}, " +
                    $"Trial={trial}, " +
                    $"Truth={testCase.groundTruth}, " +
                    $"Answer={response}, " +
                    $"Correct={isCorrect}, " +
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

        RestoreBallStates();
        Physics.SyncTransforms();

        IsRunning = false;

        string finalStatus =
            cancelRequested
                ? "Cancelled"
                : failed
                    ? "Stopped: Error"
                    : "Finished";

        SetStatus(
            $"Distance Test {finalStatus}\n" +
            $"Completed: {completedTrials}/" +
            $"{caseCount * trialsPerCase}"
        );

        Debug.Log(
            $"DistanceTester {finalStatus}\n" +
            $"Workbook: {resultSheet.FilePath}\n" +
            $"Images: {runFolder}"
        );
    }

    private string FormatDistance(float value)
    {
        return value.ToString(
            "F4",
            CultureInfo.InvariantCulture
        );
    }

    // -----------------------------------------
    // Ball Activation
    // -----------------------------------------

    private void DeactivateAllBalls()
    {
        foreach (Transform ball in allBalls)
        {
            if (ball != null)
            {
                ball.gameObject.SetActive(false);
            }
        }
    }

    private void RestoreBallStates()
    {
        for (int i = 0; i < allBalls.Count; i++)
        {
            if (allBalls[i] != null &&
                i < originalStates.Count)
            {
                allBalls[i].gameObject.SetActive(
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
        RestoreBallStates();
        Physics.SyncTransforms();

        IsRunning = false;
    }
}

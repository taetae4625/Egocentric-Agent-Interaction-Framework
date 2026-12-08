
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class ObjectCountTester : MonoBehaviour
{
    [Header("References")]
    public Transform appleSet;
    public TMP_Text statusText;

    [Header("Experiment Settings")]
    [Min(1)]
    public int caseCount = 10;

    [Min(1)]
    public int trialsPerCase = 10;

    [Range(1, 5)]
    public int minAppleCount = 1;

    [Range(1, 5)]
    public int maxAppleCount = 5;

    [Min(0f)]
    public float settleSeconds = 0.25f;

    [Header("Experiment Prompts")]
    [TextArea(3, 8)]
    public string questionPrompt =
        "How many apples are on the table?\n" +
        "Answer with only a single integer or Unknown.";

    [Header("Controls")]
    public KeyCode startKey = KeyCode.F5;
    public KeyCode cancelKey = KeyCode.F9;

    [Header("Results")]
    public bool saveCaseImages = true;

    public bool IsRunning { get; private set; }

    private const string TesterName =
        "ObjectCountTester";

    private const string AppleTag = "OnTable";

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
        "system_prompt",
        "question_prompt",
        "active_apples",
        "image_file",
        "record_type",
        "correct_count",
        "valid_responses",
        "errors",
        "accuracy_pct"
    };

    private class CountCase
    {
        public int count;
        public List<Transform> apples =
            new List<Transform>();
    }

    private LLMTestManager manager;

    private readonly List<Transform> allApples =
        new List<Transform>();

    private readonly List<bool> originalStates =
        new List<bool>();

    private readonly List<Transform> onTableApples =
        new List<Transform>();

    private readonly List<CountCase> selectedCases =
        new List<CountCase>();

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
        manager =
            GetComponentInParent<LLMTestManager>();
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
            selected.GetComponentInParent<TMP_InputField>()
                != null;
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
                "ObjectCountTester: " +
                "Parent LLMTestManager is missing."
            );
            return;
        }

        if (appleSet == null)
        {
            Debug.LogError(
                "ObjectCountTester: Apple Set is missing."
            );
            return;
        }

        if (!appleSet.gameObject.activeInHierarchy)
        {
            Debug.LogError(
                "ObjectCountTester: Apple Set is inactive."
            );
            return;
        }

        if (!manager.IsReady())
            return;

        if (caseCount < 1 || trialsPerCase < 1)
        {
            Debug.LogError(
                "ObjectCountTester: Invalid experiment counts."
            );
            return;
        }

        if (minAppleCount < 1 ||
            maxAppleCount > 5 ||
            minAppleCount > maxAppleCount)
        {
            Debug.LogError(
                "ObjectCountTester: " +
                "Check Min/Max Apple Count settings."
            );
            return;
        }

        if (!CollectApples())
            return;

        if (onTableApples.Count < maxAppleCount)
        {
            Debug.LogError(
                "ObjectCountTester: Not enough OnTable apples. " +
                $"Found {onTableApples.Count}, " +
                $"need {maxAppleCount}."
            );
            return;
        }

        GenerateCases();

        try
        {
            runFolder = manager.CreateRunFolder(
                TesterName,
                out runId
            );

            resultSheet = manager.OpenResultSheet(
                "CountTester",
                ResultHeaders
            );
        }
        catch (Exception ex)
        {
            Debug.LogError(
                "ObjectCountTester: " +
                "Result initialization failed.\n" +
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
    // Collect Apple Objects
    // -----------------------------------------

    private bool CollectApples()
    {
        allApples.Clear();
        originalStates.Clear();
        onTableApples.Clear();

        bool tagExists = true;

        try
        {
            // Validate that the OnTable tag exists.
            // This throws if the tag is undefined.
            GameObject.FindGameObjectsWithTag(AppleTag);
        }
        catch (UnityException)
        {
            tagExists = false;
        }

        if (!tagExists)
        {
            Debug.LogError(
                "ObjectCountTester: " +
                "The OnTable tag does not exist. " +
                "Create it in Unity Tag Manager."
            );
            return false;
        }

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

            if (child.CompareTag(AppleTag))
            {
                onTableApples.Add(child);
            }
        }

        Debug.Log(
            "[ObjectCountTester] Apple collection\n" +
            $"All apples: {allApples.Count}\n" +
            $"OnTable apples: {onTableApples.Count}"
        );

        return true;
    }

    // -----------------------------------------
    // Generate Random Cases
    // -----------------------------------------

    private void GenerateCases()
    {
        selectedCases.Clear();

        // Build a balanced list of counts.
        // Example: 10 cases, counts 1..5 each twice.
        List<int> countSequence =
            new List<int>();

        int countOptions =
            maxAppleCount - minAppleCount + 1;

        while (countSequence.Count < caseCount)
        {
            List<int> cycle = new List<int>();

            for (int count = minAppleCount;
                 count <= maxAppleCount;
                 count++)
            {
                cycle.Add(count);
            }

            Shuffle(cycle);

            foreach (int count in cycle)
            {
                if (countSequence.Count >= caseCount)
                    break;

                countSequence.Add(count);
            }
        }

        foreach (int count in countSequence)
        {
            List<Transform> shuffledApples =
                new List<Transform>(onTableApples);

            Shuffle(shuffledApples);

            CountCase testCase = new CountCase
            {
                count = count
            };

            for (int i = 0; i < count; i++)
            {
                testCase.apples.Add(shuffledApples[i]);
            }

            selectedCases.Add(testCase);
        }
    }

    private void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(
                0, i + 1
            );

            T temp = list[i];
            list[i] = list[j];
            list[j] = temp;
        }
    }

    // -----------------------------------------
    // Parse LLM Count Response
    // -----------------------------------------

    private string ParseCount(string rawResponse)
    {
        if (string.IsNullOrWhiteSpace(rawResponse))
            return "Unknown";

        string text = rawResponse.Trim().Trim(
            ' ', '\t', '\r', '\n',
            '.', '!', '?', '"', '\''
        );

        if (text.Equals(
            "Unknown",
            StringComparison.OrdinalIgnoreCase))
        {
            return "Unknown";
        }

        // Accept a single non-negative integer only.
        if (int.TryParse(text, out int value) &&
            value >= 0)
        {
            return value.ToString();
        }

        return "InvalidResponse";
    }

    // -----------------------------------------
    // Main Experiment
    // -----------------------------------------

    private IEnumerator RunExperiment()
    {
        string fixedQuestion = questionPrompt ?? "";
        string fixedModel = manager.model;

        DeactivateAllApples();
        Physics.SyncTransforms();

        for (int caseIndex = 0;
             caseIndex < selectedCases.Count &&
             !cancelRequested;
             caseIndex++)
        {
            // Hide all apples before each case.
            DeactivateAllApples();

            CountCase testCase =
                selectedCases[caseIndex];

            // Activate only the apples selected
            // for this case.
            foreach (Transform apple in testCase.apples)
            {
                if (apple != null)
                {
                    apple.gameObject.SetActive(true);
                }
            }

            Physics.SyncTransforms();

            yield return new WaitForSeconds(
                settleSeconds
            );

            yield return manager.WaitForHeadToSettle(() => cancelRequested);

            if (cancelRequested)
                break;

            int caseNumber = caseIndex + 1;

            // Capture the exact same image for
            // every trial in this case.
            byte[] imagePng = manager.CaptureImage();

            if (imagePng == null ||
                imagePng.Length == 0)
            {
                trialStats.RecordErrors(trialsPerCase);
                Debug.LogError(
                    "ObjectCountTester: Image capture failed."
                );

                failed = true;
                break;
            }

            string imageFile = "";

            if (saveCaseImages)
            {
                imageFile =
                    $"case_{caseNumber:D2}_count_" +
                    $"{testCase.count:D2}.png";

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
                        "ObjectCountTester: PNG save failed.\n" +
                        ex.Message
                    );

                    failed = true;
                    break;
                }
            }

            // Record the selected apples.
            List<string> activeAppleNames =
                new List<string>();

            foreach (Transform apple in testCase.apples)
            {
                if (apple != null)
                {
                    activeAppleNames.Add(
                        apple.name + "#" +
                        apple.GetSiblingIndex()
                    );
                }
            }

            string activeAppleList =
                string.Join(";", activeAppleNames);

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
                    $"Apples: {testCase.count}\n" +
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
                    ParseCount(rawResponse);

                string status =
                    string.IsNullOrEmpty(error)
                        ? "OK"
                        : error;

                bool valid = status == "OK";
                bool correct = valid && response == testCase.count.ToString();
                string isCorrect = valid ? (correct ? "TRUE" : "FALSE") : "";

                try
                {
                    resultSheet.Append(
                        runId,
                        DateTime.Now.ToString("o"),
                        caseNumber.ToString(),
                        trial.ToString(),
                        testCase.count.ToString(),
                        response,
                        rawResponse,
                        isCorrect,
                        status,
                        fixedModel,
                        requestSystemPrompt,
                        actualPrompt,
                        activeAppleList,
                        manager.GetRelativeImagePath(runFolder, imageFile),
                        "TRIAL", "", "", "", ""
                    );
                }
                catch (Exception ex)
                {
                    Debug.LogError(
                        "ObjectCountTester: Workbook save failed.\n" +
                        ex.Message
                    );

                    failed = true;
                    break;
                }

                trialStats.RecordResponse(valid, correct);
                completedTrials++;

                Debug.Log(
                    "[ObjectCountTester] " +
                    $"Case={caseNumber}, " +
                    $"Trial={trial}, " +
                    $"Truth={testCase.count}, " +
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
            "Object Count Test " + finalStatus + "\n" +
            $"Completed: {completedTrials}/" +
            $"{caseCount * trialsPerCase}"
        );

        Debug.Log(
            $"ObjectCountTester {finalStatus}\n" +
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

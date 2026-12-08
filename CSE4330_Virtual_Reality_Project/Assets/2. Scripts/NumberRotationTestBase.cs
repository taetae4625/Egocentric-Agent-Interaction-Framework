
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;

public abstract class NumberRotationTestBase : MonoBehaviour
{
    [Header("References")]
    public LLMTestManager testManager;
    public Transform numberPlane;
    public TMP_Text statusText;

    [Header("Local Rotation Axes")]
    public Vector3 localRotationAxis = Vector3.up;

    [Header("Test Settings")]
    [Min(1)] public int trialsPerAngle = 10;
    [Min(0f)] public float settleSeconds = 0.25f;

    [Header("LLM Prompts")]


    [TextArea(2, 5)]
    public string planeQuestionPrompt =
        "What number is shown on the plane? " +
        "Answer with only the number, or Unknown if you cannot read it.";

    [Header("Keyboard")]
    public KeyCode cancelKey = KeyCode.F9;

    protected virtual bool UseFullRotation => false;
    protected virtual (Transform Target, Vector3 Axis, string Prompt)? WineTest => null;
    protected abstract KeyCode StartShortcut { get; }
    protected virtual Vector2 FirstAngleRange => default;
    protected virtual Vector2 SecondAngleRange => default;
    protected virtual int RandomAnglesPerRange => 0;
    protected virtual bool UseUniqueIntegerAngles => false;
    protected virtual bool PrepareView() => true;
    protected virtual void FocusView(Transform target) { }
    protected virtual float StartDelay => 0f;
    protected virtual void RestoreView() { }
    protected virtual bool HideTargetsAfterRun => false;

    protected virtual string MeasureDistance(Transform target) => "";

    protected virtual float FullRotationStep => 10f;
    private const int FullRotationEnd = 360;
    private const string FullRotationName = "full_rotation";
    protected virtual (string Expected, string Alternate) GetExpectedNumbers(float angle)
    {
        return ("9", null);
    }

    private const string FirstRangeName = "range_1";
    private const string SecondRangeName = "range_2";

    private static readonly string[] ResultHeaders =
    {
        "record_type",
        "run_id",
        "timestamp",
        "object",
        "range_name",
        "range_min_deg",
        "range_max_deg",
        "case_index",
        "angle_deg",
        "trial",
        "model",
        "system_prompt",
        "question_prompt",
        "response",
        "status",
        "image_file",
        "expected_number",
        "is_correct",
        "correct_count",
        "valid_responses",
        "errors",
        "accuracy_pct"
    };

    private static readonly CultureInfo CI =
        CultureInfo.InvariantCulture;

    private Coroutine runningCoroutine;
    private Coroutine pendingStart;
    private bool cancelRequested;
    private bool workbookSaveFailed;
    private bool savedOriginalState;

    private Quaternion originalPlaneRotation;
    private Quaternion originalWineRotation;

    private bool originalPlaneActive;
    private bool originalWineActive;

    private sealed class RangeStats
    {
        public int casesCaptured;
        public int calls;
        public int validResponses;
        public int correct;
        public int incorrect;
        public int errors;
    }

    // Plane ranges 1 and 2, followed by Wine ranges 1 and 2.
    private readonly RangeStats[] statistics =
    {
        new RangeStats(),
        new RangeStats(),
        new RangeStats(),
        new RangeStats()
    };

    protected void Awake()
    {
        if (testManager == null)
            testManager = GetComponentInParent<LLMTestManager>();
    }

    protected virtual void Update()
    {
        if (Input.GetKeyDown(cancelKey))
            RequestCancel();

        if (!TesterSequenceRunner.IsRunning &&
            !Tester2SequenceRunner.IsRunning &&
            Input.GetKeyDown(StartShortcut))
            StartTest();
    }

    private IEnumerator StartAfterDelay()
    {
        yield return new WaitForSecondsRealtime(StartDelay);
        pendingStart = null;
        BeginTest();
    }

    private void CancelPendingStart()
    {
        if (pendingStart == null)
            return;

        StopCoroutine(pendingStart);
        pendingStart = null;
    }

    public bool IsRunning => runningCoroutine != null || pendingStart != null;

    internal void RequestCancel()
    {
        CancelPendingStart();
        cancelRequested = true;
    }

    public virtual void StartTest()
    {
        if (!isActiveAndEnabled || IsRunning)
            return;

        if (StartDelay > 0f)
            pendingStart = StartCoroutine(StartAfterDelay());
        else
            BeginTest();
    }

    private void BeginTest()
    {
        var wine = WineTest;
        if (testManager == null ||
            numberPlane == null ||
            (wine.HasValue && wine.Value.Target == null))
        {
            SetStatus(wine.HasValue
                ? "Assign Test Manager, Number Plane and Wine Bottle."
                : "Assign Test Manager and Number Plane.");
            return;
        }

        if (!testManager.IsReady())
        {
            SetStatus("LLMTestManager is not ready.");
            return;
        }

        if (localRotationAxis.sqrMagnitude < 0.00001f ||
            (wine.HasValue && wine.Value.Axis.sqrMagnitude < 0.00001f))
        {
            Debug.LogError(
                "NumberRotationTester: rotation axis cannot be zero.",
                this);
            return;
        }

        if (!UseFullRotation && UseUniqueIntegerAngles &&
            (!HasEnoughIntegers(FirstAngleRange) ||
             !HasEnoughIntegers(SecondAngleRange)))
        {
            Debug.LogError(
                "Not enough unique integer angles in the ranges.",
                this);
            return;
        }

        if (!PrepareView())
            return;

        SaveState();
        cancelRequested = false;
        workbookSaveFailed = false;

        runningCoroutine = StartCoroutine(RunExperiment(wine));
    }

    protected void SaveState()
    {
        if (numberPlane != null)
        {
            originalPlaneRotation = numberPlane.localRotation;
            originalPlaneActive = numberPlane.gameObject.activeSelf;
        }

        Transform wineBottle = WineTest?.Target;
        if (wineBottle != null)
        {
            originalWineRotation = wineBottle.localRotation;
            originalWineActive = wineBottle.gameObject.activeSelf;
        }
        savedOriginalState = true;
    }

    private bool HasEnoughIntegers(Vector2 range)
    {
        int low = Mathf.CeilToInt(
            Mathf.Min(range.x, range.y));

        int high = Mathf.FloorToInt(
            Mathf.Max(range.x, range.y));

        return high - low + 1 >= RandomAnglesPerRange;
    }

    private IEnumerator RunExperiment((Transform Target, Vector3 Axis, string Prompt)? wine)
    {
        yield return null;

        string runId;
        string runFolder;
        TestResultsWorkbook planeSheet;
        TestResultsWorkbook wineSheet = null;
        TestResultsWorkbook combinedSheet = null;

        try
        {
            runFolder = testManager.CreateRunFolder(
                GetType().Name, out runId);

            string sheetPrefix = UseFullRotation ? "Rotation 2" : "Rotation";
            planeSheet = testManager.OpenResultSheet(sheetPrefix + " Plane", ResultHeaders);
            if (wine.HasValue)
            {
                wineSheet = testManager.OpenResultSheet(sheetPrefix + " Wine", ResultHeaders);
                combinedSheet = testManager.OpenResultSheet(sheetPrefix + " Combined", ResultHeaders);
            }
        }
        catch (Exception ex)
        {
            Debug.LogException(ex, this);
            SetStatus(ex.Message);
            RestoreState();
            runningCoroutine = null;
            yield break;
        }

        for (int i = 0; i < statistics.Length; i++)
            statistics[i] = new RangeStats();

        try
        {
            // Plane first
            yield return RunObject(
                "Plane",
                numberPlane,
                localRotationAxis.normalized,
                originalPlaneRotation,
                planeQuestionPrompt,
                runId,
                runFolder,
                planeSheet,
                combinedSheet,
                0
            );

            if (wine.HasValue)
            {
                if (!cancelRequested)
                {
                    var (target, axis, prompt) = wine.Value;
                    yield return RunObject(
                        "Wine",
                        target,
                        axis.normalized,
                        originalWineRotation,
                        prompt,
                        runId,
                        runFolder,
                        wineSheet,
                        combinedSheet,
                        2
                    );
                }
                else
                {
                    AppendAccuracySummaries(wineSheet, runId, 2);
                }

                AppendAccuracySummaries(
                    combinedSheet, runId,
                    Combine(statistics[0], statistics[2]),
                    Combine(statistics[1], statistics[3]));
            }

            if (!workbookSaveFailed)
            {
                SetStatus(cancelRequested
                    ? "Rotation test cancelled."
                    : wine.HasValue
                        ? "Rotation test completed (Plane + Wine)."
                        : "Rotation test completed (Plane).");
            }
        }
        finally
        {
            RestoreState();
            runningCoroutine = null;
        }
    }

    private IEnumerator RunObject(
        string objectName,
        Transform target,
        Vector3 axis,
        Quaternion initialRotation,
        string question,
        string runId,
        string runFolder,
        TestResultsWorkbook resultSheet,
        TestResultsWorkbook combinedSheet,
        int statsOffset)
    {
        numberPlane.gameObject.SetActive(
            target == numberPlane);

        Transform wineBottle = WineTest?.Target;
        if (wineBottle != null)
            wineBottle.gameObject.SetActive(target == wineBottle);

        FocusView(target);

        string objectFolder = Path.Combine(
            runFolder, objectName);

        Directory.CreateDirectory(objectFolder);

        Vector2[] ranges = UseFullRotation
            ? new[] { new Vector2(0f, FullRotationEnd) }
            : new[] { FirstAngleRange, SecondAngleRange };

        string[] rangeNames = UseFullRotation
            ? new[] { FullRotationName }
            : new[] { FirstRangeName, SecondRangeName };

        try
        {
            for (int rangeIndex = 0;
                 rangeIndex < ranges.Length && !cancelRequested;
                 rangeIndex++)
            {
                Vector2 range = ranges[rangeIndex];

                string rangeName = rangeNames[rangeIndex];

                RangeStats stats =
                    statistics[statsOffset + rangeIndex];

                List<float> angles = UseFullRotation
                    ? GenerateFullRotationAngles()
                    : GenerateAngles(range, RandomAnglesPerRange);

                for (int index = 0;
                     index < angles.Count && !cancelRequested;
                     index++)
                {
                    float angle = angles[index];
                    var (expected, alternate) = GetExpectedNumbers(angle);
                    string expectedForResults = alternate == null ? expected : $"{expected}, {alternate}";

                    target.localRotation =
                        initialRotation *
                        Quaternion.AngleAxis(angle, axis);

                    if (settleSeconds > 0f)
                    {
                        yield return new WaitForSeconds(
                            settleSeconds);
                    }

                    yield return testManager.WaitForHeadToSettle(() => cancelRequested);

                    if (cancelRequested)
                        break;

                    byte[] png = testManager.CaptureImage();

                    int caseNumber =
                        rangeIndex * RandomAnglesPerRange
                        + index + 1;

                    string imageFileName = string.Format(
                        CI,
                        "case_{0:D2}_{1}_angle_{2:+000.000;-000.000;+000.000}.png",
                        caseNumber,
                        alternate == null ? expected : $"{expected}_or_{alternate}",
                        angle
                    );

                    string imagePath = Path.Combine(
                        objectFolder, imageFileName);

                    string imageRelativePath = testManager.GetRelativeImagePath(
                        runFolder, Path.Combine(objectName, imageFileName));

                    if (png == null || png.Length == 0)
                    {
                        stats.errors += trialsPerAngle;

                        AppendResultRow(
                            resultSheet, combinedSheet, runId, objectName,
                            range, rangeName,
                            caseNumber, angle, 0,
                            "", question, "", "capture_failed",
                            "", expectedForResults, "",
                            stats, runFolder, ""
                        );

                        if (UseFullRotation && rangeIndex == 0 && index == 0)
                            yield break;

                        continue;
                    }

                    File.WriteAllBytes(imagePath, png);
                    string distance = MeasureDistance(target);
                    if (UseFullRotation)
                    {
                        CaptureDistanceCsv.Append(runFolder, caseNumber, angle, imageRelativePath,
                            ("object", objectName), ("distance_m", distance));
                    }

                    stats.casesCaptured++;

                    // Same image, 10 LLM requests
                    for (int trial = 1;
                         trial <= trialsPerAngle && !cancelRequested;
                         trial++)
                    {
                        SetStatus(string.Format(
                            CI,
                            "{0} / {1} / Case {2}/{3} / " +
                            "Angle {4:F2} / Trial {5}/{6}",
                            objectName,
                            rangeName,
                            index + 1,
                            angles.Count,
                            angle,
                            trial,
                            trialsPerAngle
                        ));

                        bool callbackCalled = false;

                        string response = "";
                        string status = "";
                        string requestSystemPrompt = "";

                        yield return testManager.AskLLM(
                            question,
                            png,
                            (result, error, appliedSystemPrompt) =>
                            {
                                requestSystemPrompt = appliedSystemPrompt;
                                response = result ?? "";

                                status = string.IsNullOrEmpty(error)
                                    ? "ok"
                                    : error;

                                callbackCalled = true;
                            }
                        );

                        if (!callbackCalled)
                            status = "no_callback";

                        stats.calls++;

                        bool valid = status == "ok";

                        bool correct =
                            valid &&
                            IsCorrectNumber(response, expected, alternate);

                        if (valid)
                        {
                            stats.validResponses++;

                            if (correct)
                                stats.correct++;
                            else
                                stats.incorrect++;
                        }
                        else
                        {
                            stats.errors++;
                        }

                        string isCorrect = valid
                            ? (correct ? "TRUE" : "FALSE")
                            : "";

                        AppendResultRow(
                            resultSheet,
                            combinedSheet,
                            runId,
                            objectName,
                            range,
                            rangeName,
                            caseNumber,
                            angle,
                            trial,
                            requestSystemPrompt,
                            question,
                            response,
                            status,
                            imageRelativePath,
                            expectedForResults,
                            isCorrect,
                            stats, runFolder, distance
                        );
                    }
                }
            }
        }
        finally
        {
            if (HideTargetsAfterRun && target != null)
                target.gameObject.SetActive(false);

            // Append the summary to this object's sheet.
            AppendAccuracySummaries(
                resultSheet,
                runId,
                statsOffset
            );
        }
    }

    private void AppendResultRow(
        TestResultsWorkbook resultSheet,
        TestResultsWorkbook combinedSheet,
        string runId,
        string objectName,
        Vector2 range,
        string rangeName,
        int caseNumber,
        float angle,
        int trial,
        string requestSystemPrompt,
        string question,
        string response,
        string status,
        string imagePath,
        string expectedNumber,
        string isCorrect,
        RangeStats stats,
        string runFolder,
        string distance)
    {
        // Leave accuracy blank when no valid response exists.
        string accuracy = AccuracyText(stats);

        string[] values =
        {
            "TRIAL",
            runId,
            DateTime.Now.ToString("o", CI),
            objectName,
            rangeName,
            range.x.ToString(CI),
            range.y.ToString(CI),
            caseNumber.ToString(CI),
            angle.ToString("F4", CI),
            trial.ToString(CI),
            testManager.model,
            requestSystemPrompt,
            question,
            response,
            status,
            imagePath,
            expectedNumber,
            isCorrect,
            stats.correct.ToString(CI),
            stats.validResponses.ToString(CI),
            stats.errors.ToString(CI),
            accuracy
        };

        try
        {
            if (UseFullRotation)
            {
                var distances = new[] { ("distance_m", distance) };
                CaptureDistanceCsv.AppendTrial(runFolder, ResultHeaders, values, distances);
                resultSheet.AppendWithDistances(values, distances);
                combinedSheet?.AppendWithDistances(values, distances);
            }
            else
            {
                resultSheet.Append(values);
                combinedSheet?.Append(values);
            }
        }
        catch (IOException ex)
        {
            ReportWorkbookSaveFailure(ex);
        }
    }

    private void AppendAccuracySummaries(
        TestResultsWorkbook resultSheet,
        string runId,
        int statsOffset)
    {
        AppendAccuracySummaries(
            resultSheet, runId,
            statistics[statsOffset], statistics[statsOffset + 1]);
    }

    private void AppendAccuracySummaries(
        TestResultsWorkbook resultSheet, string runId,
        RangeStats firstRange, RangeStats secondRange)
    {
        if (workbookSaveFailed)
            return;

        RangeStats all = Combine(firstRange, secondRange);
        try
        {
            if (UseFullRotation)
            {
                resultSheet.AppendSummaries(runId,
                    (FullRotationName, firstRange.correct, firstRange.validResponses, firstRange.errors),
                    ("ALL", all.correct, all.validResponses, all.errors));
            }
            else
            {
                resultSheet.AppendSummaries(runId,
                    (FirstRangeName, firstRange.correct, firstRange.validResponses, firstRange.errors),
                    (SecondRangeName, secondRange.correct, secondRange.validResponses, secondRange.errors),
                    ("ALL", all.correct, all.validResponses, all.errors));
            }
        }
        catch (IOException ex)
        {
            ReportWorkbookSaveFailure(ex);
        }
    }

    private void ReportWorkbookSaveFailure(IOException error)
    {
        workbookSaveFailed = true;
        cancelRequested = true;
        Debug.LogError($"NumberRotationTester: {error.Message}", this);
        SetStatus(error.Message);
    }

    private static string AccuracyText(RangeStats stats)
    {
        return LLMTestManager.FormatAccuracy(stats.correct, stats.validResponses);
    }

    private static RangeStats Combine(
        RangeStats a,
        RangeStats b)
    {
        return new RangeStats
        {
            casesCaptured =
                a.casesCaptured + b.casesCaptured,

            calls =
                a.calls + b.calls,

            validResponses =
                a.validResponses + b.validResponses,

            correct =
                a.correct + b.correct,

            incorrect =
                a.incorrect + b.incorrect,

            errors =
                a.errors + b.errors
        };
    }

    // Accept only the exact expected digit.
    // "Unknown", extra text, and other digits are wrong.
    private static bool IsCorrectNumber(string response, string expected, string alternate)
    {
        string answer = (response ?? "")
            .Trim()
            .Trim('"', '\'', '`')
            .Trim();

        return string.Equals(answer, expected, StringComparison.Ordinal) ||
            string.Equals(answer, alternate, StringComparison.Ordinal);
    }

    protected List<float> GenerateFullRotationAngles()
    {
        float step = Mathf.Clamp(FullRotationStep, 0.1f, FullRotationEnd);
        int steps = Mathf.CeilToInt(FullRotationEnd / step);
        var angles = new List<float>(steps + 1);

        for (int index = 0; index < steps; index++)
        {
            float angle = index * step;
            if (angle < FullRotationEnd && !Mathf.Approximately(angle, FullRotationEnd))
                angles.Add(angle);
        }

        angles.Add(FullRotationEnd);
        return angles;
    }

    private List<float> GenerateAngles(
        Vector2 range,
        int count)
    {
        float low = Mathf.Min(range.x, range.y);
        float high = Mathf.Max(range.x, range.y);

        List<float> angles = new List<float>(count);

        if (UseUniqueIntegerAngles)
        {
            List<int> candidates = new List<int>();

            for (int a = Mathf.CeilToInt(low);
                 a <= Mathf.FloorToInt(high);
                 a++)
            {
                candidates.Add(a);
            }

            // Fisher-Yates shuffle
            for (int i = 0; i < count; i++)
            {
                int swapIndex = UnityEngine.Random.Range(
                    i, candidates.Count);

                int temp = candidates[i];

                candidates[i] = candidates[swapIndex];
                candidates[swapIndex] = temp;

                angles.Add(candidates[i]);
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                angles.Add(UnityEngine.Random.Range(
                    low, high));
            }
        }

        return angles;
    }

    private void SetStatus(string message)
    {
        if (statusText != null)
            statusText.text = message;

        Debug.Log(
            "[" + GetType().Name + "] " + message, this);
    }

    protected void RestoreState()
    {
        if (!savedOriginalState)
            return;

        if (numberPlane != null)
        {
            numberPlane.localRotation =
                originalPlaneRotation;

            numberPlane.gameObject.SetActive(
                !HideTargetsAfterRun && originalPlaneActive);
        }

        Transform wineBottle = WineTest?.Target;
        if (wineBottle != null)
        {
            wineBottle.localRotation =
                originalWineRotation;

            wineBottle.gameObject.SetActive(
                !HideTargetsAfterRun && originalWineActive);
        }

        RestoreView();
        savedOriginalState = false;
    }

    protected virtual void OnDisable()
    {
        RequestCancel();

        if (runningCoroutine != null)
        {
            StopCoroutine(runningCoroutine);
            runningCoroutine = null;
        }

        RestoreState();
    }
}

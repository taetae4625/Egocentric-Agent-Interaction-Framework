using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Events;

public sealed class Tester2SequenceRunner : MonoBehaviour
{
    [Serializable]
    private sealed class StepOptions
    {
        public bool runTest = true;
        public UnityEvent beforeTest = new UnityEvent();
    }

    [Header("Rotation")]
    [SerializeField] private RotationTester2 rotation;
    [SerializeField] private StepOptions rotationStep = new StepOptions();

    [Header("Side")]
    [SerializeField] private SideTester2 side;
    [SerializeField] private StepOptions sideStep = new StepOptions();

    [Header("Count")]
    [SerializeField] private CountTester2 count;
    [SerializeField] private StepOptions countStep = new StepOptions();

    [Header("Distance")]
    [SerializeField] private DistanceTest2 distance;
    [SerializeField] private StepOptions distanceStep = new StepOptions();

    [Header("Shortcuts")]
    [SerializeField] private KeyCode startKey = KeyCode.F11;
    [SerializeField] private KeyCode cancelKey = KeyCode.F9;

    private static Tester2SequenceRunner activeRunner;
    public static bool IsRunning => activeRunner != null;

    private bool cancelRequested;
    private Action cancelCurrentTest;

    private void Update()
    {
        if (Input.GetKeyDown(startKey))
            StartAllTests();

        if (Input.GetKeyDown(cancelKey))
            CancelAllTests();
    }

    public void StartAllTests()
    {
        if (!isActiveAndEnabled || IsRunning || TesterSequenceRunner.IsRunning)
            return;

        if (!rotationStep.runTest && !sideStep.runTest &&
            !countStep.runTest && !distanceStep.runTest)
        {
            Debug.LogWarning("Tester2SequenceRunner: No tests selected.", this);
            return;
        }

        if (IsBusy(rotation, rotation != null && rotation.IsRunning) ||
            IsBusy(side, side != null && side.IsTesting) ||
            IsBusy(count, count != null && count.IsTesting) ||
            IsBusy(distance, distance != null && distance.IsTesting))
        {
            return;
        }

        cancelRequested = false;
        activeRunner = this;
        StartCoroutine(RunAllTests());
    }

    private bool IsBusy(MonoBehaviour tester, bool running)
    {
        if (running)
            Debug.LogWarning($"Tester2SequenceRunner: {tester.GetType().Name} is already running.", this);

        return running;
    }

    public void CancelAllTests()
    {
        if (activeRunner != this)
            return;

        cancelRequested = true;
        cancelCurrentTest?.Invoke();
    }

    private IEnumerator RunAllTests()
    {
        try
        {
            yield return RunTester(
                rotationStep, rotation, nameof(RotationTester2),
                () => rotation.StartTest(), () => rotation.IsRunning, () => rotation.RequestCancel()
            );
            yield return RunOrbitTester(sideStep, side, nameof(SideTester2));
            yield return RunOrbitTester(countStep, count, nameof(CountTester2));
            yield return RunOrbitTester(distanceStep, distance, nameof(DistanceTest2));
        }
        finally
        {
            cancelCurrentTest = null;

            if (activeRunner == this)
                activeRunner = null;
        }
    }

    private IEnumerator RunOrbitTester(StepOptions options, OrbitImageTester tester, string testerName)
    {
        return RunTester(
            options, tester, testerName,
            () => tester.StartTest(), () => tester.IsTesting, () => tester.CancelTest()
        );
    }

    private IEnumerator RunTester(
        StepOptions options, MonoBehaviour tester, string testerName,
        Action start, Func<bool> isRunning, Action cancel)
    {
        if (cancelRequested || !options.runTest)
            yield break;

        if (tester == null)
        {
            Debug.LogError($"Tester2SequenceRunner: Assign {testerName}.", this);
            yield break;
        }

        options.beforeTest.Invoke();
        if (cancelRequested || !isActiveAndEnabled)
            yield break;

        if (tester == null || !tester.isActiveAndEnabled || isRunning())
        {
            Debug.LogWarning($"Tester2SequenceRunner: {testerName} is unavailable or already running.", this);
            yield break;
        }

        Debug.Log($"Tester2SequenceRunner: Starting {testerName}.", this);
        cancelCurrentTest = cancel;
        start();

        if (!isRunning())
            Debug.LogWarning($"Tester2SequenceRunner: {testerName} did not start.", this);

        while (tester != null && isRunning())
            yield return null;

        cancelCurrentTest = null;
    }

    private void OnDisable()
    {
        if (activeRunner != this)
            return;

        CancelAllTests();
        StopAllCoroutines();
        cancelCurrentTest = null;
        activeRunner = null;
    }
}

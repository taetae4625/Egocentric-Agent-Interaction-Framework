using System;
using System.Collections;
using UnityEngine;

public sealed class TesterSequenceRunner : MonoBehaviour
{
    [SerializeField] private DistanceTester distance;
    [SerializeField] private ObjectCountTester count;
    [SerializeField] private PositionTester position;
    [SerializeField] private SideTester side;
    [SerializeField] private NumberRotationTester numberRotation;

    [SerializeField] private KeyCode startKey = KeyCode.F10;
    [SerializeField] private KeyCode cancelKey = KeyCode.F9;

    private static TesterSequenceRunner activeRunner;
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
        if (!isActiveAndEnabled || IsRunning)
            return;

        var testers = new MonoBehaviour[] { distance, count, position, side, numberRotation };
        foreach (MonoBehaviour tester in testers)
        {
            if (tester == null || !tester.isActiveAndEnabled)
            {
                Debug.LogError("TesterSequenceRunner: Assign and enable all five testers.", this);
                return;
            }
        }

        if (distance.IsRunning || count.IsRunning || position.IsRunning ||
            side.IsRunning || numberRotation.IsRunning)
        {
            Debug.LogWarning("TesterSequenceRunner: A tester is already running.", this);
            return;
        }

        cancelRequested = false;
        activeRunner = this;
        StartCoroutine(RunAllTests());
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
            yield return RunTester(numberRotation, numberRotation.StartTest, () => numberRotation.IsRunning, numberRotation.RequestCancel);
            yield return RunTester(side, side.StartExperiment, () => side.IsRunning, side.RequestCancel);
            yield return RunTester(position, position.StartExperiment, () => position.IsRunning, position.RequestCancel);
            yield return RunTester(count, count.StartExperiment, () => count.IsRunning, count.RequestCancel);
            yield return RunTester(distance, distance.StartExperiment, () => distance.IsRunning, distance.RequestCancel);
        }
        finally
        {
            cancelCurrentTest = null;
            activeRunner = null;
        }
    }

    private IEnumerator RunTester(
        MonoBehaviour tester, Action start, Func<bool> isRunning, Action cancel)
    {
        if (cancelRequested || tester == null || !tester.isActiveAndEnabled)
            yield break;

        Debug.Log($"TesterSequenceRunner: Starting {tester.GetType().Name}.", this);
        cancelCurrentTest = cancel;
        start();

        if (!isRunning())
            Debug.LogWarning($"TesterSequenceRunner: {tester.GetType().Name} did not start.", this);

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

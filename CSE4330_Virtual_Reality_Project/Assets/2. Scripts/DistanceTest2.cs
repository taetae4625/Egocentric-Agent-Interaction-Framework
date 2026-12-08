using UnityEngine;
using UnityEngine.Serialization;

[AddComponentMenu("Tests/Distance Test 2")]
public class DistanceTest2 : OrbitImageTester
{
    [Header("Agent View")]
    [Tooltip("Horizontal distance from Agent Eye View to the gaze target at zero degrees.")]
    [Min(0.1f)]
    public float lookTargetDistance = 2f;

    [Header("Ball Prefabs")]
    [FormerlySerializedAs("objectPrefab")]
    public GameObject redBallPrefab;
    public GameObject blueBallPrefab;

    [Header("Ball Distances")]
    [FormerlySerializedAs("distance")]
    [Min(0.1f)]
    public float redBallDistance = 2f;

    [Min(0.1f)]
    public float blueBallDistance = 1.8f;

    [Header("Ball Movement")]
    [Tooltip("Swap the angular movement directions of the red and blue balls.")]
    public bool reverseBallDirections;

    [Header("LLM Settings")]
    [TextArea(2, 4)]
    public string questionPrompt =
        "Which ball is closer to you, red or blue? " +
        "Answer with only Red, Blue, Equal, or Unknown.";

    [Header("Test Start Shortcut")]
    public KeyCode testStartKey = KeyCode.F8;

    private GameObject blueBallInstance;

    protected override GameObject PrimaryPrefab => redBallPrefab;
    protected override float PrimaryDistance => redBallDistance;
    protected override float GazeDistance => lookTargetDistance;
    protected override KeyCode TestStartKey => testStartKey;
    protected override string QuestionPrompt => questionPrompt;
    protected override string ExpectedAnswerColumn => "expected_closer_ball";
    protected override float StartAngle => 0f;
    protected override float EndAngle => totalAngle;
    protected override float TestAngleStep => degreesPerStep;
    protected override bool SkipCenterAngle => false;

    protected override string FixedExpectedAnswer
    {
        get
        {
            if (Mathf.Approximately(redBallDistance, blueBallDistance))
                return "Equal";

            return redBallDistance < blueBallDistance ? "Red" : "Blue";
        }
    }

    protected override bool ValidateAdditionalReferences()
    {
        if (blueBallPrefab != null)
            return true;

        LogError("Assign Blue Ball Prefab.");
        return false;
    }

    protected override bool PlaceObjects(float angle, ref GameObject redBallInstance)
    {
        float blueAngle = angle * 0.5f;
        if (reverseBallDirections)
            blueAngle = -blueAngle;

        float redAngle = -blueAngle;
        if (!TryGetGroundTarget(redAngle, redBallDistance, out Vector3 redTarget) ||
            !TryGetGroundTarget(blueAngle, blueBallDistance, out Vector3 blueTarget))
        {
            return false;
        }

        PlaceOnGround(ref redBallInstance, redBallPrefab, redTarget);
        PlaceOnGround(ref blueBallInstance, blueBallPrefab, blueTarget);
        return true;
    }

    protected override (string Column, string Value)[] MeasureDistances()
    {
        return new[]
        {
            ("red_distance_m", CaptureDistanceCsv.Measure(AgentEyeView, SpawnedObject.transform)),
            ("blue_distance_m", CaptureDistanceCsv.Measure(AgentEyeView, blueBallInstance.transform))
        };
    }

    protected override void DespawnAdditionalObjects()
    {
        if (blueBallInstance != null)
            Destroy(blueBallInstance);

        blueBallInstance = null;
    }
}

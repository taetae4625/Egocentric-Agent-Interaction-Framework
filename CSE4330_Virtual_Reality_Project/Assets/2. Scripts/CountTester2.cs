using System.Globalization;
using UnityEngine;

public class CountTester2 : OrbitImageTester
{
    [Tooltip("Drag the parent object from the scene Hierarchy. Each direct child counts as one apple.")]
    public Transform sceneApple;

    [Header("Gaze Target Distance")]
    [Min(0.1f)]
    public float distance = 2f;

    protected override Transform SceneApple => sceneApple;
    protected override float PrimaryDistance => distance;
    protected override bool RotateGaze => true;

    [Header("LLM Settings")]
    [TextArea(2, 4)]
    public string questionPrompt =
        "How many apples are in the image? Answer with only the number, or Unknown if you cannot determine it.";

    [Header("Test Start Shortcut")]
    public KeyCode testStartKey = KeyCode.F7;

    protected override KeyCode TestStartKey => testStartKey;
    protected override string QuestionPrompt => questionPrompt;
    protected override string ExpectedAnswerColumn => "expected_count";
    protected override string FixedExpectedAnswer =>
        sceneApple.childCount.ToString(CultureInfo.InvariantCulture);
}

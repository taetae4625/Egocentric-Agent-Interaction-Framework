using UnityEngine;

public class SideTester2 : OrbitImageTester
{
    [Tooltip("Drag the apple object from the scene Hierarchy.")]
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
        "Is the apple on your left or your right? " +
        "Answer with only Left, Right, or Unknown.";

    [Header("Test Start Shortcut")]
    public KeyCode testStartKey = KeyCode.F5;

    protected override KeyCode TestStartKey => testStartKey;
    protected override string QuestionPrompt => questionPrompt;
}

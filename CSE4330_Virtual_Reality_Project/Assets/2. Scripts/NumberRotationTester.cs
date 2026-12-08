using UnityEngine;

public class NumberRotationTester : NumberRotationTestBase
{
    [Header("Wine Bottle")]
    public Transform wineBottle;
    public Vector3 wineLocalRotationAxis = Vector3.forward;
    [TextArea(2, 5)]
    public string wineQuestionPrompt =
        "What number is written on the wine bottle's label? " +
        "Answer with only the number, or Unknown if you cannot identify it.";

    [Header("Random Angle Ranges (Degrees)")]
    public Vector2 firstAngleRange = new Vector2(-45f, 45f);
    public Vector2 secondAngleRange = new Vector2(135f, 225f);
    [Min(1)] public int randomAnglesPerRange = 10;

    [Tooltip("Use unique integer angles in each range.")]
    public bool useUniqueIntegerAngles;

    [Header("Test Start Shortcut")]
    public KeyCode startKey = KeyCode.F8;

    protected override (Transform Target, Vector3 Axis, string Prompt)? WineTest =>
        (wineBottle, wineLocalRotationAxis, wineQuestionPrompt);
    protected override KeyCode StartShortcut => startKey;
    protected override Vector2 FirstAngleRange => firstAngleRange;
    protected override Vector2 SecondAngleRange => secondAngleRange;
    protected override int RandomAnglesPerRange => randomAnglesPerRange;
    protected override bool UseUniqueIntegerAngles => useUniqueIntegerAngles;
}

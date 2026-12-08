
using UnityEngine;

public class KeyboardShortcutGuide : MonoBehaviour
{
    [Header("Display Settings")]
    public bool showGuide = true;

    [Range(0.7f, 2.0f)]
    public float uiScale = 1.0f;

    [Min(0f)]
    public float margin = 15f;

    [Header("Position")]
    public bool bottomLeft = true;

    private GUIStyle panelStyle;
    private GUIStyle titleStyle;
    private GUIStyle keyStyle;
    private GUIStyle descriptionStyle;

    private Texture2D backgroundTexture;

    private readonly string[] keys =
    {
        "F4",
        "F5",
        "F6",
        "F7",
        "F8",
        "F9",
        "SPACE"
    };

    private readonly string[] descriptions =
    {
        "Distance Test",
        "Object Count Test",
        "Position Test",
        "Side Test",
        "Rotation Test",
        "Cancel Test",
        "Fullscreen Vision"
    };

    private void InitializeStyles()
    {
        if (panelStyle != null)
            return;

        backgroundTexture = new Texture2D(1, 1);
        backgroundTexture.SetPixel(
            0, 0,
            new Color(0.08f, 0.11f, 0.15f, 0.88f)
        );
        backgroundTexture.Apply();

        panelStyle = new GUIStyle(GUI.skin.box);
        panelStyle.normal.background = backgroundTexture;

        titleStyle = new GUIStyle(GUI.skin.label);
        titleStyle.fontSize = 16;
        titleStyle.fontStyle = FontStyle.Bold;
        titleStyle.normal.textColor = Color.white;

        keyStyle = new GUIStyle(GUI.skin.box);
        keyStyle.fontSize = 13;
        keyStyle.fontStyle = FontStyle.Bold;
        keyStyle.alignment = TextAnchor.MiddleCenter;
        keyStyle.normal.textColor =
            new Color(0.6f, 0.85f, 1f);

        descriptionStyle = new GUIStyle(GUI.skin.label);
        descriptionStyle.fontSize = 13;
        descriptionStyle.normal.textColor = Color.white;
        descriptionStyle.alignment =
            TextAnchor.MiddleLeft;
    }

    private void OnGUI()
    {
        if (!showGuide)
            return;

        InitializeStyles();

        float panelWidth = 245f;
        float panelHeight = 285f;

        // Scale the entire UI without changing layout.
        Matrix4x4 oldMatrix = GUI.matrix;

        GUI.matrix = Matrix4x4.Scale(
            new Vector3(uiScale, uiScale, 1f)
        );

        float scaledScreenWidth =
            Screen.width / uiScale;

        float scaledScreenHeight =
            Screen.height / uiScale;

        float x = margin;

        float y = bottomLeft
            ? scaledScreenHeight - panelHeight - margin
            : margin;

        Rect panelRect = new Rect(
            x, y,
            panelWidth, panelHeight
        );

        GUI.Box(
            panelRect,
            GUIContent.none,
            panelStyle
        );

        GUI.Label(
            new Rect(
                x + 14f,
                y + 10f,
                panelWidth - 28f,
                25f
            ),
            "Keyboard Shortcuts",
            titleStyle
        );

        float startY = y + 43f;
        float rowHeight = 32f;

        for (int i = 0; i < keys.Length; i++)
        {
            float rowY = startY + i * rowHeight;

            GUI.Box(
                new Rect(
                    x + 14f,
                    rowY,
                    62f,
                    25f
                ),
                keys[i],
                keyStyle
            );

            GUI.Label(
                new Rect(
                    x + 88f,
                    rowY,
                    panelWidth - 100f,
                    25f
                ),
                descriptions[i],
                descriptionStyle
            );
        }

        GUI.matrix = oldMatrix;
    }

    private void OnDestroy()
    {
        if (backgroundTexture != null)
        {
            Destroy(backgroundTexture);
            backgroundTexture = null;
        }
    }
}

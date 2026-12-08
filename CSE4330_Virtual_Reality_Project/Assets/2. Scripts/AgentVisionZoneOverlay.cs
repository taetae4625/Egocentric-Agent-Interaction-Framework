
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
public class AgentVisionZoneOverlay : MaskableGraphic
{
    [Header("Panorama Field of View")]
    public float horizontalFOV = 200f;
    public float topFOV = 60f;
    public float bottomFOV = 75f;

    [Header("Zone Boundaries")]
    public float centralBoundary = 13f;
    public float nearBoundary = 30f;
    public float midBoundary = 60f;

    [Header("Appearance")]
    public Color centralColor = Color.yellow;
    public Color nearColor = Color.cyan;
    public Color midColor = Color.green;

    [Range(1f, 8f)]
    public float lineWidth = 2f;

    [Range(32, 512)]
    public int segments = 180;

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        DrawBoundary(vh, centralBoundary, centralColor);
        DrawBoundary(vh, nearBoundary, nearColor);
        DrawBoundary(vh, midBoundary, midColor);
    }

    private void DrawBoundary(
        VertexHelper vh,
        float eccentricity,
        Color lineColor)
    {
        float maxLongitude =
            Mathf.Min(eccentricity, horizontalFOV * 0.5f);

        for (int side = -1; side <= 1; side += 2)
        {
            bool hasPrevious = false;
            Vector2 previous = Vector2.zero;

            for (int i = 0; i <= segments; i++)
            {
                float longitude = Mathf.Lerp(
                    -maxLongitude,
                    maxLongitude,
                    (float)i / segments
                );

                float cosLon =
                    Mathf.Cos(longitude * Mathf.Deg2Rad);

                float cosEcc =
                    Mathf.Cos(eccentricity * Mathf.Deg2Rad);

                if (cosLon <= 0f ||
                    cosEcc / cosLon > 1f)
                {
                    hasPrevious = false;
                    continue;
                }

                float latitude = Mathf.Acos(
                    Mathf.Clamp(cosEcc / cosLon, -1f, 1f)
                ) * Mathf.Rad2Deg * side;

                if (latitude > topFOV ||
                    latitude < -bottomFOV)
                {
                    hasPrevious = false;
                    continue;
                }

                Vector2 point =
                    AngleToLocalPosition(longitude, latitude);

                if (hasPrevious)
                {
                    AddLine(vh, previous, point, lineColor);
                }

                previous = point;
                hasPrevious = true;
            }
        }
    }

    private Vector2 AngleToLocalPosition(
        float longitude,
        float latitude)
    {
        Rect rect = rectTransform.rect;

        float x = longitude / horizontalFOV + 0.5f;

        float y =
            (latitude + bottomFOV) / (topFOV + bottomFOV);

        return new Vector2(
            rect.xMin + x * rect.width,
            rect.yMin + y * rect.height
        );
    }

    private void AddLine(
        VertexHelper vh,
        Vector2 start,
        Vector2 end,
        Color lineColor)
    {
        Vector2 direction = end - start;

        if (direction.sqrMagnitude < 0.000001f)
            return;

        Vector2 normal = new Vector2(
            -direction.y,
            direction.x
        ).normalized * lineWidth * 0.5f;

        int index = vh.currentVertCount;

        UIVertex vertex = UIVertex.simpleVert;
        vertex.color = lineColor;

        vertex.position = start - normal;
        vh.AddVert(vertex);

        vertex.position = start + normal;
        vh.AddVert(vertex);

        vertex.position = end + normal;
        vh.AddVert(vertex);

        vertex.position = end - normal;
        vh.AddVert(vertex);

        vh.AddTriangle(index, index + 1, index + 2);
        vh.AddTriangle(index, index + 2, index + 3);
    }

    protected override void OnValidate()
    {
        base.OnValidate();
        SetVerticesDirty();
    }
}

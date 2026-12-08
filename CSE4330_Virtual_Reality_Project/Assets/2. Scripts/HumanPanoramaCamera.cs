
using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;

[RequireComponent(typeof(Camera))]
public class HumanPanoramaCamera : MonoBehaviour
{
    [Header("Output")]
    public RenderTexture panoramaOutput;

    [Header("Visual Field")]
    [Range(1f, 360f)]
    public float horizontalFOV = 200f;

    [Range(1f, 180f)]
    public float verticalFOV = 135f;

    [Header("Capture")]
    public int cubemapSize = 1024;
    public Shader panoramaShader;

    private Camera captureCamera;
    private RenderTexture cubeRT;
    private Material panoramaMaterial;

    private int capturedFrame = -1;
    private int blittedFrame = -1;

    void OnEnable()
    {
        captureCamera = GetComponent<Camera>();

        // Render manually, rather than to the Game View.
        captureCamera.enabled = false;
        captureCamera.targetTexture = null;

        cubeRT = new RenderTexture(
            cubemapSize, cubemapSize, 24
        );

        cubeRT.dimension = TextureDimension.Cube;
        cubeRT.Create();

        if (panoramaShader == null)
            panoramaShader =
                Shader.Find("Hidden/HumanPanorama");

        if (panoramaShader == null)
        {
            Debug.LogError("HumanPanorama shader missing.");
            enabled = false;
            return;
        }

        if (!panoramaShader.isSupported)
        {
            Debug.LogError("HumanPanorama shader is not supported.");
            enabled = false;
            return;
        }

        panoramaMaterial = new Material(panoramaShader);
        panoramaMaterial.SetTexture("_Cube", cubeRT);

        Debug.Log("Panorama Shader Loaded: " + panoramaShader.name);

        RenderPipelineManager.endContextRendering +=
            OnEndContextRendering;
    }

    void LateUpdate()
    {
        if (panoramaOutput == null || cubeRT == null)
            return;

        // Capture all six directions.
        bool success = captureCamera.RenderToCubemap(cubeRT);

        if (!success)
        {
            Debug.LogWarning("Cubemap capture failed.");
            return;
        }

        capturedFrame = Time.frameCount;
    }

    void OnEndContextRendering(
        ScriptableRenderContext context,
        List<Camera> cameras)
    {
        if (panoramaOutput == null ||
            panoramaMaterial == null ||
            capturedFrame != Time.frameCount ||
            blittedFrame == Time.frameCount)
            return;

        panoramaMaterial.SetFloat(
            "_HorizontalFOV", horizontalFOV
        );

        panoramaMaterial.SetFloat(
            "_VerticalFOV", verticalFOV
        );

        panoramaMaterial.SetMatrix(
            "_ViewRotation",
            Matrix4x4.Rotate(transform.rotation)
        );

        Graphics.Blit(null, panoramaOutput, panoramaMaterial);
        blittedFrame = Time.frameCount;
    }

    void OnDisable()
    {
        RenderPipelineManager.endContextRendering -=
            OnEndContextRendering;

        if (cubeRT != null)
        {
            cubeRT.Release();
            Destroy(cubeRT);
        }

        if (panoramaMaterial != null)
            Destroy(panoramaMaterial);
    }
}

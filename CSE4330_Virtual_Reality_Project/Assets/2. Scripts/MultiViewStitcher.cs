
using System.Collections;
using UnityEngine;

public class MultiViewStitcher : MonoBehaviour
{
    [Header("Compute Shader")]
    public ComputeShader stitchShader;

    [Header("Cameras - Order Matters")]
    public Camera leftUpper;
    public Camera centerUpper;
    public Camera rightUpper;
    public Camera leftLower;
    public Camera centerLower;
    public Camera rightLower;

    [Header("Output")]
    public RenderTexture output;

    [Header("Visual Field")]
    public float horizontalFOV = 200f;
    public float verticalFOV = 135f;
    public float verticalOffset = -7.5f;

    private Camera[] cameras;
    private int kernel;
    private Coroutine renderRoutine;

    private Vector4[] cameraRight = new Vector4[6];
    private Vector4[] cameraUp = new Vector4[6];
    private Vector4[] cameraForward = new Vector4[6];
    private Vector4[] cameraParams = new Vector4[6];

    void OnEnable()
    {
        cameras = new Camera[]
        {
            leftUpper,
            centerUpper,
            rightUpper,
            leftLower,
            centerLower,
            rightLower
        };

        if (!SystemInfo.supportsComputeShaders ||
            stitchShader == null ||
            output == null)
        {
            Debug.LogError(
                "MultiView: Missing compute shader or output."
            );

            enabled = false;
            return;
        }

        foreach (Camera cam in cameras)
        {
            if (cam == null || cam.targetTexture == null)
            {
                Debug.LogError(
                    "MultiView: Missing camera or Render Texture."
                );

                enabled = false;
                return;
            }
        }

        if (output.IsCreated())
            output.Release();

        output.enableRandomWrite = true;
        output.Create();

        kernel = stitchShader.FindKernel("CSMain");

        renderRoutine = StartCoroutine(StitchLoop());
    }

    IEnumerator StitchLoop()
    {
        WaitForEndOfFrame wait =
            new WaitForEndOfFrame();

        while (true)
        {
            yield return wait;
            Stitch();
        }
    }

    void Stitch()
    {
        for (int i = 0; i < 6; i++)
        {
            Camera cam = cameras[i];

            Transform t = cam.transform;

            cameraRight[i] = new Vector4(
                t.right.x, t.right.y, t.right.z, 0
            );

            cameraUp[i] = new Vector4(
                t.up.x, t.up.y, t.up.z, 0
            );

            cameraForward[i] = new Vector4(
                t.forward.x,
                t.forward.y,
                t.forward.z,
                0
            );

            float tanY = Mathf.Tan(
                cam.fieldOfView *
                Mathf.Deg2Rad * 0.5f
            );

            float aspect =
                (float)cam.targetTexture.width /
                cam.targetTexture.height;

            float tanX = tanY * aspect;

            cameraParams[i] = new Vector4(
                tanX, tanY, 0, 0
            );

            stitchShader.SetTexture(
                kernel,
                "_Tex" + i,
                cam.targetTexture
            );
        }

        stitchShader.SetVectorArray(
            "_CameraRight", cameraRight
        );

        stitchShader.SetVectorArray(
            "_CameraUp", cameraUp
        );

        stitchShader.SetVectorArray(
            "_CameraForward", cameraForward
        );

        stitchShader.SetVectorArray(
            "_CameraParams", cameraParams
        );

        Transform reference = transform;

        stitchShader.SetVector(
            "_ViewRight", reference.right
        );

        stitchShader.SetVector(
            "_ViewUp", reference.up
        );

        stitchShader.SetVector(
            "_ViewForward", reference.forward
        );

        stitchShader.SetInt(
            "_Width", output.width
        );

        stitchShader.SetInt(
            "_Height", output.height
        );

        stitchShader.SetFloat(
            "_HorizontalFOV", horizontalFOV
        );

        stitchShader.SetFloat(
            "_VerticalFOV", verticalFOV
        );

        stitchShader.SetFloat(
            "_VerticalOffset", verticalOffset
        );

        stitchShader.SetTexture(
            kernel, "_Result", output
        );

        stitchShader.Dispatch(
            kernel,
            Mathf.CeilToInt(output.width / 8f),
            Mathf.CeilToInt(output.height / 8f),
            1
        );
    }

    void OnDisable()
    {
        if (renderRoutine != null)
        {
            StopCoroutine(renderRoutine);
            renderRoutine = null;
        }
    }
}

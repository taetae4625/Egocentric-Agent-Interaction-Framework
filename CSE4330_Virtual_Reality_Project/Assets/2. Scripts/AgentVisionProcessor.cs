using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Agent vision postprocessing using only Method B multi-resolution.
/// This approximates the display-capped acuity model
/// using four fixed image sampling densities and blends at 13/30/60 degrees.
/// It operates AFTER the full resolution panorama has been rendered and
/// therefore does not reduce the cost of the six scene cameras.
/// </summary>
public class AgentVisionProcessor : MonoBehaviour
{
    [Header("Input / Output")]
    public ComputeShader multiResolutionShader;
    public RenderTexture source;
    public RawImage preview;

    [Header("Source View (Degrees)")]
    public float horizontalFovDeg = 200f;
    public float topDeg = 60f;
    public float bottomDeg = -75f;

    [Header("Human Visual Acuity - Guenter 2012")]
    [Tooltip("MAR slope: degrees of MAR per degree of eccentricity")]
    public float marSlope = 0.028f;
    [Tooltip("Foveal MAR in degrees per cycle")]
    public float fovealMAR = 1f / 48f;

    [Header("Multi-resolution Regions")]
    [Tooltip("First boundary: full-resolution region ends here")]
    [Min(0f)] public float boundary1Deg = 13f;
    [Min(0f)] public float boundary2Deg = 30f;
    [Min(0f)] public float boundary3Deg = 60f;
    [Tooltip("Outer eccentricity limit (degrees). With the current 200-degree horizontal FOV and elliptical mask, the actual maximum is about 100 degrees, so 107 does not normally clip any visible pixel.")]
    [Min(0f)] public float outerLimitDeg = 107f;
    [Tooltip("Smooth transition in degrees AFTER each boundary")]
    [Range(0f, 10f)] public float regionTransitionDeg = 2f;

    [Header("Pixels Per Degree")]
    [Tooltip("0 = use source.width / horizontalFovDeg. In multi-res mode, vertical ratio is derived separately.")]
    public float ppdOverride = 0f;

    [Header("Update")]
    public bool processEveryFrame = true;

    public RenderTexture Output => _output;

    private RenderTexture _output; // shared output for UI and LLMTestManager
    private RenderTexture _level1; // target acuity at 13 deg
    private RenderTexture _level2; // target acuity at 30 deg
    private RenderTexture _level3; // target acuity at 60 deg
    private ComputeShader _multiInitialized;
    private int _downsampleKernel = -1, _compositeKernel = -1;
    private Coroutine _renderLoop;
    private int _allocatedW, _allocatedH;
    private int _allocatedW1, _allocatedH1, _allocatedW2, _allocatedH2, _allocatedW3, _allocatedH3;

    private void OnEnable()
    {
        _renderLoop = StartCoroutine(RenderLoop());
    }

    private IEnumerator RenderLoop()
    {
        while (true)
        {
            yield return new WaitForEndOfFrame();
            if (processEveryFrame) Process();
        }
    }

    public void Process()
    {
        if (source == null) return;
        if (!SystemInfo.supportsComputeShaders)
        {
            Debug.LogError("Compute shaders are not supported.", this);
            return;
        }

        ProcessMultiResolution();

        if (preview != null && _output != null)
            preview.texture = _output;
    }

    private void ProcessMultiResolution()
    {
        if (multiResolutionShader == null) return;
        if (!InitializeMultiResolution()) return;
        EnsureMultiResolutionResources();

        // Stepwise source resolution reductions. Each downsample uses a
        // weighted 3x3 low-pass footprint to limit aliasing before reconstruction.
        DispatchDownsample(source, _level1);
        DispatchDownsample(_level1, _level2);
        DispatchDownsample(_level2, _level3);

        ComputeShader shader = multiResolutionShader;
        shader.SetInt("_Width", source.width);
        shader.SetInt("_Height", source.height);
        shader.SetFloat("_HorizontalFovDeg", horizontalFovDeg);
        shader.SetFloat("_TopDeg", topDeg);
        shader.SetFloat("_BottomDeg", bottomDeg);
        shader.SetFloat("_Boundary1", boundary1Deg);
        shader.SetFloat("_Boundary2", boundary2Deg);
        shader.SetFloat("_Boundary3", boundary3Deg);
        shader.SetFloat("_OuterLimit", outerLimitDeg);
        shader.SetFloat("_Transition", regionTransitionDeg);
        shader.SetTexture(_compositeKernel, "_Source", source);
        shader.SetTexture(_compositeKernel, "_Level1", _level1);
        shader.SetTexture(_compositeKernel, "_Level2", _level2);
        shader.SetTexture(_compositeKernel, "_Level3", _level3);
        shader.SetTexture(_compositeKernel, "_Result", _output);
        shader.Dispatch(_compositeKernel, (source.width + 7) / 8, (source.height + 7) / 8, 1);
    }

    private void DispatchDownsample(RenderTexture input, RenderTexture target)
    {
        ComputeShader shader = multiResolutionShader;
        shader.SetInt("_DownWidth", target.width);
        shader.SetInt("_DownHeight", target.height);
        shader.SetFloat("_InputTexelX", 1f / input.width);
        shader.SetFloat("_InputTexelY", 1f / input.height);
        shader.SetTexture(_downsampleKernel, "_DownInput", input);
        shader.SetTexture(_downsampleKernel, "_DownResult", target);
        shader.Dispatch(_downsampleKernel, (target.width + 7) / 8, (target.height + 7) / 8, 1);
    }

    private float GetPPDX() => ppdOverride > 0 ? ppdOverride : source.width / Mathf.Max(0.001f, horizontalFovDeg);

    private float ResolutionRatioAt(float eccentricity)
    {
        // Continuous Method B: min(1, targetAcuity / maximumDisplayAcuity)
        // targetAcuity = 1 / MAR, maximumDisplayAcuity = PPD / 2.
        float mar = Mathf.Max(0.00001f, marSlope * eccentricity + fovealMAR);
        return Mathf.Clamp01(2f / (GetPPDX() * mar));
    }

    private bool InitializeMultiResolution()
    {
        if (_multiInitialized == multiResolutionShader && _downsampleKernel >= 0 && _compositeKernel >= 0) return true;
        if (!multiResolutionShader.HasKernel("Downsample") || !multiResolutionShader.HasKernel("Composite"))
        {
            Debug.LogError("Multi-resolution shader needs Downsample and Composite kernels.", this);
            return false;
        }
        _downsampleKernel = multiResolutionShader.FindKernel("Downsample");
        _compositeKernel = multiResolutionShader.FindKernel("Composite");
        _multiInitialized = multiResolutionShader;
        return true;
    }

    private void EnsureMultiResolutionResources()
    {
        // Boundary values and MAR settings can change at runtime: recreate only if dimensions change.
        int w = source.width, h = source.height;
        float r1 = ResolutionRatioAt(boundary1Deg);
        float r2 = ResolutionRatioAt(boundary2Deg);
        float r3 = ResolutionRatioAt(boundary3Deg);
        // Ensure every subsequent level is no larger than the previous one.
        r2 = Mathf.Min(r2, r1);
        r3 = Mathf.Min(r3, r2);
        int w1 = Mathf.Max(1, Mathf.RoundToInt(w * r1));
        int h1 = Mathf.Max(1, Mathf.RoundToInt(h * r1));
        int w2 = Mathf.Max(1, Mathf.RoundToInt(w * r2));
        int h2 = Mathf.Max(1, Mathf.RoundToInt(h * r2));
        int w3 = Mathf.Max(1, Mathf.RoundToInt(w * r3));
        int h3 = Mathf.Max(1, Mathf.RoundToInt(h * r3));
        if (_output != null &&
            _level1 != null && _level2 != null && _level3 != null &&
            _allocatedW == w && _allocatedH == h &&
            _allocatedW1 == w1 && _allocatedH1 == h1 &&
            _allocatedW2 == w2 && _allocatedH2 == h2 &&
            _allocatedW3 == w3 && _allocatedH3 == h3) return;

        ReleaseResources();
        _output = NewTarget(w, h, "Agent Vision Output");
        _level1 = NewTarget(w1, h1, "MR 13deg");
        _level2 = NewTarget(w2, h2, "MR 30deg");
        _level3 = NewTarget(w3, h3, "MR 60deg");
        _allocatedW = w; _allocatedH = h;
        _allocatedW1 = w1; _allocatedH1 = h1;
        _allocatedW2 = w2; _allocatedH2 = h2;
        _allocatedW3 = w3; _allocatedH3 = h3;
    }

    private static RenderTexture NewTarget(int w, int h, string targetName)
    {
        var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf)
        {
            name = targetName,
            enableRandomWrite = true,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            useMipMap = false,
            autoGenerateMips = false
        };
        rt.Create();
        return rt;
    }

    private void ReleaseResources()
    {
        if (preview != null && preview.texture == _output) preview.texture = null;
        Release(ref _output);
        Release(ref _level1);
        Release(ref _level2);
        Release(ref _level3);
    }

    private void Release(ref RenderTexture rt)
    {
        if (rt == null) return;
        rt.Release();
        Destroy(rt);
        rt = null;
    }

    private void OnDisable()
    {
        if (_renderLoop != null) StopCoroutine(_renderLoop);
        _renderLoop = null;
        ReleaseResources();
    }
}

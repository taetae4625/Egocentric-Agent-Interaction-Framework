
using System;
using System.Collections;
using System.IO;
using System.Text;
using FIMSpace.FLook;
using UnityEngine;
using UnityEngine.Networking;

public class LLMTestManager : MonoBehaviour
{
    [Header("Agent Vision")]
    public AgentVisionProcessor visionProcessor;
    [SerializeField] private FLookAnimator headLookAnimator;
    internal FLookAnimator HeadLookAnimator => headLookAnimator;

    [Header("OpenAI Settings")]
    public string model = "gpt-4.1-mini";

    [Tooltip("Local testing only. Prefer OPENAI_API_KEY environment variable.")]
    public string localApiKey = "";

    [Header("Request Settings")]
    [Min(16)]
    public int maxOutputTokens = 128;

    [Min(1)]
    public int timeoutSeconds = 120;

    [Header("Result Storage")]
    public string resultFolderName = "Test Result";
    public bool logResultPaths = true;

    [Header("Common System Prompt")]
    [TextArea(3, 6)]
    public string systemPrompt =
        "You are an embodied agent situated in a virtual environment. " +
        "The provided image represents your own visual perspective. " +
        "Answer the user's question using only information visible in the image. " +
        "Follow the requested answer format. If the answer cannot be determined, respond with Unknown.";

    // -----------------------------------------
    // API Response Classes
    // -----------------------------------------

    [Serializable]
    private class OutputPart
    {
        public string type;
        public string text;
    }

    [Serializable]
    private class OutputMessage
    {
        public string type;
        public OutputPart[] content;
    }

    [Serializable]
    private class ResponseBody
    {
        public OutputMessage[] output;
    }

    // Used to serialize individual strings safely.
    [Serializable]
    private class JsonStringWrapper
    {
        public string value;
    }

    // -----------------------------------------
    // Safe JSON String Serialization
    // -----------------------------------------

    private static string JsonString(string value)
    {
        string serialized = JsonUtility.ToJson(
            new JsonStringWrapper
            {
                value = value ?? ""
            }
        );

        int colonIndex = serialized.IndexOf(':');

        if (colonIndex < 0)
        {
            throw new InvalidOperationException(
                "JSON string serialization failed."
            );
        }

        return serialized.Substring(
            colonIndex + 1,
            serialized.Length - colonIndex - 2
        );
    }

    // -----------------------------------------
    // Result Folder Management
    // -----------------------------------------

    public string GetRootResultFolder()
    {
        // Unity project root, one level above Assets.
        string projectRoot = Path.GetFullPath(
            Path.Combine(Application.dataPath, "..")
        );

        string folderName =
            string.IsNullOrWhiteSpace(resultFolderName)
                ? "Test Result"
                : resultFolderName.Trim();

        folderName = Path.GetFileName(
            folderName.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar
            )
        );

        if (string.IsNullOrWhiteSpace(folderName) ||
            folderName == "." ||
            folderName == "..")
        {
            folderName = "Test Result";
        }

        string path = Path.Combine(
            projectRoot,
            folderName
        );

        Directory.CreateDirectory(path);

        return path;
    }

    public string GetTesterFolder(string testerName)
    {
        ValidateTesterName(testerName);

        string path = Path.Combine(
            GetRootResultFolder(),
            "Captures",
            testerName
        );

        Directory.CreateDirectory(path);

        return path;
    }

    public string CreateRunFolder(
        string testerName,
        out string runId)
    {
        string testerFolder =
            GetTesterFolder(testerName);

        string baseId = DateTime.Now.ToString(
            "yyyyMMdd_HHmmss_fff"
        );

        runId = baseId;

        string path = Path.Combine(
            testerFolder,
            runId
        );

        int suffix = 1;

        // Avoid overwriting an existing run folder.
        while (Directory.Exists(path))
        {
            runId = baseId + "_" + suffix;

            path = Path.Combine(
                testerFolder,
                runId
            );

            suffix++;
        }

        Directory.CreateDirectory(path);

        if (logResultPaths)
        {
            Debug.Log(
                "Test run folder: " + path
            );
        }

        return path;
    }

    // -----------------------------------------
    // Workbook Results
    // -----------------------------------------

    internal TestResultsWorkbook OpenResultSheet(string sheetName, string[] headers)
    {
        string path = Path.Combine(GetRootResultFolder(), "Test Results.xlsx");
        var workbook = new TestResultsWorkbook(path, sheetName, headers);
        if (logResultPaths)
            Debug.Log($"Test results: {path} [{sheetName}]");
        return workbook;
    }

    internal string GetRelativeImagePath(string runFolder, string imageFile)
    {
        return string.IsNullOrEmpty(imageFile)
            ? ""
            : Path.GetRelativePath(GetRootResultFolder(), Path.Combine(runFolder, imageFile));
    }

    internal struct TrialStats
    {
        public int Correct { get; private set; }
        public int ValidResponses { get; private set; }
        public int Errors { get; private set; }

        public void RecordResponse(bool valid, bool correct)
        {
            if (!valid)
            {
                RecordErrors(1);
                return;
            }

            ValidResponses++;
            if (correct)
                Correct++;
        }

        public void RecordErrors(int count)
        {
            Errors += count;
        }
    }

    internal void AppendResultSummary(
        TestResultsWorkbook workbook, string runId, TrialStats stats)
    {
        try
        {
            workbook.AppendSummary(runId, "ALL", stats.Correct, stats.ValidResponses, stats.Errors);
        }
        catch (Exception ex)
        {
            Debug.LogError($"LLMTestManager: Could not write workbook summary to {workbook.FilePath}. {ex.Message}");
        }
    }

    internal static string FormatAccuracy(long correct, long validResponses)
    {
        if (validResponses == 0)
            return "";

        double accuracy = 100.0 * correct / validResponses;
        return accuracy.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }

    private void ValidateTesterName(string testerName)
    {
        if (string.IsNullOrWhiteSpace(testerName) ||
            testerName == "." ||
            testerName == ".." ||
            testerName.IndexOfAny(
                Path.GetInvalidFileNameChars()
            ) >= 0 ||
            testerName.Contains("/") ||
            testerName.Contains("\\"))
        {
            throw new ArgumentException(
                "Invalid tester name: " + testerName
            );
        }
    }

    // -----------------------------------------
    // API Key Management
    // -----------------------------------------

    private string GetApiKey()
    {
        string environmentKey =
            Environment.GetEnvironmentVariable(
                "OPENAI_API_KEY"
            );

        if (!string.IsNullOrWhiteSpace(environmentKey))
        {
            return environmentKey.Trim();
        }

        return string.IsNullOrWhiteSpace(localApiKey)
            ? ""
            : localApiKey.Trim();
    }

    // -----------------------------------------
    // Validate Test Manager
    // -----------------------------------------

    public bool IsReady()
    {
        if (visionProcessor == null)
        {
            Debug.LogError(
                "LLMTestManager: Vision Processor missing."
            );

            return false;
        }

        if (visionProcessor.Output == null)
        {
            Debug.LogError(
                "LLMTestManager: Vision output not ready."
            );

            return false;
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            Debug.LogError(
                "LLMTestManager: Model is missing."
            );

            return false;
        }

        if (string.IsNullOrWhiteSpace(GetApiKey()))
        {
            Debug.LogError(
                "LLMTestManager: API key is missing."
            );

            return false;
        }

        return true;
    }

    // -----------------------------------------
    // Capture Original Agent Vision as PNG
    // -----------------------------------------

    internal IEnumerator WaitForHeadToSettle(Func<bool> isCancelled)
    {
        const double timeoutSeconds = 5d;
        double deadline = Time.realtimeSinceStartupAsDouble + timeoutSeconds;
        var endOfFrame = new WaitForEndOfFrame();

        yield return endOfFrame;
        if (headLookAnimator == null)
            yield break;

        bool wasSettled = false;
        while (!isCancelled() && Time.realtimeSinceStartupAsDouble < deadline)
        {
            bool isSettled = IsHeadSettled();
            if (wasSettled && isSettled)
                yield break;

            wasSettled = isSettled;
            yield return null;
            yield return endOfFrame;
        }
    }

    private bool IsHeadSettled()
    {
        const float toleranceDegrees = 1f;
        if (headLookAnimator == null)
            return true;

        if (!headLookAnimator.isActiveAndEnabled || !headLookAnimator.initialized)
            return false;

        Vector2 current = headLookAnimator.GetLookAngles();
        Vector2 target = headLookAnimator.AnimationTargetAngles;
        return Mathf.Abs(Mathf.DeltaAngle(current.x, target.x)) <= toleranceDegrees &&
               Mathf.Abs(Mathf.DeltaAngle(current.y, target.y)) <= toleranceDegrees;
    }

    public byte[] CaptureImage()
    {
        if (!IsHeadSettled())
        {
            Debug.LogWarning("Image capture skipped because the agent's head did not settle.", this);
            return null;
        }

        if (visionProcessor == null ||
            visionProcessor.Output == null)
        {
            return null;
        }

        RenderTexture source =
            visionProcessor.Output;

        if (source.width <= 0 ||
            source.height <= 0)
        {
            return null;
        }

        // Preserve original RenderTexture resolution.
        int width = source.width;
        int height = source.height;

        RenderTexture temp =
            RenderTexture.GetTemporary(
                width,
                height,
                0,
                RenderTextureFormat.ARGB32
            );

        RenderTexture previous =
            RenderTexture.active;

        Texture2D texture = null;

        try
        {
            Graphics.Blit(source, temp);

            RenderTexture.active = temp;

            texture = new Texture2D(
                width,
                height,
                TextureFormat.RGB24,
                false
            );

            texture.ReadPixels(
                new Rect(
                    0,
                    0,
                    width,
                    height
                ),
                0,
                0
            );

            texture.Apply();

            // Lossless PNG encoding.
            return texture.EncodeToPNG();
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "LLMTestManager: PNG capture failed.\n" +
                exception.Message
            );

            return null;
        }
        finally
        {
            RenderTexture.active = previous;

            RenderTexture.ReleaseTemporary(temp);

            if (texture != null)
            {
                Destroy(texture);
            }
        }
    }

    // -----------------------------------------
    // Send Independent LLM Request
    // -----------------------------------------

    public IEnumerator AskLLM(
        string questionPrompt,
        byte[] imagePng,
        Action<string, string, string> callback)
    {
        string requestSystemPrompt = systemPrompt ?? "";

        if (imagePng == null ||
            imagePng.Length == 0)
        {
            callback?.Invoke(
                "",
                "EMPTY_IMAGE",
                requestSystemPrompt
            );

            yield break;
        }

        string apiKey = GetApiKey();

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            callback?.Invoke(
                "",
                "MISSING_API_KEY",
                requestSystemPrompt
            );

            yield break;
        }

        // Convert PNG image to Base64 Data URL.
        string imageDataUrl =
            "data:image/png;base64," +
            Convert.ToBase64String(imagePng);

        // -----------------------------------------
        // Correct OpenAI Responses API JSON
        //
        // input_text  -> text only
        // input_image -> image_url and detail only
        // -----------------------------------------

        string json =
            "{" +
                "\"model\":" +
                    JsonString(model) + "," +

                "\"instructions\":" +
                    JsonString(requestSystemPrompt) + "," +

                "\"store\":false," +

                "\"max_output_tokens\":" +
                    maxOutputTokens + "," +

                "\"input\":[{" +
                    "\"role\":\"user\"," +

                    "\"content\":[" +

                        "{" +
                            "\"type\":\"input_text\"," +
                            "\"text\":" +
                                JsonString(questionPrompt ?? "") +
                        "}," +

                        "{" +
                            "\"type\":\"input_image\"," +
                            "\"image_url\":" +
                                JsonString(imageDataUrl) + "," +
                            "\"detail\":\"high\"" +
                        "}" +

                    "]" +
                "}]" +
            "}";

        byte[] payload =
            Encoding.UTF8.GetBytes(json);

        // -----------------------------------------
        // Send HTTP Request
        // -----------------------------------------

        using (UnityWebRequest request =
            new UnityWebRequest(
                "https://api.openai.com/v1/responses",
                "POST"
            ))
        {
            request.uploadHandler =
                new UploadHandlerRaw(payload);

            request.downloadHandler =
                new DownloadHandlerBuffer();

            request.SetRequestHeader(
                "Content-Type",
                "application/json"
            );

            request.SetRequestHeader(
                "Authorization",
                "Bearer " + apiKey
            );

            request.timeout = timeoutSeconds;

            yield return request.SendWebRequest();

            // -----------------------------------------
            // Handle HTTP Errors
            // -----------------------------------------

            if (request.result !=
                UnityWebRequest.Result.Success)
            {
                string error =
                    "HTTP " +
                    request.responseCode +
                    ": " +
                    request.error;

                string serverMessage =
                    request.downloadHandler != null
                        ? request.downloadHandler.text
                        : "";

                Debug.LogWarning(
                    "LLMTestManager: " +
                    error +
                    "\n" +
                    serverMessage
                );

                callback?.Invoke(
                    "",
                    error,
                    requestSystemPrompt
                );

                yield break;
            }

            // -----------------------------------------
            // Parse LLM Response
            // -----------------------------------------

            try
            {
                string responseJson =
                    request.downloadHandler.text;

                ResponseBody response =
                    JsonUtility.FromJson<ResponseBody>(
                        responseJson
                    );

                StringBuilder answer =
                    new StringBuilder();

                if (response != null &&
                    response.output != null)
                {
                    foreach (
                        OutputMessage message
                        in response.output)
                    {
                        if (message.content == null)
                            continue;

                        foreach (
                            OutputPart part
                            in message.content)
                        {
                            if (part.type == "output_text" &&
                                !string.IsNullOrEmpty(
                                    part.text
                                ))
                            {
                                if (answer.Length > 0)
                                {
                                    answer.Append(" ");
                                }

                                answer.Append(
                                    part.text
                                );
                            }
                        }
                    }
                }

                if (answer.Length == 0)
                {
                    callback?.Invoke(
                        "",
                        "NO_OUTPUT_TEXT",
                        requestSystemPrompt
                    );
                }
                else
                {
                    callback?.Invoke(
                        answer.ToString().Trim(),
                        "",
                        requestSystemPrompt
                    );
                }
            }
            catch (Exception exception)
            {
                callback?.Invoke(
                    "",
                    "PARSE_ERROR: " +
                    exception.Message,
                    requestSystemPrompt
                );
            }
        }
    }
}

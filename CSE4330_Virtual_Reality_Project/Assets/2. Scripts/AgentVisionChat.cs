
using System;
using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class AgentVisionChat : MonoBehaviour
{
    [Header("Agent Vision")]
    public AgentVisionProcessor visionProcessor;


    [Header("Chat UI")]
    public TMP_InputField questionInput;
    public TMP_Text chatHistory;
    public Button sendButton;
    public ScrollRect chatScrollRect;
    private Coroutine scrollCoroutine;

    [Header("OpenAI Settings")]

    [Tooltip("Local testing only. Do not commit this key to Git.")]
    public string apiKey = "";

    
    public enum OpenAIModel
    {
        GPT_4_1_Mini,
        GPT_4_1,
        GPT_5_Mini,
        GPT_5
    }

    [Header("OpenAI Model")]
    public OpenAIModel selectedModel = OpenAIModel.GPT_4_1_Mini;





    // Inspector에서 선택한 모델을 실제 API 모델 ID로 변환
    private string model
    {
        get
        {
            switch (selectedModel)
            {
                case OpenAIModel.GPT_4_1_Mini:
                    return "gpt-4.1-mini";

                case OpenAIModel.GPT_4_1:
                    return "gpt-4.1";

                case OpenAIModel.GPT_5_Mini:
                    return "gpt-5-mini";

                case OpenAIModel.GPT_5:
                    return "gpt-5";

                default:
                    return "gpt-4.1-mini";
            }
        }
    }


    [TextArea(4, 8)]
    public string systemInstruction =
        "당신은 가상 환경 속에 존재하는 에이전트입니다. " +
        "전달된 이미지는 당신이 현재 자신의 시점에서 보는 장면입니다. " +
        "사용자의 질문에는 이미지에서 직접 확인할 수 있는 정보만 사용해 답변하세요. " +
        "이미지에 보이지 않는 물체나 글자에 대해서는 추측하지 마세요. " +
        "흐릿하거나 가려져서 식별하기 어려운 정보는 솔직하게 알 수 없다고 답하세요. " +
        "사용자가 보는 시점과 당신의 시점이 다를 수 있다는 점을 고려하세요. " +
        "한국어로 자연스럽고 간결하게 답변하세요.";

    [Header("Image Settings")]

    [Range(256, 2048)]
    public int maxImageWidth = 1024;

    [Range(40, 100)]
    public int jpegQuality = 85;

    [Header("Request Settings")]
    public int timeoutSeconds = 60;

    private const string ApiUrl =
        "https://api.openai.com/v1/responses";

    private bool isSending = false;

    // ------------------------------------------
    // OpenAI response JSON structures
    // ------------------------------------------

    [Serializable]
    private class OpenAIResponse
    {
        public OutputItem[] output;
        public ApiError error;
    }

    [Serializable]
    private class OutputItem
    {
        public string type;
        public ContentItem[] content;
    }

    [Serializable]
    private class ContentItem
    {
        public string type;
        public string text;
    }

    [Serializable]
    private class ApiError
    {
        public string message;
    }

    // ------------------------------------------
    // Initialization
    // ------------------------------------------


    private void Start()
    {
        if (sendButton != null)
            sendButton.onClick.AddListener(SendQuestion);

        if (questionInput != null)
        {
            // Enter 키로 메시지 전송
            questionInput.lineType =
                TMP_InputField.LineType.MultiLineSubmit;

        }

        if (chatHistory != null)
            chatHistory.text = "Agent Vision Chat\n";
    }

    private void OnInputSubmit(string value)
    {
        SendQuestion();
    }


    // ------------------------------------------
    // Send button
    // ------------------------------------------

    public void SendQuestion()
    {
        if (isSending)
            return;

        if (questionInput == null)
        {
            Debug.LogError("QuestionInput is not assigned.");
            return;
        }

        string question = questionInput.text.Trim();

        if (string.IsNullOrEmpty(question))
            return;

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            AppendMessage(
                "Error: OpenAI API Key를 Inspector에 입력하세요."
            );
            return;
        }

        if (visionProcessor == null)
        {
            AppendMessage(
                "Error: Vision Processor가 연결되지 않았습니다."
            );
            return;
        }

        StartCoroutine(SendQuestionCoroutine(question));
    }

    // ------------------------------------------
    // OpenAI API request
    // ------------------------------------------

    private IEnumerator SendQuestionCoroutine(string question)
    {
        isSending = true;

        if (sendButton != null)
            sendButton.interactable = false;

        AppendMessage("You: " + question);

        questionInput.text = "";

        // Wait until the current frame is rendered
        yield return new WaitForEndOfFrame();

        RenderTexture source = visionProcessor.Output;

        if (source == null || !source.IsCreated())
        {
            AppendMessage(
                "Error: Agent Vision RenderTexture가 없습니다."
            );

            FinishSending();
            yield break;
        }

        // Capture the processed agent vision image
        byte[] imageBytes = CaptureAsJpeg(source);

        if (imageBytes == null || imageBytes.Length == 0)
        {
            AppendMessage(
                "Error: 이미지 캡처에 실패했습니다."
            );

            FinishSending();
            yield break;
        }

        // Convert image to base64
        string base64Image =
            Convert.ToBase64String(imageBytes);

        string imageDataUrl =
            "data:image/jpeg;base64," + base64Image;

        // Generate request JSON
        string json = CreateRequestJson(
            question,
            imageDataUrl
        );

        byte[] requestBody = Encoding.UTF8.GetBytes(json);

        using (UnityWebRequest request =
            new UnityWebRequest(ApiUrl, "POST"))
        {
            request.uploadHandler =
                new UploadHandlerRaw(requestBody);

            request.downloadHandler =
                new DownloadHandlerBuffer();

            request.timeout = timeoutSeconds;

            request.SetRequestHeader(
                "Authorization",
                "Bearer " + apiKey.Trim()
            );

            request.SetRequestHeader(
                "Content-Type",
                "application/json"
            );

            // Send to OpenAI
            yield return request.SendWebRequest();

            if (request.result !=
                UnityWebRequest.Result.Success)
            {
                string errorMessage =
                    request.downloadHandler != null
                        ? request.downloadHandler.text
                        : request.error;

                AppendMessage(
                    "OpenAI API Error (" +
                    request.responseCode +
                    "): " + errorMessage
                );
            }
            else
            {
                string responseJson =
                    request.downloadHandler.text;

                string answer =
                    ExtractAnswer(responseJson);

                AppendMessage("Agent: " + answer);
            }
        }

        FinishSending();
    }

    // ------------------------------------------
    // Create Responses API JSON
    // ------------------------------------------

    private string CreateRequestJson(
        string question,
        string imageDataUrl)
    {
        StringBuilder json = new StringBuilder();

        json.Append("{");

        json.Append("\"model\":");
        json.Append(JsonString(model));
        json.Append(",");

        json.Append("\"store\":false,");
        
        // System instruction
        json.Append("\"instructions\":");
        json.Append(JsonString(systemInstruction));
        json.Append(",");

        // User input
        json.Append("\"input\":[{");
        json.Append("\"role\":\"user\",");
        json.Append("\"content\":[");

        // Text input
        json.Append("{");
        json.Append("\"type\":\"input_text\",");
        json.Append("\"text\":");
        json.Append(JsonString(question));
        json.Append("},");

        // Image input
        json.Append("{");
        json.Append("\"type\":\"input_image\",");
        json.Append("\"image_url\":");
        json.Append(JsonString(imageDataUrl));
        json.Append(",");
        json.Append("\"detail\":\"high\"");
        json.Append("}");

        json.Append("]");
        json.Append("}]");

        json.Append("}");

        return json.ToString();
    }

    // ------------------------------------------
    // RenderTexture -> JPEG
    // ------------------------------------------

    private byte[] CaptureAsJpeg(RenderTexture source)
    {
        int width = Mathf.Min(
            source.width,
            maxImageWidth
        );

        int height = Mathf.Max(
            1,
            Mathf.RoundToInt(
                source.height *
                (width / (float)source.width)
            )
        );

        RenderTexture temporary =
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
            // Copy and resize RenderTexture
            Graphics.Blit(source, temporary);

            RenderTexture.active = temporary;

            texture = new Texture2D(
                width,
                height,
                TextureFormat.RGB24,
                false
            );

            texture.ReadPixels(
                new Rect(0, 0, width, height),
                0,
                0
            );

            texture.Apply();

            // Encode to JPEG
            return texture.EncodeToJPG(jpegQuality);
        }
        catch (Exception ex)
        {
            Debug.LogError(
                "Image capture failed: " + ex.Message
            );

            return null;
        }
        finally
        {
            RenderTexture.active = previous;

            if (texture != null)
                Destroy(texture);

            RenderTexture.ReleaseTemporary(temporary);
        }
    }

    // ------------------------------------------
    // Escape JSON strings
    // ------------------------------------------

    private static string JsonString(string value)
    {
        if (value == null)
            value = "";

        StringBuilder sb = new StringBuilder("\"");

        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;

                case '\\':
                    sb.Append("\\\\");
                    break;

                case '\n':
                    sb.Append("\\n");
                    break;

                case '\r':
                    sb.Append("\\r");
                    break;

                case '\t':
                    sb.Append("\\t");
                    break;

                default:
                    if (c < 32)
                    {
                        sb.Append(
                            "\\u" +
                            ((int)c).ToString("x4")
                        );
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }

        sb.Append("\"");

        return sb.ToString();
    }

    // ------------------------------------------
    // Extract response text
    // ------------------------------------------

    private string ExtractAnswer(string json)
    {
        try
        {
            OpenAIResponse response =
                JsonUtility.FromJson<OpenAIResponse>(json);

            if (response == null)
                return "응답을 해석할 수 없습니다.";

            if (response.error != null &&
                !string.IsNullOrEmpty(response.error.message))
            {
                return response.error.message;
            }

            StringBuilder answer =
                new StringBuilder();

            if (response.output != null)
            {
                foreach (OutputItem item in response.output)
                {
                    if (item.type != "message" ||
                        item.content == null)
                        continue;

                    foreach (ContentItem content in item.content)
                    {
                        if (content.type == "output_text" &&
                            !string.IsNullOrEmpty(content.text))
                        {
                            if (answer.Length > 0)
                                answer.Append("\n");

                            answer.Append(content.text);
                        }
                    }
                }
            }

            return answer.Length > 0
                ? answer.ToString()
                : "텍스트 응답이 없습니다.";
        }
        catch (Exception ex)
        {
            Debug.LogError(
                "Response parsing error: " + ex.Message
            );

            return "응답을 해석할 수 없습니다.";
        }
    }

    // ------------------------------------------
    // Update chat history
    // ------------------------------------------



    private void AppendMessage(string message)
    {
        if (chatHistory != null)
        {
            chatHistory.text += "\n" + message + "\n";

            // TMP에 텍스트 변경을 즉시 반영
            chatHistory.ForceMeshUpdate();

            // 이전 자동 스크롤 작업 중지
            if (scrollCoroutine != null)
                StopCoroutine(scrollCoroutine);

            // 새 메시지로 이동
            scrollCoroutine = StartCoroutine(ScrollToBottom());
        }

        Debug.Log(message);
    }



private IEnumerator ScrollToBottom()
{
    if (chatScrollRect == null || chatHistory == null)
        yield break;

    RectTransform content = chatScrollRect.content;

    if (content == null)
        yield break;

    // 텍스트 높이가 계산되도록 한 프레임 대기
    yield return null;

    chatHistory.ForceMeshUpdate();

    // Content의 레이아웃을 다시 계산
    LayoutRebuilder.ForceRebuildLayoutImmediate(content);

    Canvas.ForceUpdateCanvases();

    // ScrollRect 이동 속도 초기화
    chatScrollRect.StopMovement();

    // 0 = 맨 아래, 1 = 맨 위
    chatScrollRect.verticalNormalizedPosition = 0f;

    // 다음 프레임에도 위치를 다시 적용
    yield return null;

    Canvas.ForceUpdateCanvases();

    chatScrollRect.verticalNormalizedPosition = 0f;

    scrollCoroutine = null;
}



    // ------------------------------------------
    // Restore UI state
    // ------------------------------------------

    private void FinishSending()
    {
        isSending = false;

        if (sendButton != null)
            sendButton.interactable = true;
    }

    // ------------------------------------------
    // Cleanup
    // ------------------------------------------

    
    private void OnDestroy()
    {
        if (sendButton != null)
            sendButton.onClick.RemoveListener(SendQuestion);

        if (questionInput != null);
    }

}

using OpenAI;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;

#nullable enable

/// <summary>
/// Central service for interacting with the OpenAI chat completion API and routing results into the UI/game.
/// 
/// Responsibilities:
/// - Maintain conversation history (<see cref="_messages"/>).
/// - Send user input + context to the model and receive an assistant reply.
/// - Parse assistant replies that may be raw text or JSON-wrapped via <see cref="Response"/>.
/// - Detect special embedded tags in the assistant reply (e.g., TREC number received / handoff complete).
/// 
/// Notes:
/// - This script is a MonoBehaviour but performs async work. Unity does not surface exceptions from async void
///   reliably; therefore, public entry points should avoid async void where possible.
/// - We still expose <see cref="RequestReplyAsync"/> for safe usage, and keep <see cref="NewReply"/> as a
///   backwards-compatible wrapper for UI button events.
/// </summary>
public sealed class LLMService : MonoBehaviour
{
    [Header("OpenAI")]
    [SerializeField] private float _temperature = 0.4f;

    [Header("Debug")]
    [SerializeField] private bool _logRequests = false;
    [SerializeField] private bool _logResponses = false;

    private readonly OpenAIApi _openAi = new OpenAIApi();

    // Public history is useful, but a mutable public field is easy to misuse.
    // Keep it private + expose a read-only view for safety.
    [SerializeField, Tooltip("Optional: visible in inspector for debugging, but should be treated as read-only at runtime.")]
    private List<ChatMessage> _messages = new List<ChatMessage>();
    public List<ChatMessage> messages => _messages;

    public IReadOnlyList<ChatMessage> Messages => _messages;

    private bool _isWaiting;
    private ChatController? _chatController;

    // Compiled regexes for tag detection.
    // Example: [[TREC_RECEIVED:ABC-123]]
    private static readonly Regex TrecReceivedTagRegex =
        new Regex(@"\[\[TREC_RECEIVED:(?<num>[A-Za-z0-9\-]+)\]\]", RegexOptions.Compiled);

    // Example: [[HANDOFF_COMPLETE]]
    private static readonly Regex HandoffCompleteTagRegex =
        new Regex(@"\[\[HANDOFF_COMPLETE\]\]", RegexOptions.Compiled);

    private void Awake()
    {
        _chatController = GetComponent<ChatController>();
    }

    /// <summary>
    /// Clears internal conversation history.
    /// </summary>
    public void ResetMessages()
    {
        _messages.Clear();
    }

    /// <summary>
    /// Backwards-compatible UI hook (button events like to call void methods).
    /// Prefer calling <see cref="RequestReplyAsync"/> from code for better error handling.
    /// </summary>
    public async void NewReply(List<ChatMessage> context, ModelID model)
    {
        // async void is acceptable ONLY as a UI/event entry point.
        await RequestReplyAsync(context, model);
    }

    /// <summary>
    /// Requests a new model reply using the current UI input field as the user message.
    /// This method is "safe async": exceptions are handled and UI state is restored in a finally block.
    /// </summary>
    public async Task RequestReplyAsync(List<ChatMessage> context, ModelID model)
    {
        if (_isWaiting) return;

        if (_chatController == null)
        {
            Debug.LogWarning($"[{nameof(LLMService)}] Missing ChatController on '{name}'.", this);
            return;
        }

        string userText = _chatController.UserInput;
        if (string.IsNullOrWhiteSpace(userText))
            return;

        _isWaiting = true;
        _chatController.DisableUI();

        try
        {
            await SendAndHandleReplyAsync(userText, context, model);
        }
        catch (Exception e)
        {
            _chatController.AppendStringMessage("Sorry, I’m having trouble right now. Want to try again?", user: false);
            Debug.LogError(e);
        }
        finally
        {
            _isWaiting = false;
            _chatController.ResetUI();
        }
    }

    private async Task SendAndHandleReplyAsync(string userText, List<ChatMessage> context, ModelID model)
    {
        // Ensure we have a mutable list; treat incoming context as read-only.
        var msgs = context != null ? new List<ChatMessage>(context) : new List<ChatMessage>();

        // Add the user's message.
        msgs.Add(new ChatMessage { Role = "user", Content = userText });

        if (_logRequests)
            Debug.Log($"[{nameof(LLMService)}] Requesting reply with model={model} messages={msgs.Count}.", this);

        var completionResponse = await _openAi.CreateChatCompletion(
            new CreateChatCompletionRequest
            {
                Model = GetModel(model),
                Messages = msgs,
                Temperature = _temperature
            }
        );

        if (completionResponse.Choices == null || completionResponse.Choices.Count == 0)
            throw new InvalidOperationException("OpenAI returned no choices.");

        var assistantMessage = completionResponse.Choices[0].Message;
        assistantMessage.Content = assistantMessage.Content?.Trim();

        if (_logResponses)
            Debug.Log($"[{nameof(LLMService)}] Assistant reply: {assistantMessage.Content}", this);

        // Persist BOTH user + assistant in LLMService history so future turns have full history.
        _messages = msgs;
        _messages.Add(assistantMessage);

        ParseAndDisplay(assistantMessage);
    }

    /// <summary>
    /// Parses assistant content that may be:
    /// 1) Raw chat text
    /// 2) JSON content in the schema: { "response": "..." }
    /// 
    /// Then checks for special tags to notify gameplay.
    /// </summary>
    private void ParseAndDisplay(ChatMessage assistantMessage)
    {
        if (_chatController == null) return;

        string? content = assistantMessage.Content;
        if (string.IsNullOrWhiteSpace(content))
            return;

        string raw = content.Trim();
        string displayText = TryExtractResponseField(raw) ?? raw;

        _chatController.AppendStringMessage(displayText, user: false);

        // Tag detection should inspect the RAW model output, not the parsed/cleaned display message.
        CheckForTags(raw);
    }

    /// <summary>
    /// Attempts to parse the model output as JSON matching <see cref="Response"/>.
    /// Returns the "response" field if present; otherwise null.
    /// </summary>
    private static string? TryExtractResponseField(string raw)
    {
        // JsonUtility is strict: it will fail if the model adds extra keys or formatting.
        // That's fine—this method is best-effort and falls back to raw text.
        try
        {
            var parsed = JsonUtility.FromJson<Response>(raw);
            if (!string.IsNullOrWhiteSpace(parsed?.response))
                return parsed.response.Trim();
        }
        catch
        {
            // ignored: fallback handled by caller
        }

        return null;
    }

    /// <summary>
    /// Detects special tags embedded in the assistant content and notifies other systems.
    /// 
    /// Tag formats:
    /// - [[TREC_RECEIVED:ABC-123]]
    /// - [[HANDOFF_COMPLETE]]
    /// </summary>
    private void CheckForTags(string rawContent)
    {
        // If a tag isn't present, do nothing.
        Match trecMatch = TrecReceivedTagRegex.Match(rawContent);
        bool handoffComplete = HandoffCompleteTagRegex.IsMatch(rawContent);

        if (!trecMatch.Success && !handoffComplete)
            return;

        // Only valid when TREC_RECEIVED tag is present.
        string trecNumber = trecMatch.Success ? trecMatch.Groups["num"].Value : string.Empty;

        // IMPORTANT: This hard-coded child lookup is fragile.
        // If you can, serialize a reference to CallTrainingManager instead.
        // (Still no new scripts; this is just a field.)
        Transform? child = transform.childCount > 1 ? transform.GetChild(1) : null;
        if (child == null || !child.TryGetComponent(out CallTrainingManager manager))
        {
            Debug.LogWarning($"[{nameof(LLMService)}] Could not locate CallTrainingManager at child index 1 on '{name}'.", this);
            return;
        }

        manager.OnTrecNumberReceived(trecNumber);
    }

    /// <summary>
    /// Generates names and a callback number for a mock call.
    /// Returns a <see cref="CallIdentity"/> or throws if parsing fails.
    /// </summary>
    public async Task<CallIdentity> GenerateCallIdentityAsync()
    {
        var bootstrapMessages = new List<ChatMessage>
        {
            new ChatMessage
            {
                Role = "system",
                Content =
                    "Generate realistic call identity fields.\n" +
                    "Return ONLY valid JSON. No extra text.\n" +
                    "Schema:\n" +
                    "{\n" +
                    "  \"medic_name\": \"First Last\",\n" +
                    "  \"doctor_name\": \"First Last\",\n" +
                    "  \"patient_name\": \"First Last\",\n" +
                    "  \"callback_number\": \"###-###-####\"\n" +
                    "}\n"
            },
            new ChatMessage
            {
                Role = "user",
                Content = "Generate now."
            }
        };

        var resp = await _openAi.CreateChatCompletion(new CreateChatCompletionRequest
        {
            Model = GetModel(ModelID.base_model),
            Messages = bootstrapMessages,
            Temperature = 0.8f // Higher is fine: it's just names/phone.
        });

        if (resp.Choices == null || resp.Choices.Count == 0)
            throw new InvalidOperationException("OpenAI returned no choices.");

        string? json = resp.Choices[0].Message.Content?.Trim();
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("OpenAI returned an empty identity payload.");

        // Newtonsoft is more tolerant than JsonUtility for real-world model output.
        CallIdentity? obj = Newtonsoft.Json.JsonConvert.DeserializeObject<CallIdentity>(json);
        if (obj == null)
            throw new InvalidOperationException("Failed to deserialize CallIdentity from model output.");

        // Return the parsed identity (no need to copy fields into a new instance).
        return obj;
    }

    public static string GetModel(ModelID model)
    {
        switch (model)
        {
            default:
            case ModelID.base_model:
                return "gpt-4o-mini";

            case ModelID.ft_quiz_feedback_v1:
                return "ft:gpt-4.1-nano-2025-04-14:personal:trec-quiz-feedback-v1:CzqFiMBx";
        }
    }

    public void SetMessages(List<ChatMessage> newChatMessages)
    {
        ResetMessages();
        _messages = newChatMessages;
    }
}

[Serializable]
public class CallIdentity
{
    public string medic_name = "";
    public string doctor_name = "";
    public string patient_name = "";
    public string callback_number = "";
}

[Serializable]
public class Response
{
    public string response = "";
}

public enum ModelID
{
    base_model,
    ft_quiz_feedback_v1
}

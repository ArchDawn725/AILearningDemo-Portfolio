using OpenAI;
using UnityEngine;
using UnityEngine.UI;

#nullable enable

/// <summary>
/// Very small chat UI controller that:
/// - Reads user input from an <see cref="InputField"/>
/// - Instantiates a "sent" or "received" prefab under a <see cref="ScrollRect"/> content transform
/// - Grows the content height and keeps the scroll pinned to bottom
///
/// Assumptions about prefab structure:
/// - The message Text component is located at: item.GetChild(0).GetChild(0).GetComponent<Text>()
///   If that hierarchy changes, update <see cref="TrySetMessageText"/> to match.
/// </summary>
public sealed class ChatController : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private InputField? _inputField;
    [SerializeField] private Button? _sendButton;
    [SerializeField] private ScrollRect? _scrollRect;

    [Header("Message Prefabs")]
    [Tooltip("Prefab for user messages.")]
    [SerializeField] private RectTransform? _sentMessagePrefab;

    [Tooltip("Prefab for assistant/system messages.")]
    [SerializeField] private RectTransform? _receivedMessagePrefab;

    [Header("Debug")]
    [SerializeField] private bool _logMessages = false;

    private float _contentHeight;

    /// <summary>
    /// Current trimmed input text (empty string if UI ref is missing).
    /// </summary>
    public string UserInput => _inputField != null ? _inputField.text.Trim() : string.Empty;

    /// <summary>
    /// Appends an OpenAI ChatMessage to the UI. Treats role "user" as sent; everything else as received.
    /// </summary>
    public void AppendChatMessage(ChatMessage message)
    {
        if (message.ToString() == string.Empty)
        {
            Debug.LogWarning($"[{nameof(ChatController)}] Tried to append a null ChatMessage.", this);
            return;
        }

        bool isUser = string.Equals(message.Role, "user", System.StringComparison.OrdinalIgnoreCase);
        AppendMessageInternal(message.Content, isUser, roleLabel: message.Role);
    }

    /// <summary>
    /// Appends a raw string message to the UI.
    /// </summary>
    public void AppendStringMessage(string message, bool user)
    {
        AppendMessageInternal(message, user, roleLabel: user ? "user" : "assistant");
    }

    /// <summary>
    /// Disables chat input and send button (e.g., when a flow ends or while waiting).
    /// </summary>
    public void DisableUI()
    {
        if (_sendButton != null) _sendButton.interactable = false;

        if (_inputField != null)
        {
            _inputField.text = string.Empty;
            _inputField.interactable = false;
        }
    }

    /// <summary>
    /// Re-enables chat input and send button.
    /// </summary>
    public void ResetUI()
    {
        if (_sendButton != null) _sendButton.interactable = true;
        if (_inputField != null) _inputField.interactable = true;
    }

    /// <summary>
    /// Clears all instantiated message items and resets the scroll content height.
    /// </summary>
    public void Clear()
    {
        RectTransform? content = GetContent();
        if (content == null) return;

        for (int i = content.childCount - 1; i >= 0; i--)
            Destroy(content.GetChild(i).gameObject);

        _contentHeight = 0f;
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, _contentHeight);
    }

    /// <summary>
    /// Convenience hook for your button: appends the current input as a user message.
    /// (Does not clear the field; your flow might want to keep it, but you can change that.)
    /// </summary>
    public void AppendTextField()
    {
        if (_inputField == null)
        {
            Debug.LogWarning($"[{nameof(ChatController)}] Missing InputField reference on '{name}'.", this);
            return;
        }

        AppendStringMessage(_inputField.text, user: true);
    }

    private void AppendMessageInternal(string message, bool isUser, string roleLabel)
    {
        RectTransform? content = GetContent();
        if (content == null) return;

        RectTransform? prefab = isUser ? _sentMessagePrefab : _receivedMessagePrefab;
        if (prefab == null)
        {
            Debug.LogWarning(
                $"[{nameof(ChatController)}] Missing message prefab for {(isUser ? "sent" : "received")} on '{name}'.",
                this);
            return;
        }

        if (_logMessages)
            Debug.Log($"[{nameof(ChatController)}] Appending {roleLabel} message: {message}", this);

        // Create item
        RectTransform item = Instantiate(prefab, content);

        // Set message text (safe + centralized so hierarchy changes are easy to update)
        if (!TrySetMessageText(item, message))
        {
            Debug.LogWarning(
                $"[{nameof(ChatController)}] Could not find Text component in message prefab hierarchy. " +
                $"Update {nameof(TrySetMessageText)} to match your prefab structure.",
                this);
        }

        // Position + measure
        item.anchoredPosition = new Vector2(0f, -_contentHeight);

        // Force layout rebuild so sizeDelta is correct *this frame*.
        LayoutRebuilder.ForceRebuildLayoutImmediate(item);

        _contentHeight += item.sizeDelta.y;
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, _contentHeight);

        // Pin to bottom (important after resizing content)
        if (_scrollRect != null)
            _scrollRect.verticalNormalizedPosition = 0f;
    }

    private RectTransform? GetContent()
    {
        if (_scrollRect == null)
        {
            Debug.LogWarning($"[{nameof(ChatController)}] Missing ScrollRect reference on '{name}'.", this);
            return null;
        }

        if (_scrollRect.content == null)
        {
            Debug.LogWarning($"[{nameof(ChatController)}] ScrollRect content is not assigned on '{name}'.", this);
            return null;
        }

        return _scrollRect.content;
    }

    /// <summary>
    /// Finds and sets the Text component inside the instantiated message item.
    /// Current prefab path assumption: item -> child(0) -> child(0) -> Text
    /// If you change your prefab, update this method rather than touching layout logic.
    /// </summary>
    private static bool TrySetMessageText(RectTransform item, string message)
    {
        // Keep your current hierarchy assumption, but make it safe.
        if (item.childCount <= 0) return false;

        Transform a = item.GetChild(0);
        if (a.childCount <= 0) return false;

        Transform b = a.GetChild(0);

        if (!b.TryGetComponent(out Text text))
            return false;

        text.text = message;
        return true;
    }
}

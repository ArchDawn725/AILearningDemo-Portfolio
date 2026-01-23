using OpenAI;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

#nullable enable

/// <summary>
/// Uses an LLM to enhance trainee feedback after a deterministic grader has already decided:
/// - correctness
/// - score/max_score
/// - correct_answer + any normalized fields
///
/// The LLM is ONLY allowed to "pretty up" the feedback text.
/// This class must never alter the locked grading decision.
/// </summary>
public sealed class LLMFeedbackWriter
{
    private readonly OpenAIApi _openAi;
    private readonly ModelID _model;

    // Keep these consistent so your training product behaves predictably.
    private const float Temperature = 0.2f;

    public LLMFeedbackWriter(OpenAIApi openAi, ModelID model)
    {
        _openAi = openAi ?? throw new ArgumentNullException(nameof(openAi));
        _model = model;
    }

    /// <summary>
    /// Enhances feedback using the LLM. Deterministic grading fields remain locked.
    ///
    /// Behavior:
    /// - If the LLM returns valid JSON, we apply feedback_short/feedback_long only.
    /// - If JSON parsing fails, we store the raw text into feedback_long (best-effort fallback).
    /// - If the answer is incorrect, we ensure feedback_short includes the correct answer.
    /// </summary>
    public async Task<GradingResult> AddFeedbackAsync(QuestionAttempt attempt, GradingResult locked)
    {
        if (attempt == null) throw new ArgumentNullException(nameof(attempt));
        if (locked == null) throw new ArgumentNullException(nameof(locked));

        List<ChatMessage> messages = BuildMessages(attempt, locked);

        var completion = await _openAi.CreateChatCompletion(new CreateChatCompletionRequest
        {
            Model = LLMService.GetModel(_model),
            Messages = messages,
            Temperature = Temperature
        });

        string? content = completion.Choices != null && completion.Choices.Count > 0
            ? completion.Choices[0].Message.Content?.Trim()
            : null;

        if (string.IsNullOrWhiteSpace(content))
            return locked;

        // Apply patch safely. We mutate 'locked' because the calling code appears to treat it as the final result.
        // If you later want immutability, clone 'locked' here and return the clone.
        if (TryApplyJsonPatch(content, locked))
            return locked;

        // Fallback: if parsing fails, store raw text as long feedback.
        locked.feedback_long = content;

        EnsureCorrectAnswerMention(locked);
        return locked;
    }

    private static bool TryApplyJsonPatch(string content, GradingResult locked)
    {
        try
        {
            var patch = JsonUtility.FromJson<FeedbackPatch>(content);
            if (patch == null) return false;

            if (!string.IsNullOrWhiteSpace(patch.feedback_short))
                locked.feedback_short = patch.feedback_short.Trim();

            if (!string.IsNullOrWhiteSpace(patch.feedback_long))
                locked.feedback_long = patch.feedback_long.Trim();

            // confidence is currently unused, but we parse it to enforce schema and allow future use.
            // float confidence = patch.confidence;

            EnsureCorrectAnswerMention(locked);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Ensures incorrect results always include the correct answer in feedback_short.
    /// This is important for training usefulness and to keep UI behavior consistent.
    /// </summary>
    private static void EnsureCorrectAnswerMention(GradingResult locked)
    {
        if (locked.is_correct)
            return;

        string correct = locked.correct_answer ?? string.Empty;
        if (string.IsNullOrWhiteSpace(correct))
            return;

        string shortText = locked.feedback_short ?? string.Empty;

        // If the model already included something like "Correct answer:", leave it alone.
        if (shortText.IndexOf("correct answer", StringComparison.OrdinalIgnoreCase) >= 0)
            return;

        locked.feedback_short = $"Incorrect. Correct answer: {correct}.";
    }

    private static List<ChatMessage> BuildMessages(QuestionAttempt attempt, GradingResult locked)
    {
        return new List<ChatMessage>
        {
            new ChatMessage
            {
                Role = "system",
                Content =
                    "You are a training quiz feedback assistant.\n" +
                    "Return ONLY valid JSON matching this schema exactly:\n" +
                    "{ \"feedback_short\": \"...\", \"feedback_long\": \"...\", \"confidence\": 0.0 }\n" +
                    "Rules:\n" +
                    "- Use only the provided facts.\n" +
                    "- Do NOT change correctness or score.\n" +
                    "- If incorrect, explicitly state the correct answer.\n" +
                    "- Keep feedback_short to 1-2 sentences.\n" +
                    "- Do not include markdown.\n" +
                    "- Do not include extra keys.\n"
            },
            new ChatMessage
            {
                Role = "user",
                Content = BuildPayload(attempt, locked)
            }
        };
    }

    private static string BuildPayload(QuestionAttempt attempt, GradingResult locked)
    {
        // Attempt.quiz_type.ToString() should never be null, but we guard anyway.
        string quizType = (attempt.quiz_type.ToString() ?? string.Empty).Trim().ToLowerInvariant();

        var sb = new StringBuilder();

        sb.AppendLine("TASK: Write trainee feedback for a training quiz.");
        sb.AppendLine();

        sb.AppendLine("QUIZ_TYPE:");
        sb.AppendLine(quizType);
        sb.AppendLine();

        sb.AppendLine("QUESTION_TEXT:");
        sb.AppendLine(attempt.question_text ?? string.Empty);
        sb.AppendLine();

        sb.AppendLine("TRAINEE_ANSWER (raw):");
        sb.AppendLine(attempt.trainee_answer ?? string.Empty);
        sb.AppendLine();

        sb.AppendLine("ANSWER_KEY (locked, do not change):");
        sb.AppendLine($"- is_correct: {locked.is_correct}");
        sb.AppendLine($"- score: {locked.score}/{locked.max_score}");
        sb.AppendLine($"- correct_answer: {locked.correct_answer ?? string.Empty}");
        sb.AppendLine($"- normalized_answer: {locked.normalized_answer ?? string.Empty}");
        sb.AppendLine($"- normalized_correct_answer: {locked.normalized_correct_answer ?? string.Empty}");
        sb.AppendLine();

        sb.AppendLine("CONSTRAINTS:");
        AppendConstraints(sb, quizType);
        sb.AppendLine();

        sb.AppendLine("STYLE_RULES:");
        sb.AppendLine("- feedback_short must be 1–2 sentences.");
        sb.AppendLine("- feedback_long must be 2–4 sentences.");
        sb.AppendLine("- If is_correct is false, feedback_short must include: \"Correct answer: <...>\".");
        sb.AppendLine("- Use only the facts in QUESTION_TEXT, TRAINEE_ANSWER, and ANSWER_KEY.");
        sb.AppendLine("- Do not include markdown or extra keys. Output JSON only.");
        sb.AppendLine();

        return sb.ToString();
    }

    private static void AppendConstraints(StringBuilder sb, string quizType)
    {
        switch (quizType)
        {
            case "priority":
                sb.AppendLine("- Valid priorities are P1, P2, P3 (or 1, 2, 3).");
                sb.AppendLine("- If trainee_answer is outside this set (e.g., 4, 5), explicitly say it is invalid.");
                sb.AppendLine("- If incorrect, explain briefly how to format the answer next time (P1/P2/P3).");
                break;

            case "specialty":
                sb.AppendLine("- Use the correct specialty name exactly as given in correct_answer.");
                sb.AppendLine("- If incorrect, give a brief reason why the correct specialty fits the injury.");
                sb.AppendLine("- If trainee chose an obviously unrelated specialty, mention that mismatch briefly.");
                break;

            case "destination":
                sb.AppendLine("- Use the correct destination exactly as given in correct_answer.");
                sb.AppendLine("- If incorrect, include one short tip about how to choose the correct facility (capability/level).");
                break;

            case "scenario":
                sb.AppendLine("- Provide feedback on each required component (DEST, PRIO, SPEC) based on correct_answer.");
                sb.AppendLine("- If any component is wrong or missing, list the correct values.");
                break;

            default:
                sb.AppendLine("- Follow ANSWER_KEY exactly.");
                break;
        }
    }

    [Serializable]
    private sealed class FeedbackPatch
    {
        public string feedback_short = "";
        public string feedback_long = "";
        public float confidence;
    }
}

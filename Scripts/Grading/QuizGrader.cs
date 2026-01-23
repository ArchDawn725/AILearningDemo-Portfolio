using System;
using System.Collections.Generic;
using System.Threading.Tasks;

#nullable enable

/// <summary>
/// Deterministic quiz grader.
/// 
/// Goals:
/// - Produce stable, repeatable grading results (no LLM involved here).
/// - Normalize trainee input and expected answers into comparable forms.
/// - Return compact feedback suitable for UI.
/// 
/// Conventions:
/// - For non-scenario quizzes, max_score = 1.
/// - For scenario quizzes, max_score = 3 (DEST, PRIO, SPEC).
/// - normalized_answer / normalized_correct_answer are the comparison values.
/// - correct_answer is kept as the human-facing "expected" answer (when available).
/// </summary>
public sealed class QuizGrader
{
    public Task<GradingResult> GradeAnswerAsync(QuestionAttempt attempt)
    {
        if (attempt == null) throw new ArgumentNullException(nameof(attempt));

        string quizType = attempt.quiz_type.ToString().Trim().ToLowerInvariant();

        string expectedNormalized = NormalizeByType(quizType, attempt.correct_answer);
        string givenNormalized = NormalizeByType(quizType, attempt.trainee_answer);

        bool correct = !string.IsNullOrEmpty(expectedNormalized) && expectedNormalized == givenNormalized;

        return Task.FromResult(new GradingResult
        {
            is_correct = correct,
            score = correct ? 1 : 0,
            max_score = 1,

            normalized_answer = givenNormalized,
            normalized_correct_answer = expectedNormalized,

            // Keep correct_answer as the "pretty" expected answer for display.
            // For destination, ideally this would be a canonical ID, but for now we display a prettified string.
            correct_answer = Pretty(quizType, expectedNormalized),

            feedback_short = correct
                ? "Correct."
                : $"Incorrect. Correct answer: {Pretty(quizType, expectedNormalized)}.",

            feedback_long = string.Empty // optionally filled later by LLMFeedbackWriter
        });
    }

    public Task<GradingResult> GradeScenarioAnswerAsync(QuestionAttempt attempt)
    {
        if (attempt == null) throw new ArgumentNullException(nameof(attempt));

        var expectedMap = ParseKeyValuePairs(attempt.correct_answer);
        var givenMap = ParseKeyValuePairs(attempt.trainee_answer);

        // Normalize each field
        string expDest = NormalizeText(Get(expectedMap, "DEST"));
        string gotDest = NormalizeText(Get(givenMap, "DEST"));

        string expPrio = NormalizePriority(Get(expectedMap, "PRIO"));
        string gotPrio = NormalizePriority(Get(givenMap, "PRIO"));

        string expSpec = NormalizeSpecialty(Get(expectedMap, "SPEC"));
        string gotSpec = NormalizeSpecialty(Get(givenMap, "SPEC"));

        int destScore = (!string.IsNullOrEmpty(expDest) && expDest == gotDest) ? 1 : 0;
        int prioScore = (!string.IsNullOrEmpty(expPrio) && expPrio == gotPrio) ? 1 : 0;
        int specScore = (!string.IsNullOrEmpty(expSpec) && expSpec == gotSpec) ? 1 : 0;

        int total = destScore + prioScore + specScore;
        bool correct = total == 3;

        return Task.FromResult(new GradingResult
        {
            is_correct = correct,
            score = total,
            max_score = 3,

            normalized_answer = $"DEST={gotDest}|PRIO={gotPrio}|SPEC={gotSpec}",
            normalized_correct_answer = $"DEST={expDest}|PRIO={expPrio}|SPEC={expSpec}",

            // correct_answer here is presented in a user-friendly way.
            // If you later store DEST as an ID, you can swap Pretty() to map ID -> display name.
            correct_answer = $"DEST={expDest}, PRIO={expPrio}, SPEC={Pretty("specialty", expSpec)}",

            feedback_short = correct
                ? "Correct."
                : $"Incorrect. Correct answers: DEST={expDest}, PRIO={expPrio}, SPEC={Pretty("specialty", expSpec)}.",

            feedback_long = string.Empty
        });
    }

    // -------------------------
    // Parsing helpers
    // -------------------------

    /// <summary>
    /// Parses "KEY=VALUE|KEY=VALUE" into a case-insensitive dictionary.
    /// Used for scenario answers like "DEST=OU|PRIO=P1|SPEC=HAND".
    /// </summary>
    private static Dictionary<string, string> ParseKeyValuePairs(string? raw)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw)) return dict;

        foreach (var part in raw.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2, StringSplitOptions.RemoveEmptyEntries);
            if (kv.Length != 2) continue;

            string key = kv[0].Trim();
            string value = kv[1].Trim();

            if (key.Length == 0) continue;

            dict[key] = value;
        }

        return dict;
    }

    private static string Get(Dictionary<string, string> map, string key)
        => map != null && map.TryGetValue(key, out var value) ? value : string.Empty;

    // -------------------------
    // Normalization by quiz type
    // -------------------------

    private static string NormalizeByType(string quizType, string? raw)
    {
        return quizType switch
        {
            "priority" => NormalizePriority(raw),
            "specialty" => NormalizeSpecialty(raw),
            "destination" => NormalizeText(raw), // best if you store correct_answer as a canonical ID
            _ => NormalizeText(raw)
        };
    }

    /// <summary>
    /// Normalizes priorities to P1/P2/P3.
    /// Accepts: "P1", "1", "priority 1", "Priority-One", "one", etc.
    /// Returns empty string if no valid priority detected.
    /// </summary>
    private static string NormalizePriority(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string s = raw.Trim().ToLowerInvariant()
            .Replace("priority", string.Empty)
            .Replace("-", " ")
            .Replace("_", " ")
            .Trim();

        // Word numbers -> digits
        s = s.Replace("one", "1").Replace("two", "2").Replace("three", "3");

        // Find first priority digit
        foreach (char c in s)
        {
            if (c == '1' || c == '2' || c == '3')
                return $"P{c}";
        }

        return string.Empty;
    }

    /// <summary>
    /// Normalizes specialty strings to a canonical uppercase token.
    /// Uses broad substring matching to catch common trainee shorthand.
    /// </summary>
    private static string NormalizeSpecialty(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string s = raw.Trim().ToLowerInvariant()
            .Replace("-", " ")
            .Replace("_", " ")
            .Trim();

        // Common shorthand / partial matching
        if (s.Contains("neuro")) return "NEUROSURGERY";
        if (s.Contains("ortho")) return "ORTHOPEDICS";
        if (s.Contains("ophth")) return "OPHTHALMOLOGY";
        if (s.Contains("hand")) return "HAND";
        if (s.Contains("burn")) return "BURN";
        if (s.Contains("face") || s.Contains("ent") || s.Contains("omfs")) return "FACE";
        if (s.Contains("general") || s.Contains("trauma")) return "GENERAL_SURGERY";

        // Fallback: normalize to TOKEN_CASE
        return s.Replace(" ", "_").ToUpperInvariant();
    }

    /// <summary>
    /// Normalizes arbitrary text by:
    /// - lowercasing
    /// - replacing punctuation with spaces
    /// - collapsing whitespace
    /// 
    /// This is intentionally simple and safe for deterministic grading.
    /// </summary>
    private static string NormalizeText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string s = raw.Trim().ToLowerInvariant();

        char[] chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (!(char.IsLetterOrDigit(chars[i]) || char.IsWhiteSpace(chars[i])))
                chars[i] = ' ';
        }

        return string.Join(" ", new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Converts normalized tokens into nicer display strings for UI feedback.
    /// </summary>
    private static string Pretty(string quizType, string normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized)) return string.Empty;

        return quizType == "specialty"
            ? normalized.Replace("_", " ")
            : normalized;
    }
}

// -------------------------
// Data models
// -------------------------

[Serializable]
public sealed class QuestionAttempt
{
    public string quiz_id = "";
    public QuizType quiz_type; // priority | specialty | destination | scenario | etc.
    public int question_index;
    public string question_text = "";
    public string trainee_answer = "";
    public string correct_answer = ""; // expected form (ideally IDs for destination)
}

[Serializable]
public sealed class GradingResult
{
    public bool is_correct;
    public int score;
    public int max_score;

    // Comparison values (deterministic grader output)
    public string normalized_answer = "";
    public string normalized_correct_answer = "";

    // Human-facing expected answer (may be the normalized value if no better form is available)
    public string correct_answer = "";

    // Feedback (short always present; long optionally filled by LLM)
    public string feedback_short = "";
    public string feedback_long = "";
}

using OpenAI;
using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Handles grading + save bookkeeping for a single quiz session.
/// 
/// Responsibilities:
/// - Creates a QuizSave for the current run (SetUpSave)
/// - Grades each question deterministically (QuizGrader)
/// - Optionally enhances trainee feedback using an LLM (LLMFeedbackWriter)
/// - Writes each attempt into the QuizSave and persists it (QuizSaveManager)
/// 
/// Notes:
/// - This class does NOT generate questions. QuizManager is responsible for that.
/// - For Scenario questions we canonicalize BOTH the trainee answer and the correct answer into the same key format
///   so grading is stable and doesn't drift over time.
/// </summary>
public class QuizGradesManager : MonoBehaviour
{
    private readonly OpenAIApi openai = new OpenAIApi();

    private QuizSave currentSave;
    private string currentQuizId;

    [HideInInspector] public int currentIndex;
    [HideInInspector] public string currentQuestionText;
    [HideInInspector] public string answerInput;

    [HideInInspector] public ScenarioParams currentScenario;

    private ChatController chatController;

    private void Start()
    {
        chatController = transform.parent.GetComponent<ChatController>();
    }

    /// <summary>
    /// Creates a new in-memory save object for this quiz session.
    /// Call once at quiz start.
    /// </summary>
    public void SetUpSave(QuizType type, Difficulty difficulty)
    {
        currentQuizId = Guid.NewGuid().ToString();

        currentSave = new QuizSave
        {
            save_id = Guid.NewGuid().ToString(),
            quiz_id = currentQuizId,
            trainee_id = "",
            quiz_type = $"{type}_{difficulty}",
            difficulty = "placeholder", // keep until you formalize difficulty on save
            started_at_utc = DateTime.UtcNow.ToString("o"),
            finished_at_utc = "",
            total_questions = 10,
            is_completed = false
        };
    }

    /// <summary>
    /// Grades the current question using deterministic logic and then uses the LLM to improve feedback.
    /// This is the main entry point called by QuizManager.
    /// </summary>
    public async Task<GradingResult> GradeQuestion(QuizType type)
    {
        if (currentScenario == null)
            throw new Exception("[QuizGradesManager] currentScenario is null. Did you forget to set it before grading?");

        // Scenario questions have a different answer format (3-part key).
        if (type == QuizType.Scenario)
            return await GradeScenarioQuestion();

        string correctAnswer = "";

        switch (type)
        {
            case QuizType.Specialty:
                if (currentScenario.injury == null)
                    throw new Exception("[QuizGradesManager] Specialty quiz: currentScenario.injury is null.");
                correctAnswer = currentScenario.injury.Specialty.ToString(); // enum token
                break;

            case QuizType.Priority:
                // Clamp so we never produce invalid tokens (scenario generation can decrement priority)
                int p = Mathf.Clamp(currentScenario.priority, 1, 3);
                correctAnswer = $"P{p}";
                break;

            case QuizType.Destination:
                correctAnswer = currentScenario.receivingFacility != null ? currentScenario.receivingFacility.name : "";
                break;

            default:
                throw new Exception($"[QuizGradesManager] Unsupported quiz type for GradeQuestion: {type}");
        }

        var attempt = new QuestionAttempt
        {
            quiz_id = currentQuizId,
            quiz_type = type,
            question_index = currentIndex,
            question_text = currentQuestionText,
            trainee_answer = answerInput,
            correct_answer = correctAnswer
        };

        // Deterministic grade
        var grader = new QuizGrader();
        var result = await grader.GradeAnswerAsync(attempt);

        // LLM-enhanced coaching (does NOT alter score/correctness)
        var coach = new LLMFeedbackWriter(openai, ModelID.ft_quiz_feedback_v1);
        result = await coach.AddFeedbackAsync(attempt, result);

        // Persist attempt + summary
        QuickSave(attempt, result);

        Debug.Log($"[QuizGradesManager] GradeResult: Correct={result.is_correct}, Score={result.score}/{result.max_score}");
        return result;
    }

    /// <summary>
    /// Scenario questions require a combined key:
    /// DEST=<normalized>|PRIO=<P#>|SPEC=<SPECIALTY>
    /// 
    /// We canonicalize BOTH the trainee answer and the correct answer using the same parser so comparisons
    /// remain stable and avoid normalization drift across scripts.
    /// </summary>
    public async Task<GradingResult> GradeScenarioQuestion()
    {
        if (currentScenario == null)
            throw new Exception("[QuizGradesManager] Scenario quiz: currentScenario is null.");

        int p = Mathf.Clamp(currentScenario.priority, 1, 3);

        // Build a "raw" correct answer string, then canonicalize it exactly like trainee input.
        string correctRaw =
            $"DEST={currentScenario?.receivingFacility?.name ?? ""} " +
            $"PRIO=P{p} " +
            $"SPEC={currentScenario?.injury?.Specialty.ToString() ?? ""}";

        string correctKey = CanonicalizeScenarioAnswer(correctRaw);
        string traineeKey = CanonicalizeScenarioAnswer(answerInput);

        Debug.Log($"[ScenarioParse] raw='{answerInput}' -> key='{traineeKey}'");
        Debug.Log($"[ScenarioParse] correctRaw='{correctRaw}' -> correctKey='{correctKey}'");

        var attempt = new QuestionAttempt
        {
            quiz_id = currentQuizId,
            quiz_type = QuizType.Scenario,
            question_index = currentIndex,
            question_text = currentQuestionText,
            trainee_answer = traineeKey,
            correct_answer = correctKey
        };

        // Deterministic grade
        var grader = new QuizGrader();
        var result = await grader.GradeScenarioAnswerAsync(attempt);

        // LLM-enhanced coaching (does NOT alter score/correctness)
        var coach = new LLMFeedbackWriter(openai, ModelID.ft_quiz_feedback_v1);
        result = await coach.AddFeedbackAsync(attempt, result);

        // Persist attempt + summary
        QuickSave(attempt, result);

        return result;
    }

    /// <summary>
    /// Appends an attempt to the current quiz save and writes it to disk.
    /// 
    /// Note:
    /// - This method is intentionally synchronous (no awaits). If you later switch to async file I/O, convert it then.
    /// - SpecialtyTested must be reliable. In some question paths currentScenario.specialty might not be set, so we
    ///   derive it from injury when available.
    /// </summary>
    private void QuickSave(QuestionAttempt attempt, GradingResult result)
    {
        if (currentSave == null)
        {
            Debug.LogError("[QuizGradesManager] currentSave is null. Did you call SetUpSave()?");
            return;
        }

        int priority = currentScenario?.injury != null ? currentScenario.injury.Priority : 0;
        int region = currentScenario?.sendingFacility != null ? currentScenario.sendingFacility.region : 0;

        Specialty specialtyTested = currentScenario != null
            ? (currentScenario.injury != null ? currentScenario.injury.Specialty : currentScenario.specialty)
            : default;

        currentSave.attempts.Add(new QuestionAttemptSave
        {
            question_index = attempt.question_index,
            question_text = attempt.question_text,
            trainee_answer = attempt.trainee_answer,
            correct_answer = attempt.correct_answer,
            grading = result,

            SpecialtyTested = specialtyTested,
            PriorityTested = priority,
            RegionTested = region
        });

        QuizSaveManager.SaveQuizAttempt(currentSave);
    }

    /// <summary>
    /// Called by QuizManager when the quiz ends.
    /// Marks the save complete and prints a summary in chat.
    /// </summary>
    public void QuizFinished(QuizType type, Difficulty difficulty)
    {
        if (currentSave == null)
        {
            Debug.LogError("[QuizGradesManager] QuizFinished called but currentSave is null.");
            return;
        }

        currentSave.is_completed = true;
        currentSave.finished_at_utc = DateTime.UtcNow.ToString("o");

        QuizSaveManager.SaveQuizAttempt(currentSave);

        bool passed = QuizSaveManager.HasPassedQuizType($"{type}_{difficulty}");
        QuizSave best = QuizSaveManager.GetBestAttempt($"{type}_{difficulty}");

        float bestPercent = best != null ? best.percent : 0f;

        chatController.AppendStringMessage(
            $"Quiz complete! You have {(passed ? "passed" : "not passed")} the {type} quiz with a score of {bestPercent:F1}%.\n" +
            $"Thank you for participating!",
            false
        );
    }

    // ========================================================================
    // Scenario canonicalization helpers
    // ========================================================================

    /// <summary>
    /// Converts a free-form scenario answer into a canonical combined key:
    /// DEST=<normalized>|PRIO=<P#>|SPEC=<SPECIALTY>
    /// 
    /// Parsing goals:
    /// - Be forgiving to formatting (commas, newlines, "prio:", etc.)
    /// - Avoid accidentally interpreting random numbers (e.g., "GCS 15") as priority
    /// - Allow specialty detection from common shorthand (ortho, neuro, etc.)
    /// - Destination extraction prefers explicit labels ("destination:", "hospital:")
    /// </summary>
    private static string CanonicalizeScenarioAnswer(string rawAnswer)
    {
        rawAnswer ??= "";
        var text = rawAnswer.Trim();

        // Normalize separators: pipes/commas/newlines/semicolons -> spaces
        var flattened = Regex.Replace(text, @"[\r\n\|\;\,]+", " ").Trim();

        // ---------------- PRIORITY ----------------
        string prio = "";
        {
            // direct P1/P2/P3
            var m = Regex.Match(flattened, @"\bP\s*([123])\b", RegexOptions.IgnoreCase);
            if (m.Success) prio = $"P{m.Groups[1].Value}";
            else
            {
                // "priority 2" / "prio 2"
                m = Regex.Match(flattened, @"\b(prio|priority)\s*[:\-]?\s*([123])\b", RegexOptions.IgnoreCase);
                if (m.Success) prio = $"P{m.Groups[2].Value}";
                else
                {
                    // "priority two/three/one"
                    m = Regex.Match(flattened, @"\b(prio|priority)\s*[:\-]?\s*(one|two|three)\b", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        var word = m.Groups[2].Value.ToLowerInvariant();
                        prio = word switch
                        {
                            "one" => "P1",
                            "two" => "P2",
                            "three" => "P3",
                            _ => ""
                        };
                    }
                }
            }
        }

        // ---------------- SPECIALTY ----------------
        string spec = "";
        {
            // Prefer explicit label "specialty: X"
            var m = Regex.Match(flattened, @"\b(spec|specialty)\s*[:\-]?\s*([a-zA-Z_ ]{3,40})", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                var chunk = m.Groups[2].Value;
                chunk = Regex.Split(chunk, @"\b(dest|destination|hospital|receiving|facility|prio|priority)\b", RegexOptions.IgnoreCase)[0];
                spec = NormalizeSpecialtyToken(chunk);
            }
            else
            {
                // Otherwise: detect specialty from any keywords present (order matters inside NormalizeSpecialtyToken)
                spec = NormalizeSpecialtyToken(flattened);
            }
        }

        // ---------------- DESTINATION ----------------
        string dest = "";
        {
            // Prefer explicit destination labels
            var m = Regex.Match(
                flattened,
                @"\b(dest|destination|hospital|facility|receiving|receiving facility)\s*[:\-]?\s*(.+)$",
                RegexOptions.IgnoreCase);

            if (m.Success)
            {
                var chunk = m.Groups[2].Value.Trim();
                chunk = Regex.Split(chunk, @"\b(prio|priority|spec|specialty)\b", RegexOptions.IgnoreCase)[0].Trim();
                dest = NormalizeFreeText(chunk);
            }
            else
            {
                // Fallback: scrub out recognized priority/specialty phrases; treat remainder as destination
                var scrubbed = flattened;

                scrubbed = Regex.Replace(scrubbed, @"\b(prio|priority)\s*[:\-]?\s*(one|two|three|[123])\b", " ", RegexOptions.IgnoreCase);
                scrubbed = Regex.Replace(scrubbed, @"\bP\s*[123]\b", " ", RegexOptions.IgnoreCase);

                scrubbed = Regex.Replace(scrubbed, @"\b(spec|specialty)\s*[:\-]?\s*\w+\b", " ", RegexOptions.IgnoreCase);
                scrubbed = Regex.Replace(scrubbed,
                    @"\b(neuro|neurosurgery|ortho|orthopedics|ophth|ophthalmology|hand|burn|face|facial|ent|omfs|general|trauma)\b",
                    " ",
                    RegexOptions.IgnoreCase);

                scrubbed = Regex.Replace(scrubbed, @"\s{2,}", " ").Trim();
                dest = NormalizeFreeText(scrubbed);
            }
        }

        return $"DEST={dest}|PRIO={prio}|SPEC={spec}";
    }

    /// <summary>
    /// Destination normalization: lowercase, punctuation stripped, collapsed whitespace.
    /// Keep this stable over time so historical saves remain comparable.
    /// </summary>
    private static string NormalizeFreeText(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim().ToLowerInvariant();

        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!(char.IsLetterOrDigit(chars[i]) || char.IsWhiteSpace(chars[i])))
                chars[i] = ' ';

        return string.Join(" ", new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Specialty normalization: accepts common shorthand and returns canonical enum-like tokens.
    /// </summary>
    private static string NormalizeSpecialtyToken(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim().ToLowerInvariant().Replace("-", " ").Replace("_", " ");

        // Common shorthand first
        if (s.Contains("neuro")) return "NEUROSURGERY";
        if (s.Contains("ortho")) return "ORTHOPEDICS";
        if (s.Contains("ophth")) return "OPHTHALMOLOGY";
        if (s.Contains("hand")) return "HAND";
        if (s.Contains("burn")) return "BURN";
        if (s.Contains("face") || s.Contains("facial") || s.Contains("ent") || s.Contains("omfs")) return "FACE";
        if (s.Contains("general") || s.Contains("trauma")) return "GENERAL_SURGERY";

        // Fallback: normalize to ENUM_STYLE
        return s.Trim().Replace(" ", "_").ToUpperInvariant();
    }
}

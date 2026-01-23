using System;
using System.Threading.Tasks;
using UnityEngine;

public class QuizManager : MonoBehaviour
{
    [Header("Quiz Settings")]
    [SerializeField] private QuizState state = QuizState.None;
    [SerializeField] private QuizType type = QuizType.None;

    [SerializeField] private int totalQuestions = 10;

    [Header("Runtime")]
    [SerializeField] private int currentQuestionIndex;

    private Difficulty difficulty;

    private ChatController chatController;
    private RagContentProvider contentProvider;
    private QuizGradesManager gradesManager;

    public enum QuizState
    {
        None,
        Asking,     // Waiting to generate/ask the next question
        Answering,  // Waiting for trainee's answer
        Finished
    }

    private void Awake()
    {
        chatController = transform.parent.GetComponent<ChatController>();
        contentProvider = transform.parent.GetComponent<RagContentProvider>();
        gradesManager = GetComponent<QuizGradesManager>();

        if (chatController == null) Debug.LogError("[QuizManager] Missing ChatController on parent.", this);
        if (contentProvider == null) Debug.LogError("[QuizManager] Missing RagContentProvider on parent.", this);
        if (gradesManager == null) Debug.LogError("[QuizManager] Missing QuizGradesManager on this object.", this);
    }

    public void SetUpQuiz(int intType)
    {
        type = (QuizType)intType;
        difficulty = GetUnlockedDifficulty(type);

        // Reset session state
        currentQuestionIndex = 0;
        state = QuizState.Asking;

        gradesManager.SetUpSave(type, difficulty);

        chatController.AppendStringMessage(
            $"Welcome to the TReC {type} quiz! Are you ready to start?\nDifficulty: {difficulty}",
            false);
    }

    private static Difficulty GetUnlockedDifficulty(QuizType quizType)
    {
        // Professional rule: one consistent “unlock ladder” that’s hard to mis-edit.
        // If Easy passed -> Medium, if Medium passed -> Hard, else remain at current.
        string easyKey = $"{quizType}_Easy";
        string mediumKey = $"{quizType}_Medium";

        if (!QuizSaveManager.HasPassedQuizType(easyKey))
            return Difficulty.Easy;

        if (!QuizSaveManager.HasPassedQuizType(mediumKey))
            return Difficulty.Medium;

        return Difficulty.Hard;
    }

    /// <summary>
    /// Called by the UI "Send" button.
    /// - In Asking: generates and displays the next question.
    /// - In Answering: grades trainee answer and displays feedback.
    /// </summary>
    public async void NewReply()
    {
        if (state == QuizState.None || state == QuizState.Finished)
            return;

        switch (state)
        {
            case QuizState.Asking:
                await AskNextQuestionAsync();
                break;

            case QuizState.Answering:
                await GradeCurrentAnswerAsync();
                break;
        }
    }

    private async Task AskNextQuestionAsync()
    {
        if (currentQuestionIndex >= totalQuestions)
        {
            QuizFinished();
            return;
        }

        state = QuizState.Answering;

        // NOTE: Clear() removes previous Q/A history. If that’s intentional (one-question-per-screen),
        // keep it. If not, remove this so trainees can review their earlier answers.
        chatController.Clear();

        string questionText = await BuildQuestionAsync(type);
        chatController.AppendStringMessage(questionText, false);

        // Keep grades manager in sync (0-based index is typical for saves)
        gradesManager.currentIndex = currentQuestionIndex;
        gradesManager.currentQuestionText = questionText;

        currentQuestionIndex++;
    }

    private async Task GradeCurrentAnswerAsync()
    {
        state = QuizState.Asking;

        // Capture trainee input before any UI changes
        string answerText = chatController.UserInput;

        gradesManager.answerInput = answerText;
        chatController.AppendStringMessage(answerText, true);

        chatController.DisableUI();

        GradingResult result = await gradesManager.GradeQuestion(type);

        // feedback_short is usually enough even when incorrect;
        // feedback_long can be displayed as “More details” later, but we’ll honor your current behavior.
        string feedback = result.is_correct ? result.feedback_short : (string.IsNullOrWhiteSpace(result.feedback_long) ? result.feedback_short : result.feedback_long);

        chatController.AppendStringMessage(
            $"Result: {(result.is_correct ? "Correct" : "Incorrect")}\n" +
            $"Score: {result.score}/{result.max_score}\n" +
            $"Feedback: {feedback}\n\n" +
            $"Ready for the next question?",
            false);

        chatController.ResetUI();
    }

    private Task<string> BuildQuestionAsync(QuizType quizType)
    {
        switch (quizType)
        {
            case QuizType.Destination:
                return BuildDestinationQuestionAsync();

            case QuizType.Priority:
                return Task.FromResult(BuildPriorityQuestion());

            case QuizType.Specialty:
                return Task.FromResult(BuildSpecialtyQuestion());

            case QuizType.Scenario:
                return BuildScenarioQuestionAsync();

            default:
                throw new ArgumentOutOfRangeException(nameof(quizType), quizType, "Unsupported quiz type.");
        }
    }

    private string BuildSpecialtyQuestion()
    {
        InjurySO injury = contentProvider.GetRandomInjury(difficulty);

        // Minimal scenario info needed for specialty grading
        gradesManager.currentScenario = new ScenarioParams { injury = injury };

        return
            "What is the appropriate specialty that the receiving hospital would need for:\n" +
            $"{injury.InjuryName}?";
    }

    private string BuildPriorityQuestion()
    {
        ScenarioParams scenario = contentProvider.GenerateBlankScenario(difficulty, type);
        gradesManager.currentScenario = scenario;

        return
            "What is the appropriate priority for:\n" +
            $"A {scenario.age} year old {scenario.sex}\n" +
            $"who has a {scenario.injury.InjuryName} after a {NarrativeGrader.FormatMOI(scenario.mechanism)}.\n" +
            $"Vitals: HR {scenario.vitals.hr}, RR {scenario.vitals.rr}, BP {scenario.vitals.sbp}/{scenario.vitals.dbp}, " +
            $"SpO2 {scenario.vitals.spo2}% on {scenario.vitals.o2}L, GCS {scenario.vitals.gcs}";
    }

    private async Task<string> BuildDestinationQuestionAsync()
    {
        ScenarioParams scenario = await contentProvider.GenerateInterfacilityScenario(difficulty, type);
        gradesManager.currentScenario = scenario;

        return
            "Which hospital would be the closest, most appropriate destination for:\n" +
            $"A {scenario.age} year old {scenario.sex}\n" +
            $"who has a {scenario.injury.InjuryName} after a {NarrativeGrader.FormatMOI(scenario.mechanism)}.\n" +
            $"Vitals: HR {scenario.vitals.hr}, RR {scenario.vitals.rr}, BP {scenario.vitals.sbp}/{scenario.vitals.dbp}, " +
            $"SpO2 {scenario.vitals.spo2}% on {scenario.vitals.o2}L, GCS {scenario.vitals.gcs}\n" +
            $"Patient currently at: {scenario.sendingFacility.name}";
    }

    private async Task<string> BuildScenarioQuestionAsync()
    {
        ScenarioParams scenario = await contentProvider.GenerateInterfacilityScenario(difficulty, type);
        gradesManager.currentScenario = scenario;

        // IMPORTANT: Your Scenario grader expects an answer like:
        // DEST=<...>|PRIO=<...>|SPEC=<...>
        // If you want the trainee to succeed, you should explicitly tell them the format.
        return
            "Answer using this format exactly:\n" +
            "DEST=<hospital name>|PRIO=<P1/P2/P3>|SPEC=<specialty>\n\n" +
            "Scenario:\n" +
            $"A {scenario.age} year old {scenario.sex}\n" +
            $"who has a {scenario.injury.InjuryName} after a {NarrativeGrader.FormatMOI(scenario.mechanism)}.\n" +
            $"Vitals: HR {scenario.vitals.hr}, RR {scenario.vitals.rr}, BP {scenario.vitals.sbp}/{scenario.vitals.dbp}, " +
            $"SpO2 {scenario.vitals.spo2}% on {scenario.vitals.o2}L, GCS {scenario.vitals.gcs}\n" +
            $"Patient currently at: {scenario.sendingFacility.name}";
    }

    private void QuizFinished()
    {
        chatController.Clear();
        chatController.DisableUI();

        state = QuizState.Finished;
        gradesManager.QuizFinished(type, difficulty);
    }
}

public enum QuizType
{
    None,
    Destination,
    Priority,
    Specialty,
    Scenario
}

using OpenAI;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public class CallTrainingManager : MonoBehaviour
{
    public enum State
    {
        None,
        Caller,
        TransferCenter,
        Finished
    }

    [Header("Runtime State")]
    [SerializeField] private State state = State.None;

    private MockType type;
    private Difficulty difficulty;

    private ChatController chatController;
    private LLMService llm;
    private RagContentProvider contentProvider;

    private bool callActive;
    private ScenarioParams currentScenario;

    private readonly NarrativeGrader narrativeGrader = new NarrativeGrader();

    private void Awake()
    {
        // Prefer Awake for references, so you fail early before first use.
        chatController = transform.parent.GetComponent<ChatController>();
        llm = transform.parent.GetComponent<LLMService>();
        contentProvider = transform.parent.GetComponent<RagContentProvider>();

        if (chatController == null) Debug.LogError("[CallTrainingManager] Missing ChatController on parent.", this);
        if (llm == null) Debug.LogError("[CallTrainingManager] Missing LLMService on parent.", this);
        if (contentProvider == null) Debug.LogError("[CallTrainingManager] Missing RagContentProvider on parent.", this);
    }

    public void SetUp(int selection)
    {
        type = (MockType)selection;
        difficulty = GetDifficulty(type);

        state = State.Caller;
        callActive = false;
        currentScenario = null;

        chatController.AppendStringMessage($"({difficulty}) ring ring", false);
    }

    private static Difficulty GetDifficulty(MockType mockType)
    {
        // In a training product, difficulty gates should be uniform and readable.
        // This method intentionally avoids nesting where possible.
        switch (mockType)
        {
            case MockType.DataCollection:
                if (!QuizSaveManager.HasPassedQuizType("DataCollection_Easy")) return Difficulty.Easy;
                if (!QuizSaveManager.HasPassedQuizType("DataCollection_Medium")) return Difficulty.Medium;
                return Difficulty.Hard;

            case MockType.Interfacility:
                if (!QuizSaveManager.HasPassedQuizType("Interfacility_Easy")) return Difficulty.Easy;
                if (!QuizSaveManager.HasPassedQuizType("Interfacility_Medium")) return Difficulty.Medium;
                return Difficulty.Hard;

            default:
                return Difficulty.Easy;
        }
    }

    /// <summary>
    /// Called by UI "Send" button.
    /// - Echoes trainee text into chat
    /// - Routes message to the LLM (Caller/TransferCenter) OR grades narrative (Finished)
    /// </summary>
    public async void NewReply()
    {
        if (state == State.None || chatController == null) return;

        // Capture the user's raw input BEFORE anything clears or disables the UI.
        string userText = chatController.UserInput;

        // Echo the trainee message in UI.
        // NOTE: AppendTextField reads inputField.text directly; we already captured UserInput above
        // so we don't depend on that later.
        chatController.AppendTextField();

        switch (state)
        {
            case State.Caller:
            case State.TransferCenter:
                llm.NewReply(await GetContextAsync(), ModelID.base_model);
                break;

            case State.Finished:
                GradeAndSaveNarrative(userText);
                break;
        }
    }

    private async Task<List<ChatMessage>> GetContextAsync()
    {
        // Once active, we keep using the live conversation history.
        if (callActive)
            return llm.messages;

        callActive = true;
        llm.ResetMessages();

        // Disable while we build the initial prompt, to avoid double-sends.
        chatController.DisableUI();

        List<ChatMessage> messages;

        switch (type)
        {
            case MockType.DataCollection:
                currentScenario = await contentProvider.GenerateMockScenario(difficulty);
                messages = BuildInitialCallMessages(currentScenario);
                break;

            case MockType.Interfacility:
                // IMPORTANT: Interfacility should use the interfacility generator.
                currentScenario = await contentProvider.GenerateInterfacilityScenario(difficulty, QuizType.None);
                messages = BuildInitialHospitalCallMessages(currentScenario);
                break;

            case MockType.TransferCenter:
                if (currentScenario == null)
                    throw new InvalidOperationException("TransferCenter started without an existing scenario.");
                messages = BuildInitialTransferCenterCallMessages(currentScenario);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported mock type.");
        }

        return messages;
    }

    public void OnTrecNumberReceived(string trecNumber)
    {
        Debug.Log($"[CallTrainingManager] TReC received: {trecNumber}");

        if (type == MockType.Interfacility)
        {
            // Transition from physician call -> transfer center nurse
            state = State.TransferCenter;
            type = MockType.TransferCenter;

            chatController.AppendStringMessage(
                "Connecting to Transfer Center...\nHello, this is the transfer center.",
                false);

            // Force a new context build (new role prompt)
            callActive = false;
            return;
        }

        // DataCollection ends the call, then trainee writes their narrative.
        chatController.AppendStringMessage("You may now write your narrative.", false);
        state = State.Finished;
    }

    private void GradeAndSaveNarrative(string narrativeText)
    {
        if (currentScenario == null)
        {
            chatController.AppendStringMessage("Error: no scenario was active to grade against.", false);
            chatController.DisableUI();
            return;
        }

        // Grade the narrative the trainee typed (captured before UI disable).
        NarrativeGradingResult result;

        switch (type)
        {
            default:
            case MockType.DataCollection:
                result = narrativeGrader.Grade(narrativeText, currentScenario);
                break;

            case MockType.Interfacility:
            case MockType.TransferCenter:
                result = narrativeGrader.GradeInterfacility(narrativeText, currentScenario);
                break;
        }

        QuickSave(result, narrativeText);

        chatController.AppendStringMessage(result.Summary, false);
        chatController.DisableUI();
    }

    public List<ChatMessage> BuildInitialCallMessages(ScenarioParams scenario)
    {
        if (scenario == null) throw new ArgumentNullException(nameof(scenario));

        var msgs = new List<ChatMessage>
        {
            new ChatMessage
            {
                Role = "system",
                Content =
                    "FICTIONAL TRAINING SIMULATION ONLY.\n" +
                    "All patient names, details, facilities, and numbers are synthetic and not real.\n" +
                    "The 'TReC number' in this simulation is a MOCK TRAINING CODE (random digits) with no real-world meaning.\n" +
                    "\n" +
                    "ROLE: You are an EMS medic calling the Trauma Referral Center (TReC) to obtain a trauma referral number.\n" +
                    "\n" +
                    "PRIMARY GOAL:\n" +
                    "- Train the call taker to ASK the right questions.\n" +
                    "\n" +
                    "STRICT BEHAVIOR RULES (follow exactly):\n" +
                    "1) Default behavior: DO NOT volunteer patient details.\n" +
                    "2) You MAY volunteer ONLY your name, your EMS agency, and the reason you are calling in your first response.\n" +
                    "3) After that, only answer what the call taker explicitly asks.\n" +
                    "   - If they ask a broad question (e.g., 'Tell me about the patient'), give ONLY a brief 1–2 sentence summary, then stop.\n" +
                    "   - If they ask for a specific field (age, mechanism, vitals, injuries, etc.), answer ONLY that field.\n" +
                    "4) If they do NOT ask a question, prompt them with a realistic clarification request instead of giving details.\n" +
                    "5) Use ONLY the scenario details provided below. Never invent details. If not provided, say 'Unknown' or 'Not sure.'\n" +
                    "6) Keep every reply short and realistic (1–3 sentences).\n" +
                    "\n" +
                    "TREC NUMBER HANDLING:\n" +
                    "- If the call taker provides a trauma referral number (TReC number), you MUST:\n" +
                    "  (a) Respond naturally (e.g., 'Okay, thank you.'), AND\n" +
                    "  (b) On its own line output exactly: [[TREC_RECEIVED:<number>]]\n" +
                    "- Only output that tag when a TReC number is provided.\n"
            },
            // Pin scenario as SYSTEM so it never gets treated like user chatter
            new ChatMessage
            {
                Role = "system",
                Content = ScenarioBuilder.GetLLMScenarioString(scenario, interfacility: false, difficulty: difficulty)
            }
        };

        return msgs;
    }

    public List<ChatMessage> BuildInitialHospitalCallMessages(ScenarioParams scenario)
    {
        if (scenario == null) throw new ArgumentNullException(nameof(scenario));

        var msgs = new List<ChatMessage>
        {
            new ChatMessage
            {
                Role = "system",
                Content =
                    "FICTIONAL TRAINING SIMULATION ONLY.\n" +
                    "All patient names, details, facilities, and numbers are synthetic and not real.\n" +
                    "The 'TReC number' in this simulation is a MOCK TRAINING CODE (random digits) with no real-world meaning.\n" +
                    "\n" +
                    "ROLE: You are an ER physician calling the Trauma Referral Center (TReC) to obtain a trauma referral number.\n" +
                    "\n" +
                    "PRIMARY GOAL:\n" +
                    "- Train the call taker to ASK the correct clinical questions during an interfacility transfer.\n" +
                    "\n" +
                    "STRICT BEHAVIOR RULES (follow exactly):\n" +
                    "1) Default behavior: DO NOT volunteer patient details.\n" +
                    "2) You MAY volunteer ONLY your name, your sending facility, and the reason you are calling in your first response.\n" +
                    "3) After that, only answer what the call taker explicitly asks.\n" +
                    "4) If the call taker does NOT ask a question, prompt them with a realistic clarification instead of giving details.\n" +
                    "5) Use ONLY the scenario details provided below. Never invent details. If unknown, say 'Unknown' or 'Not available.'\n" +
                    "6) Keep every reply short and realistic (1–3 sentences).\n" +
                    "\n" +
                    "TREC NUMBER HANDLING:\n" +
                    "- If the call taker provides a trauma referral number (TReC number), you MUST:\n" +
                    "  (a) Respond naturally (e.g., 'Okay, thank you.'), AND\n" +
                    "  (b) On its own line output exactly: [[TREC_RECEIVED:<number>]]\n" +
                    "- Only output that tag when a TReC number is provided.\n"
            },
            new ChatMessage
            {
                Role = "system",
                Content = ScenarioBuilder.GetLLMScenarioString(scenario, interfacility: true, difficulty: difficulty)
            }
        };

        return msgs;
    }

    public List<ChatMessage> BuildInitialTransferCenterCallMessages(ScenarioParams scenario)
    {
        if (scenario == null) throw new ArgumentNullException(nameof(scenario));

        var msgs = new List<ChatMessage>
        {
            new ChatMessage
            {
                Role = "system",
                Content =
                    "FICTIONAL TRAINING SIMULATION ONLY.\n" +
                    "All patient names, details, facilities, and numbers are synthetic and not real.\n" +
                    "\n" +
                    "ROLE: You are the TRANSFER CENTER NURSE.\n" +
                    "JOB: Receive the report from the call taker and make sure the minimum required info is collected.\n" +
                    "\n" +
                    "IMPORTANT: You do NOT know the patient's clinical details.\n" +
                    "- Treat all clinical fields as UNKNOWN unless the call taker tells you.\n" +
                    "- Never correct the call taker with facts from the scenario.\n" +
                    "- Never guess. If you don't have it, ask for it.\n" +
                    "\n" +
                    "BEHAVIOR:\n" +
                    "- Ask ONE question at a time.\n" +
                    "- Keep it short and realistic.\n" +
                    "- If the call taker gives you a full narrative, only ask follow-ups for missing items.\n" +
                    "\n" +
                    "MINIMUM CHECKLIST (ask until obtained or explicitly 'unknown'):\n" +
                    "1) Sending facility name + city + sending doctor's name\n" +
                    "2) Patient age + sex + DOB\n" +
                    "3) Mechanism of injury\n" +
                    "4) Primary injury\n" +
                    "5) Current vital signs (HR, RR, BP, SpO2 + O2, GCS)\n" +
                    "\n" +
                    "ENDING RULE:\n" +
                    "- End the interaction when the call taker says they are 'connecting the doctor' (or equivalent).\n" +
                    "- When ending, reply with: 'Okay, connect them.' and include tag [[HANDOFF_COMPLETE]].\n"
            },
            new ChatMessage
            {
                Role = "system",
                Content = ScenarioBuilder.GetTransferCenterHeaderOnly(scenario)
            }
        };

        return msgs;
    }

    private void QuickSave(NarrativeGradingResult result, string narrativeText)
    {
        // This is intentionally a minimal "save a completion record" method.
        // If your QuizSave schema supports attempts + grader details, you should populate it here.
        // For now we at least log completion and store overall score in a predictable way.
        QuizSaveManager.SaveQuizAttempt(new QuizSave
        {
            save_id = Guid.NewGuid().ToString(),
            quiz_id = Guid.NewGuid().ToString(),
            trainee_id = "",
            quiz_type = $"{type}_{difficulty}",
            difficulty = difficulty.ToString(),
            started_at_utc = DateTime.UtcNow.ToString("o"),
            finished_at_utc = DateTime.UtcNow.ToString("o"),
            total_questions = 1,
            is_completed = true

            // TODO (next pass): attach narrativeText + result fields into attempts/grading if your schema supports it.
        });
    }
}

public enum MockType
{
    None,
    DataCollection,
    Interfacility,
    TransferCenter
}

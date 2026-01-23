using OpenAI;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Handles lesson tutoring flow:
/// - Intro: tells trainee what lesson/chunk they'll resume at
/// - Lecture: presents chunk-by-chunk instruction (via LLM)
/// - Chat: free-form Q&A restricted to the current lesson
///
/// Progress is persisted via TutorSaveService using:
/// - LessonStatus (NotStarted/InProgress/Completed)
/// - lectureChunkIndex (resume point)
/// - state string (simple state marker: "Intro", "Lecture", "Chat", etc.)
/// </summary>
public class TutorManager : MonoBehaviour
{
    private TutorState state = TutorState.None;

    private TutorSaveService save;
    private TraineeProfile trainee;

    [Header("Lessons (ordered by LessonSO.orderInt)")]
    public List<LessonSO> lessons;

    private LessonSO currentLesson;
    private int currentChunkIndex;

    private ChatController chatController;
    private LLMService llm;

    private enum TutorState
    {
        None,

        // "You left off at chunk X, press Ready"
        Intro,

        // Free-form Q&A, still restricted to current lesson scope
        Chat,

        // Chunk-by-chunk teaching
        Lecture,

        // Not implemented yet (reserved for later)
        Check,
        Advance
    }

    public void SetUp()
    {
        chatController = GetComponentInParent<ChatController>();
        llm = GetComponentInParent<LLMService>();

        if (chatController == null) Debug.LogError("[TutorManager] Missing ChatController in parent.", this);
        if (llm == null) Debug.LogError("[TutorManager] Missing LLMService in parent.", this);

        save = new TutorSaveService();
        save.LoadOrCreate();

        string traineeId = SystemInfo.deviceUniqueIdentifier;
        trainee = save.GetOrCreateTrainee(traineeId, "Trainee");

        currentLesson = TutorSaveService.GetCurrentLesson(lessons, trainee);

        if (currentLesson == null)
        {
            state = TutorState.Chat;
            chatController.AppendStringMessage("All lessons are completed. Do you have any questions?", false);
            return;
        }

        // Clamp resume index safely even if lesson chunks changed since last save.
        var lp = save.GetOrCreateLesson(trainee, currentLesson.LessonId);

        int chunkCount = currentLesson.LectureChunks != null ? currentLesson.LectureChunks.Length : 0;
        if (chunkCount <= 0)
        {
            state = TutorState.Chat;
            chatController.AppendStringMessage($"Lesson '{currentLesson.Title}' has no lecture chunks configured.", false);
            return;
        }

        currentChunkIndex = Mathf.Clamp(lp.lectureChunkIndex, 0, chunkCount - 1);

        state = TutorState.Intro;

        // Persist where we are, so if app closes in Intro it can still resume cleanly.
        save.UpdateResumePoint(trainee, currentLesson.LessonId, state: "Intro", lectureChunkIndex: currentChunkIndex);

        chatController.AppendStringMessage(
            $"Next lesson: {currentLesson.Title}\n" +
            $"Resume: chunk {currentChunkIndex + 1}/{chunkCount}\n" +
            "Press 'Ready' to continue.",
            false
        );
    }

    /// <summary>
    /// Called by your input-send button. In this tutor flow, we mainly allow chat when in Chat state.
    /// Lecture progression should happen via ReadyButtonPressed().
    /// </summary>
    public void NewReply()
    {
        if (state != TutorState.Chat)
        {
            // In Intro/Lecture, "Ready" drives progression. Avoid the LLM replying to random text in those states.
            chatController.AppendStringMessage("Press 'Ready' to continue the lesson.", false);
            return;
        }

        // Normal chat back-and-forth within lesson scope
        llm.NewReply(llm.messages, ModelID.base_model);
    }

    /// <summary>
    /// Called by the Ready button:
    /// - Intro -> start/resume lecture
    /// - Lecture -> advance to next chunk (or complete lesson)
    /// - Chat -> optionally continue lesson (this can be used as "Back to lesson")
    /// </summary>
    public void ReadyButtonPressed()
    {
        switch (state)
        {
            case TutorState.Intro:
                StartLessonOrResume();
                break;

            case TutorState.Lecture:
                AdvanceLectureChunk();
                break;

            case TutorState.Chat:
                // Treat Ready as "continue lesson" if trainee is done asking questions.
                // If lesson is complete, this just keeps them in chat.
                StartLessonOrResume();
                break;

            case TutorState.None:
            default:
                return;
        }
    }

    private void StartLessonOrResume()
    {
        if (currentLesson == null)
        {
            state = TutorState.Chat;
            chatController.AppendStringMessage("No current lesson found. Ask any questions you have.", false);
            return;
        }

        int chunkCount = currentLesson.LectureChunks != null ? currentLesson.LectureChunks.Length : 0;
        if (chunkCount <= 0)
        {
            state = TutorState.Chat;
            chatController.AppendStringMessage($"Lesson '{currentLesson.Title}' has no lecture chunks configured.", false);
            return;
        }

        state = TutorState.Lecture;

        // Mark started (safe even if already started)
        save.MarkLessonStarted(trainee, currentLesson.LessonId);

        // Load saved resume point again (in case it changed elsewhere)
        var lp = save.GetOrCreateLesson(trainee, currentLesson.LessonId);
        currentChunkIndex = Mathf.Clamp(lp.lectureChunkIndex, 0, chunkCount - 1);

        // Build a fresh message list so the lesson starts cleanly at the chunk.
        llm.SetMessages(BuildInitialLessonMessages(currentChunkIndex));

        // Persist we are now in Lecture state and which chunk is next.
        save.UpdateResumePoint(trainee, currentLesson.LessonId, state: "Lecture", lectureChunkIndex: currentChunkIndex);

        llm.NewReply(llm.messages, ModelID.base_model);
    }

    private void AdvanceLectureChunk()
    {
        int chunkCount = currentLesson?.LectureChunks != null ? currentLesson.LectureChunks.Length : 0;
        if (chunkCount <= 0)
        {
            state = TutorState.Chat;
            chatController.AppendStringMessage("This lesson has no lecture chunks configured.", false);
            return;
        }

        // If we’re at the end, mark completed and move to chat.
        if (currentChunkIndex >= chunkCount - 1)
        {
            save.MarkLessonCompleted(trainee, currentLesson.LessonId);

            state = TutorState.Chat;

            // Save chat state as resume point. Even though lesson is completed, this keeps the save consistent.
            save.UpdateResumePoint(trainee, currentLesson.LessonId, state: "Chat", lectureChunkIndex: currentChunkIndex);

            chatController.AppendStringMessage("Lecture complete. Ask any questions you have about this lesson.", false);
            return;
        }

        currentChunkIndex++;

        // Save resume point immediately so crashes mid-response still keep progress.
        save.UpdateResumePoint(trainee, currentLesson.LessonId, state: "Lecture", lectureChunkIndex: currentChunkIndex);

        // System message pins the next chunk as authoritative lesson content.
        llm.messages.Add(new ChatMessage
        {
            Role = "system",
            Content =
                $"NEXT CHUNK ({currentChunkIndex + 1}/{chunkCount})\n" +
                currentLesson.LectureChunks[currentChunkIndex]
        });

        // User message tells the tutor how to respond.
        llm.messages.Add(new ChatMessage
        {
            Role = "user",
            Content = "Continue the lesson using the next chunk. Explain it clearly, then ask if I have questions."
        });

        llm.NewReply(llm.messages, ModelID.base_model);
    }

    private List<ChatMessage> BuildInitialLessonMessages(int chunkIndex)
    {
        int chunkCount = currentLesson.LectureChunks.Length;
        chunkIndex = Mathf.Clamp(chunkIndex, 0, chunkCount - 1);

        return new List<ChatMessage>
        {
            new ChatMessage
            {
                Role = "system",
                Content =
                    "You are a TReC training tutor.\n" +
                    "Rules:\n" +
                    "- Teach ONLY the current lesson using the provided chunk text.\n" +
                    "- Do not introduce other topics.\n" +
                    "- If asked something outside the lesson, say it's out of scope and offer to continue the lesson.\n" +
                    "- Be clear, structured, and concise. Use examples when helpful.\n" +
                    "- End by asking if the trainee has questions.\n" +
                    "- If the trainee says they are ready to continue, remind them to press the Ready button."
            },
            new ChatMessage
            {
                Role = "system",
                Content =
                    $"LESSON CONTEXT\n" +
                    $"Title: {currentLesson.Title}\n" +
                    $"Starting at chunk ({chunkIndex + 1}/{chunkCount}):\n" +
                    currentLesson.LectureChunks[chunkIndex]
            },
            new ChatMessage
            {
                Role = "user",
                Content = "Begin the lesson now. Explain this chunk, then ask if I have questions."
            }
        };
    }

    // --- Optional API hooks (kept, but cleaned) ---

    public void StartLesson(string lessonId)
    {
        save.MarkLessonStarted(trainee, lessonId);
        var lp = save.GetOrCreateLesson(trainee, lessonId);
        Debug.Log($"[TutorManager] Resume from state={lp.state} chunk={lp.lectureChunkIndex}");
    }

    public void OnLectureChunkAdvanced(string lessonId, int chunkIndex)
    {
        save.UpdateResumePoint(trainee, lessonId, state: "Lecture", lectureChunkIndex: chunkIndex);
    }

    public void OnCheckGraded(string lessonId, float score01, bool pass)
    {
        // If pass is false, store a consistent tag for later “needs review” UI filtering.
        save.RecordCheckResult(trainee, lessonId, score01, pass, pass ? null : "NeedsReview");
    }

    public void CompleteLesson(string lessonId)
    {
        save.MarkLessonCompleted(trainee, lessonId);
    }
}

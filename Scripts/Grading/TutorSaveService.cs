using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

#nullable enable

/// <summary>
/// Handles persistence of tutor progress in a single JSON file under Application.persistentDataPath.
///
/// Storage model:
/// - One save file containing multiple trainees (keyed by traineeId).
/// - Each trainee has a list of lesson progress entries (keyed by lessonId).
///
/// Notes:
/// - Unity's JsonUtility is used, so:
///   - Polymorphism is not supported
///   - Dictionaries are not supported (we store lists)
/// - Writes are done using a temp file + replace to reduce corruption risk.
/// </summary>
public sealed class TutorSaveService
{
    private const string FolderName = "TutorSaves";
    private const string FileName = "tutor_save.json";

    private string SaveFolderPath => Path.Combine(Application.persistentDataPath, FolderName);
    private string SaveFilePath => Path.Combine(SaveFolderPath, FileName);

    public TutorSaveFile Current { get; private set; } = new TutorSaveFile();

    /// <summary>
    /// Loads save data if present; otherwise creates a new file.
    /// If loading fails, the save is reset to a new file (and persisted).
    /// </summary>
    public void LoadOrCreate()
    {
        Directory.CreateDirectory(SaveFolderPath);

        if (!File.Exists(SaveFilePath))
        {
            Current = new TutorSaveFile();
            Save();
            return;
        }

        try
        {
            string json = File.ReadAllText(SaveFilePath);
            Current = JsonUtility.FromJson<TutorSaveFile>(json) ?? new TutorSaveFile();
        }
        catch (Exception e)
        {
            Debug.LogError($"[{nameof(TutorSaveService)}] Failed to load save file. Creating new. Error: {e}");
            Current = new TutorSaveFile();
            Save();
        }
    }

    /// <summary>
    /// Writes the current save file to disk.
    /// Uses a temp file and then replaces the real file to reduce corruption risk.
    /// </summary>
    public void Save()
    {
        Directory.CreateDirectory(SaveFolderPath);

        string json = JsonUtility.ToJson(Current, prettyPrint: true);

        string tmpPath = SaveFilePath + ".tmp";
        File.WriteAllText(tmpPath, json);

        // Replace if possible; otherwise fall back to copy.
        try
        {
            // File.Replace is ideal, but not always available on all platforms.
            // Using Copy overwrite is acceptable for our use case.
            File.Copy(tmpPath, SaveFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
        }
    }

    /// <summary>
    /// Retrieves an existing trainee by ID or creates a new one.
    /// Updates lastSeenAtUtc each time it's called.
    /// </summary>
    public TraineeProfile GetOrCreateTrainee(string traineeId, string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(traineeId))
            throw new ArgumentException("traineeId cannot be empty.", nameof(traineeId));

        string now = DateTime.UtcNow.ToString("o");

        var trainee = Current.trainees.FirstOrDefault(x => x.traineeId == traineeId);
        if (trainee == null)
        {
            trainee = new TraineeProfile
            {
                traineeId = traineeId,
                displayName = string.IsNullOrWhiteSpace(displayName) ? traineeId : displayName,
                createdAtUtc = now,
                lastSeenAtUtc = now
            };

            Current.trainees.Add(trainee);
        }
        else
        {
            trainee.lastSeenAtUtc = now;

            if (!string.IsNullOrWhiteSpace(displayName))
                trainee.displayName = displayName;
        }

        Save();
        return trainee;
    }

    /// <summary>
    /// Retrieves an existing lesson progress entry or creates one in a NotStarted state.
    /// </summary>
    public LessonProgressEntry GetOrCreateLesson(TraineeProfile trainee, string lessonId)
    {
        if (trainee == null) throw new ArgumentNullException(nameof(trainee));
        if (string.IsNullOrWhiteSpace(lessonId))
            throw new ArgumentException("lessonId cannot be empty.", nameof(lessonId));

        var lessonProgress = trainee.lessons.FirstOrDefault(x => x.lessonId == lessonId);
        if (lessonProgress == null)
        {
            lessonProgress = new LessonProgressEntry
            {
                lessonId = lessonId,
                status = LessonStatus.NotStarted,

                // Resume support
                state = "Intro",
                lectureChunkIndex = 0,

                // Validation history
                attemptCount = 0,
                lastScore = 0f,
                lastPass = false,

                startedAtUtc = "",
                completedAtUtc = ""
            };

            trainee.lessons.Add(lessonProgress);
            Save();
        }

        return lessonProgress;
    }

    /// <summary>
    /// Marks lesson as started (if not already) and sets resume state to "Lecture".
    /// </summary>
    public void MarkLessonStarted(TraineeProfile trainee, string lessonId)
    {
        var lp = GetOrCreateLesson(trainee, lessonId);

        if (lp.status == LessonStatus.NotStarted)
        {
            lp.status = LessonStatus.InProgress;
            lp.startedAtUtc = DateTime.UtcNow.ToString("o");
        }

        lp.state = "Lecture";
        Save();
    }

    /// <summary>
    /// Updates the lesson resume point. This is called whenever the trainee advances.
    /// </summary>
    public void UpdateResumePoint(TraineeProfile trainee, string lessonId, string state, int lectureChunkIndex)
    {
        var lp = GetOrCreateLesson(trainee, lessonId);

        lp.state = state ?? "Intro";
        lp.lectureChunkIndex = Mathf.Max(0, lectureChunkIndex);

        if (lp.status == LessonStatus.NotStarted)
            lp.status = LessonStatus.InProgress;

        Save();
    }

    /// <summary>
    /// Records the result of a lesson check (score and pass/fail).
    /// score01 is clamped into 0..1.
    /// needsReviewTags are accumulated uniquely.
    /// </summary>
    public void RecordCheckResult(
        TraineeProfile trainee,
        string lessonId,
        float score01,
        bool pass,
        params string[] needsReviewTags)
    {
        var lp = GetOrCreateLesson(trainee, lessonId);

        lp.attemptCount += 1;
        lp.lastScore = Mathf.Clamp01(score01);
        lp.lastPass = pass;

        if (needsReviewTags != null)
        {
            foreach (string tag in needsReviewTags)
            {
                if (string.IsNullOrWhiteSpace(tag)) continue;
                if (!lp.needsReviewTags.Contains(tag))
                    lp.needsReviewTags.Add(tag);
            }
        }

        Save();
    }

    /// <summary>
    /// Marks the lesson as completed and records a completion timestamp.
    /// </summary>
    public void MarkLessonCompleted(TraineeProfile trainee, string lessonId)
    {
        var lp = GetOrCreateLesson(trainee, lessonId);

        lp.status = LessonStatus.Completed;
        lp.state = "Complete";
        lp.completedAtUtc = DateTime.UtcNow.ToString("o");

        Save();
    }

    /// <summary>
    /// Determines which lesson should be presented next:
    /// 1) Resume any lesson marked InProgress (first by order).
    /// 2) Otherwise, return the first NotStarted lesson (first by order).
    /// 3) If all completed, return null.
    /// </summary>
    public static LessonSO? GetCurrentLesson(List<LessonSO> allLessons, TraineeProfile trainee)
    {
        if (allLessons == null || allLessons.Count == 0)
        {
            Debug.LogError("[Tutor] No LessonSO assets found.");
            return null;
        }

        if (trainee == null)
        {
            Debug.LogError("[Tutor] TraineeProfile is null.");
            return null;
        }

        // IMPORTANT: This assumes LessonSO has an Order field.
        // If your LessonSO still uses orderInt, update LessonSO first OR change this line back.
        var orderedLessons = allLessons
            .OrderBy(l => l.Order) // was: l.orderInt
            .ToList();

        // 1) Resume in-progress lesson
        foreach (var lesson in orderedLessons)
        {
            var progress = trainee.lessons.FirstOrDefault(p => p.lessonId == lesson.LessonId);
            if (progress != null && progress.status == LessonStatus.InProgress)
                return lesson;
        }

        // 2) First not-started lesson
        foreach (var lesson in orderedLessons)
        {
            var progress = trainee.lessons.FirstOrDefault(p => p.lessonId == lesson.LessonId);
            if (progress == null || progress.status == LessonStatus.NotStarted)
                return lesson;
        }

        // 3) Everything completed
        Debug.Log("[Tutor] All lessons completed.");
        return null;
    }
}

[Serializable]
public sealed class TutorSaveFile
{
    public int version = 1;
    public List<TraineeProfile> trainees = new();
}

[Serializable]
public sealed class TraineeProfile
{
    public string traineeId = "";
    public string displayName = "";

    public string createdAtUtc = "";
    public string lastSeenAtUtc = "";

    // lessonId -> progress
    public List<LessonProgressEntry> lessons = new();
}

[Serializable]
public sealed class LessonProgressEntry
{
    public string lessonId = "";

    public LessonStatus status;

    // Resume support
    public string state = "Intro"; // "Intro", "Lecture", "Check", etc.
    public int lectureChunkIndex;  // where they left off

    // Validation history
    public int attemptCount;
    public float lastScore; // 0..1
    public bool lastPass;

    public List<string> needsReviewTags = new();

    public string startedAtUtc = "";
    public string completedAtUtc = "";
}

public enum LessonStatus
{
    NotStarted = 0,
    InProgress = 1,
    Completed = 2
}

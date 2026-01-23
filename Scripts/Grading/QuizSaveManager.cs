using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class QuizSaveManager
{
    private const string FolderName = "quiz_saves";
    private const string FilePrefix = "save_";
    private const string FileExtension = ".json";

    private const float PassThresholdPercent = 90f;

    private static string SaveFolderPath =>
        Path.Combine(Application.persistentDataPath, FolderName);

    public static void EnsureFolder()
    {
        if (!Directory.Exists(SaveFolderPath))
            Directory.CreateDirectory(SaveFolderPath);
    }

    public static string GetSavePath(string saveId)
    {
        if (string.IsNullOrWhiteSpace(saveId))
            throw new ArgumentException("saveId cannot be null/empty.", nameof(saveId));

        return Path.Combine(SaveFolderPath, $"{FilePrefix}{saveId}{FileExtension}");
    }

    // -------------------------
    // Save
    // -------------------------
    /// <summary>
    /// Saves a single quiz attempt to disk.
    /// 
    /// Important:
    /// - RecalculateStats(save) is called here so summary fields (percent/passed/etc.) stay consistent.
    /// - Writes via a temp file to reduce the chance of corrupting a save if the app crashes mid-write.
    /// </summary>
    public static void SaveQuizAttempt(QuizSave save)
    {
        if (save == null) throw new ArgumentNullException(nameof(save));
        if (string.IsNullOrWhiteSpace(save.save_id))
            throw new ArgumentException("QuizSave.save_id must be set before saving.", nameof(save));

        EnsureFolder();

        // Keep all derived fields consistent (single source of truth).
        RecalculateStats(save);

        string json = JsonUtility.ToJson(save, prettyPrint: true);

        string path = GetSavePath(save.save_id);
        string tmpPath = path + ".tmp";

        try
        {
            File.WriteAllText(tmpPath, json);

            // File.Replace is ideal but not always available/consistent across Unity/IL2CPP targets.
            // This pattern is still safer than writing directly to the main file.
            File.Copy(tmpPath, path, overwrite: true);
        }
        finally
        {
            // Best-effort cleanup
            try
            {
                if (File.Exists(tmpPath))
                    File.Delete(tmpPath);
            }
            catch
            {
                // ignore cleanup failures
            }
        }
    }

    // -------------------------
    // Load (single)
    // -------------------------
    public static QuizSave LoadQuizAttempt(string saveId)
    {
        if (string.IsNullOrWhiteSpace(saveId))
            return null;

        EnsureFolder();

        string path = GetSavePath(saveId);
        if (!File.Exists(path))
            return null;

        try
        {
            string json = File.ReadAllText(path);
            var save = JsonUtility.FromJson<QuizSave>(json);

            if (save != null)
                RecalculateStats(save);

            return save;
        }
        catch (Exception e)
        {
            Debug.LogError($"[QuizSaveManager] Failed to load save '{path}'. Error: {e}");
            return null;
        }
    }

    // -------------------------
    // List all saves
    // -------------------------
    public static List<QuizSave> LoadAllSaves()
    {
        EnsureFolder();

        var results = new List<QuizSave>();
        string pattern = $"{FilePrefix}*{FileExtension}";
        var files = Directory.GetFiles(SaveFolderPath, pattern, SearchOption.TopDirectoryOnly);

        foreach (var file in files)
        {
            try
            {
                string json = File.ReadAllText(file);
                var save = JsonUtility.FromJson<QuizSave>(json);
                if (save == null) continue;

                // Safety: recompute derived fields (useful if schema evolves).
                RecalculateStats(save);
                results.Add(save);
            }
            catch (Exception e)
            {
                // Don't silently swallow — you want to know which save broke and why.
                Debug.LogWarning($"[QuizSaveManager] Skipping unreadable save file '{file}'. Error: {e.Message}");
            }
        }

        // Sort newest first. ISO 8601 sorts lexicographically, so string compare is acceptable.
        results.Sort((a, b) =>
            string.Compare(b?.finished_at_utc ?? "", a?.finished_at_utc ?? "", StringComparison.Ordinal));

        return results;
    }

    // -------------------------
    // Pass/Fail + Summary helpers
    // -------------------------
    public static bool HasPassedQuizType(string quizType)
    {
        if (string.IsNullOrWhiteSpace(quizType))
            return false;

        var saves = LoadAllSaves();
        for (int i = 0; i < saves.Count; i++)
        {
            var s = saves[i];
            if (s == null || !s.is_completed) continue;

            if (string.Equals(s.quiz_type, quizType, StringComparison.OrdinalIgnoreCase) && s.passed)
                return true;
        }

        return false;
    }

    public static QuizSave GetBestAttempt(string quizType)
    {
        if (string.IsNullOrWhiteSpace(quizType))
            return null;

        var saves = LoadAllSaves();
        QuizSave best = null;

        for (int i = 0; i < saves.Count; i++)
        {
            var s = saves[i];
            if (s == null || !s.is_completed) continue;
            if (!string.Equals(s.quiz_type, quizType, StringComparison.OrdinalIgnoreCase)) continue;

            if (best == null || s.percent > best.percent)
                best = s;
        }

        return best;
    }

    /// <summary>
    /// Recomputes derived stats from attempts.
    /// Keep this as the only place that sets: total_score, max_score, percent, passed, total_questions.
    /// </summary>
    public static void RecalculateStats(QuizSave save)
    {
        if (save == null) throw new ArgumentNullException(nameof(save));

        int totalScore = 0;
        int maxScore = 0;

        if (save.attempts != null)
        {
            for (int i = 0; i < save.attempts.Count; i++)
            {
                var a = save.attempts[i];
                if (a?.grading == null) continue;

                totalScore += a.grading.score;

                // Guard: if a grader forgot to set max_score, treat it as 1.
                int attemptMax = (a.grading.max_score <= 0) ? 1 : a.grading.max_score;
                maxScore += attemptMax;
            }
        }

        save.total_score = totalScore;
        save.max_score = Mathf.Max(1, maxScore);

        save.percent = (save.total_score * 100f) / save.max_score;

        // Only completed attempts count as "passed" / "failed"
        save.passed = save.is_completed && save.percent >= PassThresholdPercent;

        // Keep total_questions in sync if not explicitly set
        if (save.total_questions <= 0)
            save.total_questions = (save.attempts != null) ? save.attempts.Count : 0;

        // Logging here can be noisy because LoadAllSaves calls RecalculateStats repeatedly.
        // Keep it commented unless debugging.
        // Debug.Log($"[QuizSaveManager] Recalculated {save.save_id}: {save.total_score}/{save.max_score} ({save.percent:F1}%), Passed={save.passed}");
    }

    public static void DeleteAllSaves()
    {
        if (!Directory.Exists(SaveFolderPath))
        {
            Debug.Log("[QuizSaveManager] No save folder found. Nothing to delete.");
            return;
        }

        try
        {
            Directory.Delete(SaveFolderPath, recursive: true);
            Debug.Log("[QuizSaveManager] All quiz saves deleted successfully.");
        }
        catch (Exception ex)
        {
            Debug.LogError($"[QuizSaveManager] Failed to delete saves: {ex}");
        }
    }

    /// <summary>
    /// Returns best percent score per quiz key (e.g., "Specialty_Easy").
    /// Only keys pre-generated here will be tracked; others are ignored.
    /// </summary>
    public static Dictionary<string, float?> GetBestScoresByQuizKey()
    {
        var scores = new Dictionary<string, float?>(StringComparer.OrdinalIgnoreCase);

        // Expected keys (so UI can display stable layout even when no saves exist)
        QuizType[] types = { QuizType.Specialty, QuizType.Priority, QuizType.Destination, QuizType.Scenario };
        Difficulty[] diffs = { Difficulty.Easy, Difficulty.Medium, Difficulty.Hard };

        for (int t = 0; t < types.Length; t++)
            for (int d = 0; d < diffs.Length; d++)
                scores[$"{types[t]}_{diffs[d]}"] = null;

        var saves = LoadAllSaves();
        if (saves == null || saves.Count == 0)
            return scores;

        for (int i = 0; i < saves.Count; i++)
        {
            var s = saves[i];
            if (s == null || !s.is_completed) continue;
            if (string.IsNullOrWhiteSpace(s.quiz_type)) continue;

            // Only track the keys we care about (pre-generated above)
            if (!scores.ContainsKey(s.quiz_type))
                continue;

            float current = s.percent;
            float? existing = scores[s.quiz_type];

            if (!existing.HasValue || current > existing.Value)
                scores[s.quiz_type] = current;
        }

        return scores;
    }
}

[Serializable]
public class QuizSave
{
    public string save_id;          // unique per saved attempt (GUID)
    public string quiz_id;          // session id (GUID)
    public string trainee_id;       // optional ("" if single-user)
    public string quiz_type;        // e.g. "Priority_Easy"
    public string difficulty;       // currently duplicated; consider removing later

    public string started_at_utc;   // ISO 8601
    public string finished_at_utc;  // ISO 8601 ("" if in progress)

    public int total_questions;     // typically 10
    public int total_score;         // sum of grading.score
    public int max_score;           // sum of grading.max_score
    public float percent;           // 0..100

    public bool is_completed;
    public bool passed;             // percent >= 90

    public List<QuestionAttemptSave> attempts = new();
}

[Serializable]
public class QuestionAttemptSave
{
    public int question_index;
    public string question_text;

    public string trainee_answer;
    public string correct_answer;

    public GradingResult grading;

    public Specialty SpecialtyTested;
    public int PriorityTested;
    public int RegionTested;
}

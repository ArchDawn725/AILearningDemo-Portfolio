using System.Collections.Generic;
using UnityEngine;

#nullable enable

/// <summary>
/// Aggregates quiz save data into a single snapshot used by the Progress UI.
/// 
/// Key points:
/// - <see cref="QuizSaveManager.GetBestScoresByQuizKey"/> is assumed to return the best (highest) score per quiz key.
/// - A score value of -1 in <see cref="TraineeProgress"/> means "not completed" (UI displays N/A).
/// - "Overall score" is the average of all completed module scores.
/// </summary>
public sealed class ProgressManager : MonoBehaviour
{
    private const float NotCompletedScore = -1f;

    // Keeping these keys centralized prevents typos from silently breaking the UI.
    private static readonly string[] ModuleOrder =
    {
        "Specialty_Easy","Specialty_Medium","Specialty_Hard",
        "Priority_Easy","Priority_Medium","Priority_Hard",
        "Destination_Easy","Destination_Medium","Destination_Hard",
        "Scenario_Easy","Scenario_Medium","Scenario_Hard",
        "DataCollection_Easy","DataCollection_Medium","DataCollection_Hard",
        "Interfacility_Easy","Interfacility_Medium","Interfacility_Hard"
    };

    /// <summary>
    /// Builds a snapshot of trainee progress (counts, overall score, and per-module scores).
    /// </summary>
    public TraineeProgress GetProgressData()
    {
        // returns Dictionary<string, float?> where null = no attempts / not completed
        Dictionary<string, float?> scores = QuizSaveManager.GetBestScoresByQuizKey() ?? new Dictionary<string, float?>();

        int completedModules = 0;
        float totalScore = 0f;
        int scoredModuleCount = 0;

        foreach (var kvp in scores)
        {
            if (!kvp.Value.HasValue) continue;

            completedModules++;
            totalScore += kvp.Value.Value;
            scoredModuleCount++;
        }

        float overallScore = scoredModuleCount > 0 ? (totalScore / scoredModuleCount) : 0f;

        return new TraineeProgress
        {
            ModulesCompleted = completedModules,
            OverallScore = overallScore,
            NextRecommendedModule = GetNextRecommendedModule(scores),

            SpecialtyEasyScore = GetScoreOrDefault(scores, "Specialty_Easy"),
            SpecialtyMediumScore = GetScoreOrDefault(scores, "Specialty_Medium"),
            SpecialtyHardScore = GetScoreOrDefault(scores, "Specialty_Hard"),

            PriorityEasyScore = GetScoreOrDefault(scores, "Priority_Easy"),
            PriorityMediumScore = GetScoreOrDefault(scores, "Priority_Medium"),
            PriorityHardScore = GetScoreOrDefault(scores, "Priority_Hard"),

            DestinationEasyScore = GetScoreOrDefault(scores, "Destination_Easy"),
            DestinationMediumScore = GetScoreOrDefault(scores, "Destination_Medium"),
            DestinationHardScore = GetScoreOrDefault(scores, "Destination_Hard"),

            ScenarioEasyScore = GetScoreOrDefault(scores, "Scenario_Easy"),
            ScenarioMediumScore = GetScoreOrDefault(scores, "Scenario_Medium"),
            ScenarioHardScore = GetScoreOrDefault(scores, "Scenario_Hard"),

            DataCollectionEasyScore = GetScoreOrDefault(scores, "DataCollection_Easy"),
            DataCollectionMediumScore = GetScoreOrDefault(scores, "DataCollection_Medium"),
            DataCollectionHardScore = GetScoreOrDefault(scores, "DataCollection_Hard"),

            InterfacilityEasyScore = GetScoreOrDefault(scores, "Interfacility_Easy"),
            InterfacilityMediumScore = GetScoreOrDefault(scores, "Interfacility_Medium"),
            InterfacilityHardScore = GetScoreOrDefault(scores, "Interfacility_Hard"),
        };
    }

    /// <summary>
    /// Simple placeholder recommendation:
    /// returns the first module key that has no recorded score yet.
    /// 
    /// If you want a "weakest area first" recommender later, this is the method to replace.
    /// </summary>
    private static string GetNextRecommendedModule(Dictionary<string, float?> scores)
    {
        foreach (string key in ModuleOrder)
        {
            if (!scores.TryGetValue(key, out float? value) || !value.HasValue)
                return key;
        }

        return "All modules completed!";
    }

    /// <summary>
    /// Returns the stored score for a given key, or <see cref="NotCompletedScore"/> if missing/not completed.
    /// </summary>
    private static float GetScoreOrDefault(Dictionary<string, float?> scores, string key)
    {
        if (scores != null && scores.TryGetValue(key, out float? value) && value.HasValue)
            return value.Value;

        return NotCompletedScore;
    }
}

/// <summary>
/// Data snapshot used by the UI. Kept as a struct for cheap copying, but it is still fairly large.
/// 
/// Convention:
/// - Any score == -1 means "not completed".
/// - OverallScore is 0 when no modules are completed.
/// </summary>
public struct TraineeProgress
{
    public int ModulesCompleted;
    public float OverallScore;
    public string NextRecommendedModule;

    public float SpecialtyEasyScore;
    public float SpecialtyMediumScore;
    public float SpecialtyHardScore;

    public float PriorityEasyScore;
    public float PriorityMediumScore;
    public float PriorityHardScore;

    public float DestinationEasyScore;
    public float DestinationMediumScore;
    public float DestinationHardScore;

    public float ScenarioEasyScore;
    public float ScenarioMediumScore;
    public float ScenarioHardScore;

    public float DataCollectionEasyScore;
    public float DataCollectionMediumScore;
    public float DataCollectionHardScore;

    public float InterfacilityEasyScore;
    public float InterfacilityMediumScore;
    public float InterfacilityHardScore;
}

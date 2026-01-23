using UnityEngine;

#nullable enable

/// <summary>
/// Defines an injury used in quizzes and scenario generation.
///
/// Notes:
/// - This is a pure data container. No logic should live here.
/// - Field names are intentionally explicit to avoid ambiguity in grading/selection logic.
/// - Changing enum values or field meanings after shipping can affect save data and analytics.
/// </summary>
[CreateAssetMenu(fileName = "NewInjury", menuName = "Game Data/Injury")]
public sealed class InjurySO : ScriptableObject
{
    [Header("Classification")]
    [Tooltip("TReC priority level associated with this injury.")]
    public int Priority;

    [Tooltip("Medical specialty primarily responsible for this injury.")]
    public Specialty Specialty;

    [Header("Display")]
    [Tooltip("Human-readable name shown to the trainee.")]
    public string InjuryName = string.Empty;

    [Header("Difficulty")]
    [Tooltip("Minimum difficulty level at which this injury can appear.")]
    public Difficulty Difficulty;
}

/// <summary>
/// Controls filtering and weighting of injuries by difficulty.
/// Order matters: values are compared numerically (Easy < Medium < Hard).
/// </summary>
public enum Difficulty
{
    Easy = 0,
    Medium = 1,
    Hard = 2
}

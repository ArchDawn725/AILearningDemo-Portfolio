using TMPro;
using UnityEngine;
using UnityEngine.UI;

#nullable enable

/// <summary>
/// Displays trainee progress metrics and pass/fail/incomplete status icons.
/// 
/// Assumptions:
/// - A score of -1 means "Not completed / N/A".
/// - Passing threshold is <see cref="_passThreshold"/>.
/// - <see cref="_statusSprites"/> indexes:
///     0 = Not completed
///     1 = Failed
///     2 = Passed
/// 
/// Notes:
/// - This script is intentionally "dumb UI": it reads <see cref="ProgressManager"/> once when enabled
///   and updates text/images. If progress can change while the UI is open, call <see cref="RefreshUI"/>
///   from your owning flow after saves occur.
/// </summary>
public sealed class ProgressUI : MonoBehaviour
{
    [Header("Data Source")]
    [SerializeField] private ProgressManager? _progressManager;

    [Header("Top Summary")]
    [SerializeField] private TextMeshProUGUI? _modulesCompletedText;
    [SerializeField] private TextMeshProUGUI? _overallScoreText;
    [SerializeField] private TextMeshProUGUI? _nextModuleText;

    [Header("Specialty Scores")]
    [SerializeField] private TextMeshProUGUI? _specialtyEasyScoreText;
    [SerializeField] private TextMeshProUGUI? _specialtyMediumScoreText;
    [SerializeField] private TextMeshProUGUI? _specialtyHardScoreText;

    [Header("Priority Scores")]
    [SerializeField] private TextMeshProUGUI? _priorityEasyScoreText;
    [SerializeField] private TextMeshProUGUI? _priorityMediumScoreText;
    [SerializeField] private TextMeshProUGUI? _priorityHardScoreText;

    [Header("Destination Scores")]
    [SerializeField] private TextMeshProUGUI? _destinationEasyScoreText;
    [SerializeField] private TextMeshProUGUI? _destinationMediumScoreText;
    [SerializeField] private TextMeshProUGUI? _destinationHardScoreText;

    [Header("Scenario Scores")]
    [SerializeField] private TextMeshProUGUI? _scenarioEasyScoreText;
    [SerializeField] private TextMeshProUGUI? _scenarioMediumScoreText;
    [SerializeField] private TextMeshProUGUI? _scenarioHardScoreText;

    [Header("Data Collection Scores")]
    [SerializeField] private TextMeshProUGUI? _dataCollectionEasyScoreText;
    [SerializeField] private TextMeshProUGUI? _dataCollectionMediumScoreText;
    [SerializeField] private TextMeshProUGUI? _dataCollectionHardScoreText;

    [Header("Interfacility Scores")]
    [SerializeField] private TextMeshProUGUI? _interfacilityEasyScoreText;
    [SerializeField] private TextMeshProUGUI? _interfacilityMediumScoreText;
    [SerializeField] private TextMeshProUGUI? _interfacilityHardScoreText;

    [Header("Status Sprites (0=Not Complete, 1=Fail, 2=Pass)")]
    [SerializeField] private Sprite[] _statusSprites = new Sprite[3];

    [Header("Specialty Status Images")]
    [SerializeField] private Image? _specialtyEasyStatusImage;
    [SerializeField] private Image? _specialtyMediumStatusImage;
    [SerializeField] private Image? _specialtyHardStatusImage;

    [Header("Priority Status Images")]
    [SerializeField] private Image? _priorityEasyStatusImage;
    [SerializeField] private Image? _priorityMediumStatusImage;
    [SerializeField] private Image? _priorityHardStatusImage;

    [Header("Destination Status Images")]
    [SerializeField] private Image? _destinationEasyStatusImage;
    [SerializeField] private Image? _destinationMediumStatusImage;
    [SerializeField] private Image? _destinationHardStatusImage;

    [Header("Scenario Status Images")]
    [SerializeField] private Image? _scenarioEasyStatusImage;
    [SerializeField] private Image? _scenarioMediumStatusImage;
    [SerializeField] private Image? _scenarioHardStatusImage;

    [Header("Data Collection Status Images")]
    [SerializeField] private Image? _dataCollectionEasyStatusImage;
    [SerializeField] private Image? _dataCollectionMediumStatusImage;
    [SerializeField] private Image? _dataCollectionHardStatusImage;

    [Header("Interfacility Status Images")]
    [SerializeField] private Image? _interfacilityEasyStatusImage;
    [SerializeField] private Image? _interfacilityMediumStatusImage;
    [SerializeField] private Image? _interfacilityHardStatusImage;

    [Header("Rules")]
    [Tooltip("Minimum percentage required to be considered 'Passed'.")]
    [Range(0f, 100f)]
    [SerializeField] private float _passThreshold = 90f;

    // These are magic values in your current design: preserve them here to keep behavior consistent.
    private const float NotCompletedScore = -1f;
    private const int TotalModules = 18;

    private void OnEnable()
    {
        RefreshUI();
    }

    /// <summary>
    /// Re-fetches progress data and updates all labels/icons.
    /// Call this after saving quiz results if the UI stays open.
    /// </summary>
    [ContextMenu("Refresh UI")]
    public void RefreshUI()
    {
        if (_progressManager == null)
        {
            Debug.LogWarning($"[{nameof(ProgressUI)}] Missing ProgressManager reference on '{name}'.", this);
            return;
        }

        TraineeProgress progressData = _progressManager.GetProgressData();
        ApplyProgressToUI(progressData);
    }

    private void ApplyProgressToUI(TraineeProgress progress)
    {
        // Summary
        SetText(_modulesCompletedText, $"{progress.ModulesCompleted} / {TotalModules}");
        SetText(_overallScoreText, $"{progress.OverallScore:F2} %");
        SetText(_nextModuleText, progress.NextRecommendedModule);

        // Scores
        SetScoreText(_specialtyEasyScoreText, progress.SpecialtyEasyScore);
        SetScoreText(_specialtyMediumScoreText, progress.SpecialtyMediumScore);
        SetScoreText(_specialtyHardScoreText, progress.SpecialtyHardScore);

        SetScoreText(_priorityEasyScoreText, progress.PriorityEasyScore);
        SetScoreText(_priorityMediumScoreText, progress.PriorityMediumScore);
        SetScoreText(_priorityHardScoreText, progress.PriorityHardScore);

        SetScoreText(_destinationEasyScoreText, progress.DestinationEasyScore);
        SetScoreText(_destinationMediumScoreText, progress.DestinationMediumScore);
        SetScoreText(_destinationHardScoreText, progress.DestinationHardScore);

        SetScoreText(_scenarioEasyScoreText, progress.ScenarioEasyScore);
        SetScoreText(_scenarioMediumScoreText, progress.ScenarioMediumScore);
        SetScoreText(_scenarioHardScoreText, progress.ScenarioHardScore);

        SetScoreText(_dataCollectionEasyScoreText, progress.DataCollectionEasyScore);
        SetScoreText(_dataCollectionMediumScoreText, progress.DataCollectionMediumScore);
        SetScoreText(_dataCollectionHardScoreText, progress.DataCollectionHardScore);

        SetScoreText(_interfacilityEasyScoreText, progress.InterfacilityEasyScore);
        SetScoreText(_interfacilityMediumScoreText, progress.InterfacilityMediumScore);
        SetScoreText(_interfacilityHardScoreText, progress.InterfacilityHardScore);

        // Status images
        SetStatusSprite(_specialtyEasyStatusImage, progress.SpecialtyEasyScore);
        SetStatusSprite(_specialtyMediumStatusImage, progress.SpecialtyMediumScore);
        SetStatusSprite(_specialtyHardStatusImage, progress.SpecialtyHardScore);

        SetStatusSprite(_priorityEasyStatusImage, progress.PriorityEasyScore);
        SetStatusSprite(_priorityMediumStatusImage, progress.PriorityMediumScore);
        SetStatusSprite(_priorityHardStatusImage, progress.PriorityHardScore);

        SetStatusSprite(_destinationEasyStatusImage, progress.DestinationEasyScore);
        SetStatusSprite(_destinationMediumStatusImage, progress.DestinationMediumScore);
        SetStatusSprite(_destinationHardStatusImage, progress.DestinationHardScore);

        SetStatusSprite(_scenarioEasyStatusImage, progress.ScenarioEasyScore);
        SetStatusSprite(_scenarioMediumStatusImage, progress.ScenarioMediumScore);
        SetStatusSprite(_scenarioHardStatusImage, progress.ScenarioHardScore);

        SetStatusSprite(_dataCollectionEasyStatusImage, progress.DataCollectionEasyScore);
        SetStatusSprite(_dataCollectionMediumStatusImage, progress.DataCollectionMediumScore);
        SetStatusSprite(_dataCollectionHardStatusImage, progress.DataCollectionHardScore);

        SetStatusSprite(_interfacilityEasyStatusImage, progress.InterfacilityEasyScore);
        SetStatusSprite(_interfacilityMediumStatusImage, progress.InterfacilityMediumScore);
        SetStatusSprite(_interfacilityHardStatusImage, progress.InterfacilityHardScore);
    }

    /// <summary>
    /// Displays a numeric score as "##.## %" or "N/A" if not completed.
    /// </summary>
    private static void SetScoreText(TextMeshProUGUI? label, float score)
    {
        if (label == null) return;

        label.text = score <= NotCompletedScore
            ? "N/A"
            : $"{score:F2} %";
    }

    /// <summary>
    /// Chooses an icon based on completion + pass/fail:
    /// - Not completed => sprite[0]
    /// - Completed but below threshold => sprite[1]
    /// - Completed and >= threshold => sprite[2]
    /// </summary>
    private void SetStatusSprite(Image? image, float score)
    {
        if (image == null) return;

        if (_statusSprites == null || _statusSprites.Length < 3)
        {
            Debug.LogWarning($"[{nameof(ProgressUI)}] Status sprite array must contain 3 sprites on '{name}'.", this);
            return;
        }

        if (score <= NotCompletedScore)
        {
            image.sprite = _statusSprites[0];
            return;
        }

        image.sprite = score < _passThreshold
            ? _statusSprites[1]
            : _statusSprites[2];
    }

    private static void SetText(TextMeshProUGUI? label, string? value)
    {
        if (label == null) return;
        label.text = string.IsNullOrWhiteSpace(value) ? "—" : value;
    }
}

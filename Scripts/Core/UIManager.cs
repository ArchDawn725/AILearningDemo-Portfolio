using UnityEngine;
using UnityEngine.SceneManagement;

#nullable enable

/// <summary>
/// Simple UI flow controller that manages mutually-exclusive UI panels
/// and basic navigation actions (Back / Exit / Reset).
///
/// Assumptions:
/// - Only one panel should be active at a time.
/// - Panel indices are meaningful (see <see cref="Back"/> logic).
/// </summary>
public sealed class UIManager : MonoBehaviour
{
    [Header("UI Panels")]
    [Tooltip("Panels are shown by index; only one panel is active at a time.")]
    [SerializeField] private GameObject[] _uiPanels = System.Array.Empty<GameObject>();

    private int _currentPanelIndex;

    /// <summary>
    /// Activates the requested panel and deactivates all others.
    /// </summary>
    public void ShowPanel(int panelIndex)
    {
        if (_uiPanels == null || _uiPanels.Length == 0)
        {
            Debug.LogWarning($"[{nameof(UIManager)}] No UI panels assigned on '{name}'.", this);
            return;
        }

        if (panelIndex < 0 || panelIndex >= _uiPanels.Length)
        {
            Debug.LogWarning(
                $"[{nameof(UIManager)}] Invalid panel index {panelIndex} (valid range: 0–{_uiPanels.Length - 1}).",
                this);
            return;
        }

        for (int i = 0; i < _uiPanels.Length; i++)
        {
            if (_uiPanels[i] != null)
                _uiPanels[i].SetActive(i == panelIndex);
        }

        _currentPanelIndex = panelIndex;
    }

    /// <summary>
    /// Exits the application.
    /// Note: In the Unity editor, this will do nothing.
    /// </summary>
    public void LeaveGame()
    {
        Application.Quit();
    }

    /// <summary>
    /// Handles the Back button behavior based on the current panel.
    ///
    /// Current logic:
    /// - If on panel 1 → quit the application
    /// - If on panel 0 → reset the scene (LLM reset)
    /// - Otherwise → return to panel 1
    ///
    /// NOTE:
    /// These index meanings are implicit. If this grows, consider
    /// replacing magic numbers with an enum.
    /// </summary>
    public void Back()
    {
        switch (_currentPanelIndex)
        {
            case 1:
                LeaveGame();
                break;

            case 0:
                ResetScene();
                break;

            default:
                ShowPanel(1);
                break;
        }
    }

    /// <summary>
    /// Reloads the active scene, effectively resetting all runtime state
    /// including any LLM-related session data.
    /// </summary>
    private static void ResetScene()
    {
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }
}

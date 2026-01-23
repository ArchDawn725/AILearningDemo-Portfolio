using UnityEngine;

#nullable enable

/// <summary>
/// Lays out direct child <see cref="RectTransform"/> elements in a normalized (0..1) anchor grid.
/// 
/// What it does:
/// - Computes a grid based on <see cref="_columns"/> and child count (rows are auto-calculated).
/// - Assigns each child a unique anchor rectangle (anchorMin/anchorMax) within 0..1 space.
/// - Clears offsets (offsetMin/offsetMax) so anchors fully control position/size.
/// 
/// What it does NOT do:
/// - It does not respect existing child anchors/pivots/offsets (it overwrites them).
/// - It does not perform fancy layout rules (stretching rules, preferred sizes, etc.).
/// 
/// Intended use:
/// - Simple editor-time or runtime grid layout without Unity's LayoutGroup components.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class AnchorGridLayout : MonoBehaviour
{
    [Header("Layout Settings")]
    [Tooltip("Number of columns to distribute child elements. Rows are computed based on child count.")]
    [Min(1)]
    [SerializeField] private int _columns = 2;

    [Tooltip("Margins on each side, specified in normalized coordinates (0..1).")]
    [Range(0f, 1f)][SerializeField] private float _leftMargin = 0f;
    [Range(0f, 1f)][SerializeField] private float _rightMargin = 0f;
    [Range(0f, 1f)][SerializeField] private float _topMargin = 0f;
    [Range(0f, 1f)][SerializeField] private float _bottomMargin = 0f;

    [Header("Spacing (normalized)")]
    [Tooltip("Horizontal spacing between columns, in 0..1 normalized space.")]
    [Range(0f, 1f)][SerializeField] private float _horizontalSpacing = 0f;

    [Tooltip("Vertical spacing between rows, in 0..1 normalized space.")]
    [Range(0f, 1f)][SerializeField] private float _verticalSpacing = 0f;

    [Header("Row Order")]
    [Tooltip("If true, the first child is placed in the top row; if false, the bottom row.")]
    [SerializeField] private bool _fillFromTop = false;

    private RectTransform? _parentRect;

    private void Awake()
    {
        CacheReferences();
    }

    private void OnEnable()
    {
        CacheReferences();
        RefreshLayout();
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        // Keep the component in a valid state as values change in the inspector.
        _columns = Mathf.Max(1, _columns);

        // Margins/spacing are clamped by attributes, but attributes can be bypassed (e.g., via serialization edits),
        // so we clamp again for safety.
        _leftMargin = Mathf.Clamp01(_leftMargin);
        _rightMargin = Mathf.Clamp01(_rightMargin);
        _topMargin = Mathf.Clamp01(_topMargin);
        _bottomMargin = Mathf.Clamp01(_bottomMargin);

        _horizontalSpacing = Mathf.Clamp01(_horizontalSpacing);
        _verticalSpacing = Mathf.Clamp01(_verticalSpacing);

        CacheReferences();
        RefreshLayout();
    }
#endif

    private void OnTransformChildrenChanged()
    {
        RefreshLayout();
    }

    /// <summary>
    /// Repositions all direct child RectTransforms based on the current settings.
    /// </summary>
    [ContextMenu("Refresh Layout")]
    public void RefreshLayout()
    {
        CacheReferences();
        if (_parentRect == null) return;

        int childCount = _parentRect.childCount;
        if (childCount <= 0) return;

        int columns = Mathf.Max(1, _columns);
        int rowCount = Mathf.CeilToInt(childCount / (float)columns);

        float availableWidth = 1f - _leftMargin - _rightMargin;
        float availableHeight = 1f - _topMargin - _bottomMargin;

        // Bail out early if margins leave no usable area.
        if (availableWidth <= 0f || availableHeight <= 0f)
        {
            LogInvalidLayout("Invalid margins: no space left for children.");
            return;
        }

        // Compute cell sizes after accounting for spacing.
        float totalHorizontalSpacing = (columns - 1) * _horizontalSpacing;
        float totalVerticalSpacing = (rowCount - 1) * _verticalSpacing;

        float cellWidth = (availableWidth - totalHorizontalSpacing) / columns;
        float cellHeight = (availableHeight - totalVerticalSpacing) / rowCount;

        if (cellWidth <= 0f || cellHeight <= 0f)
        {
            LogInvalidLayout("Spacing/margins too large: resulting cell size is <= 0.");
            return;
        }

        for (int i = 0; i < childCount; i++)
        {
            Transform childTransform = _parentRect.GetChild(i);
            if (!childTransform.TryGetComponent(out RectTransform childRect))
                continue;

            int colIndex = i % columns;
            int rowIndex = i / columns;

            // In Unity's anchor coordinate space, Y increases upward.
            // Our computed Y begins at bottomMargin, so flipping the row order requires inversion.
            if (_fillFromTop)
                rowIndex = (rowCount - 1) - rowIndex;

            float anchorMinX = _leftMargin + colIndex * (cellWidth + _horizontalSpacing);
            float anchorMinY = _bottomMargin + rowIndex * (cellHeight + _verticalSpacing);

            childRect.anchorMin = new Vector2(anchorMinX, anchorMinY);
            childRect.anchorMax = new Vector2(anchorMinX + cellWidth, anchorMinY + cellHeight);

            // Offsets must be cleared, otherwise they can fight the new anchors and distort the grid.
            childRect.offsetMin = Vector2.zero;
            childRect.offsetMax = Vector2.zero;
        }
    }

    private void CacheReferences()
    {
        if (_parentRect == null)
            _parentRect = GetComponent<RectTransform>();
    }

    private void LogInvalidLayout(string message)
    {
        // Keep this as a warning (not error) because it's commonly caused by inspector tweaking.
        Debug.LogWarning($"[{nameof(AnchorGridLayout)}] {message} GameObject='{name}'.", this);
    }
}

using UnityEngine;

#nullable enable

/// <summary>
/// Defines a lesson made up of ordered lecture chunks.
/// 
/// Usage:
/// - <see cref="LessonId"/> should be a stable identifier (used for saves, progress tracking, or lookups).
/// - <see cref="Order"/> controls sequencing relative to other lessons.
/// - <see cref="LectureChunks"/> are consumed in order by the tutor/lecture system.
/// 
/// Notes:
/// - This object is data-only by design. No logic should live here.
/// - Treat <see cref="LessonId"/> as immutable once shipped to avoid breaking saves.
/// </summary>
[CreateAssetMenu(fileName = "NewLesson", menuName = "Game Data/Lesson")]
public sealed class LessonSO : ScriptableObject
{
    [Header("Identification")]
    [Tooltip("Stable unique identifier for this lesson (used in saves and progress tracking).")]
    public string LessonId = string.Empty;

    [Tooltip("Display title shown to the trainee.")]
    public string Title = string.Empty;

    [Tooltip("Controls the order this lesson appears relative to others.")]
    public int Order;

    [Header("Lecture Content")]
    [Tooltip("Ordered chunks of lecture text presented sequentially.")]
    [TextArea(3, 25)]
    public string[] LectureChunks = System.Array.Empty<string>();
}

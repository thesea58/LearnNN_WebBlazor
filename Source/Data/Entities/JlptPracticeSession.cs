using System.ComponentModel.DataAnnotations;

namespace LearnNN_WebBlazor.Data.Entities;

/// <summary>
/// Records a completed JLPT practice or timed mock exam session for score history and progress tracking.
/// <para>VN: Lưu lịch sử một phiên luyện tập hoặc thi thử JLPT đã hoàn thành để theo dõi điểm số và tiến bộ.</para>
/// </summary>
public class JlptPracticeSession
{
    public int Id { get; set; }

    public int JlptExamSetId { get; set; }

    /// <summary>Session mode ("Practice" for instant feedback or "MockExam" for timed exam).</summary>
    [Required]
    [MaxLength(30)]
    public string Mode { get; set; } = "Practice";

    /// <summary>Descriptive scope of the session (e.g., "Phần 1 (Câu 01–50)", "Ôn câu làm sai").</summary>
    [Required]
    [MaxLength(150)]
    public string ScopeLabel { get; set; } = string.Empty;

    public int TotalQuestions { get; set; }

    public int CorrectAnswers { get; set; }

    /// <summary>Total elapsed time spent in seconds.</summary>
    public int DurationSeconds { get; set; }

    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;

    public JlptExamSet? ExamSet { get; set; }
}

using System.ComponentModel.DataAnnotations;

namespace LearnNN_WebBlazor.Data.Entities;

/// <summary>
/// Represents a standalone JLPT exam/practice bank (e.g., 200 N4 Kanji questions) isolated from English and Kanji writing tables.
/// <para>VN: Đại diện cho một bộ đề luyện thi JLPT độc lập (ví dụ: 200 câu Kanji JLPT N4), tách biệt với dữ liệu tiếng Anh và luyện viết Kanji.</para>
/// </summary>
public class JlptExamSet
{
    public int Id { get; set; }

    /// <summary>Unique machine-readable slug identifying the exam bank (e.g., "jlpt-n4-kanji-200").</summary>
    [Required]
    [MaxLength(100)]
    public string Code { get; set; } = string.Empty;

    /// <summary>Display title of the JLPT exam bank.</summary>
    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Optional subtitle describing focus areas or Mondai scope.</summary>
    [MaxLength(300)]
    public string? Subtitle { get; set; }

    /// <summary>JLPT proficiency level (e.g., N5, N4, N3, N2, N1).</summary>
    [Required]
    [MaxLength(20)]
    public string Level { get; set; } = "N4";

    /// <summary>Subject category (e.g., Kanji, Vocabulary, Grammar, Reading).</summary>
    [Required]
    [MaxLength(50)]
    public string Category { get; set; } = "Kanji";

    /// <summary>Optional attribution or material source name.</summary>
    [MaxLength(120)]
    public string? SourceName { get; set; }

    /// <summary>Serialized JSON payload containing exam strategies and study tips for this set.</summary>
    [MaxLength(4000)]
    public string? StudyTipsJson { get; set; }

    /// <summary>Display ordering index when listing multiple JLPT banks.</summary>
    public int DisplayOrder { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }

    public ICollection<JlptQuestion> Questions { get; set; } = new List<JlptQuestion>();

    public ICollection<JlptPracticeSession> Sessions { get; set; } = new List<JlptPracticeSession>();
}

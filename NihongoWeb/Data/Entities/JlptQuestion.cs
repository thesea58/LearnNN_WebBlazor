using System.ComponentModel.DataAnnotations;

namespace NihongoWeb.Data.Entities;

/// <summary>
/// Represents a single 4-choice JLPT question with sentence context, underlined target, answer metadata, and learner accuracy tracking.
/// <para>VN: Đại diện cho một câu hỏi trắc nghiệm 4 đáp án JLPT kèm câu ngữ cảnh, từ gạch chân, giải nghĩa và tiến độ làm bài của người học.</para>
/// </summary>
public class JlptQuestion
{
    public int Id { get; set; }

    public int JlptExamSetId { get; set; }

    /// <summary>Sequential question number inside the exam set (e.g., 1..200).</summary>
    public int QuestionNumber { get; set; }

    /// <summary>Part number grouping questions into manageable study sections (e.g., 1..4).</summary>
    public int PartNumber { get; set; } = 1;

    /// <summary>Human-readable label for the part (e.g., "Phần 1 (Câu 01–50)").</summary>
    [MaxLength(150)]
    public string PartTitle { get; set; } = string.Empty;

    /// <summary>JLPT Mondai type identifier (1 = Kanji reading, 2 = Kanji selection, etc.).</summary>
    public int MondaiType { get; set; } = 1;

    /// <summary>Short Mondai badge displayed on the question card.</summary>
    [MaxLength(120)]
    public string MondaiLabel { get; set; } = string.Empty;

    /// <summary>Full Japanese exam sentence containing <see cref="TargetText"/>.</summary>
    [Required]
    [MaxLength(500)]
    public string Sentence { get; set; } = string.Empty;

    /// <summary>Optional ruby-annotated sentence using {Kanji|hiragana} syntax exclusively on non-target words.</summary>
    [MaxLength(1000)]
    public string? SentenceFurigana { get; set; }

    /// <summary>Optional Vietnamese translation of the full exam sentence displayed after answering.</summary>
    [MaxLength(600)]
    public string? SentenceTranslationVi { get; set; }

    /// <summary>Exact substring within <see cref="Sentence"/> rendered with JLPT-style underline highlight.</summary>
    [Required]
    [MaxLength(100)]
    public string TargetText { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    public string Option1 { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    public string Option2 { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    public string Option3 { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    public string Option4 { get; set; } = string.Empty;

    /// <summary>Optional JSON array of 4 Kanji option forms revealed strictly during explanation/review (used in Mondai 3 where quiz choices are pure Hiragana/Katakana).</summary>
    [MaxLength(600)]
    public string? OptionsKanjiJson { get; set; }

    /// <summary>Optional JSON array of 4 Vietnamese translations for each answer option, revealed after answering (used in Mondai 3).</summary>
    [MaxLength(1200)]
    public string? OptionsMeaningViJson { get; set; }

    /// <summary>1-based index (1..4) of the correct option.</summary>
    public int CorrectOption { get; set; } = 1;

    /// <summary>Canonical Kanji form of the tested word.</summary>
    [MaxLength(100)]
    public string KanjiWord { get; set; } = string.Empty;

    /// <summary>Canonical Hiragana reading of the tested word.</summary>
    [MaxLength(150)]
    public string Reading { get; set; } = string.Empty;

    /// <summary>Sino-Vietnamese (Hán Việt) reading in uppercase.</summary>
    [MaxLength(120)]
    public string HanViet { get; set; } = string.Empty;

    /// <summary>Vietnamese meaning in exam context.</summary>
    [MaxLength(300)]
    public string MeaningVi { get; set; } = string.Empty;

    /// <summary>Pedagogical explanation and trap-avoidance tip for this question.</summary>
    [MaxLength(800)]
    public string Explanation { get; set; } = string.Empty;

    /// <summary>Total number of times the learner has answered this question.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Total number of correct attempts.</summary>
    public int CorrectCount { get; set; }

    /// <summary>Total number of incorrect attempts.</summary>
    public int WrongCount { get; set; }

    /// <summary>Outcome of the most recent attempt (null = never attempted, true = mastered/correct, false = needs review).</summary>
    public bool? LastAnswerCorrect { get; set; }

    /// <summary>Whether the learner starred this question for targeted review.</summary>
    public bool IsBookmarked { get; set; }

    public DateTime? LastAnsweredAt { get; set; }

    public JlptExamSet? ExamSet { get; set; }
}

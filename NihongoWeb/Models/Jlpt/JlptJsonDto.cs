using System.Text.Json.Serialization;

namespace NihongoWeb.Models.Jlpt;

/// <summary>
/// Root JSON payload representing a JLPT exam question bank used for seeding, importing, and exporting.
/// <para>VN: Mô hình JSON gốc biểu diễn một bộ đề luyện thi JLPT dùng cho khởi tạo dữ liệu mẫu, nhập và xuất JSON.</para>
/// </summary>
public class JlptExamSetJsonDto
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("subtitle")]
    public string? Subtitle { get; set; }

    [JsonPropertyName("level")]
    public string Level { get; set; } = "N4";

    [JsonPropertyName("category")]
    public string Category { get; set; } = "Kanji";

    [JsonPropertyName("source")]
    public string? Source { get; set; }

    [JsonPropertyName("total_questions")]
    public int TotalQuestions { get; set; }

    [JsonPropertyName("study_tips")]
    public JlptStudyTipsJsonDto? StudyTips { get; set; }

    [JsonPropertyName("parts")]
    public List<JlptPartJsonDto> Parts { get; set; } = new();

    [JsonPropertyName("questions")]
    public List<JlptQuestionJsonDto> Questions { get; set; } = new();
}

/// <summary>
/// Study guidelines and exam strategy tips bundled with a JLPT exam bank.
/// <para>VN: Hướng dẫn ôn luyện và mẹo làm bài đi kèm với bộ đề JLPT.</para>
/// </summary>
public class JlptStudyTipsJsonDto
{
    [JsonPropertyName("heading")]
    public string Heading { get; set; } = string.Empty;

    [JsonPropertyName("intro")]
    public string Intro { get; set; } = string.Empty;

    [JsonPropertyName("tips")]
    public List<string> Tips { get; set; } = new();
}

/// <summary>
/// Metadata describing a numbered part/section inside a JLPT exam JSON file.
/// <para>VN: Thông tin tóm tắt của một phần câu hỏi trong bộ đề JLPT JSON.</para>
/// </summary>
public class JlptPartJsonDto
{
    [JsonPropertyName("part")]
    public int Part { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("question_start")]
    public int QuestionStart { get; set; }

    [JsonPropertyName("question_end")]
    public int QuestionEnd { get; set; }

    [JsonPropertyName("total_questions")]
    public int TotalQuestions { get; set; }

    [JsonPropertyName("mondai_1_count")]
    public int Mondai1Count { get; set; }

    [JsonPropertyName("mondai_2_count")]
    public int Mondai2Count { get; set; }

    [JsonPropertyName("mondai_3_count")]
    public int Mondai3Count { get; set; }

    [JsonPropertyName("mondai_4_count")]
    public int Mondai4Count { get; set; }

    [JsonPropertyName("mondai_5_count")]
    public int Mondai5Count { get; set; }
}

/// <summary>
/// JSON DTO for an individual 4-option JLPT question with explanation and Kanji metadata.
/// <para>VN: DTO JSON cho từng câu hỏi trắc nghiệm 4 đáp án JLPT kèm giải nghĩa và thông tin Hán tự.</para>
/// </summary>
public class JlptQuestionJsonDto
{
    [JsonPropertyName("number")]
    public int Number { get; set; }

    [JsonPropertyName("part")]
    public int Part { get; set; } = 1;

    [JsonPropertyName("part_title")]
    public string PartTitle { get; set; } = string.Empty;

    [JsonPropertyName("mondai")]
    public int Mondai { get; set; } = 1;

    [JsonPropertyName("mondai_label")]
    public string MondaiLabel { get; set; } = string.Empty;

    [JsonPropertyName("sentence")]
    public string Sentence { get; set; } = string.Empty;

    [JsonPropertyName("sentence_furigana")]
    public string? SentenceFurigana { get; set; }

    [JsonPropertyName("sentence_translation_vi")]
    public string? SentenceTranslationVi { get; set; }

    [JsonPropertyName("target")]
    public string Target { get; set; } = string.Empty;

    [JsonPropertyName("options")]
    public List<string> Options { get; set; } = new();

    [JsonPropertyName("options_kanji")]
    public List<string>? OptionsKanji { get; set; }

    [JsonPropertyName("options_meaning_vi")]
    public List<string>? OptionsMeaningVi { get; set; }

    [JsonPropertyName("correct_option")]
    public int CorrectOption { get; set; } = 1;

    [JsonPropertyName("kanji")]
    public string Kanji { get; set; } = string.Empty;

    [JsonPropertyName("reading")]
    public string Reading { get; set; } = string.Empty;

    [JsonPropertyName("han_viet")]
    public string HanViet { get; set; } = string.Empty;

    [JsonPropertyName("meaning_vi")]
    public string MeaningVi { get; set; } = string.Empty;

    [JsonPropertyName("explanation")]
    public string Explanation { get; set; } = string.Empty;
}

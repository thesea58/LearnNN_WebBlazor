namespace LearnNN_WebBlazor.Models.Kanji;

/// <summary>
/// Aggregate progress metrics for a Kanji group displayed on the grid header and management screen.
/// <para>VN: Thống kê tiến độ tổng hợp của một nhóm Kanji hiển thị ở thanh tiêu đề lưới và trang quản lý.</para>
/// </summary>
public class KanjiGroupStatsDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int DisplayOrder { get; set; }
    public int TotalKanji { get; set; }
    public int LearnedKanji { get; set; }
    public int TotalVocabularies { get; set; }
    public int TotalWrites { get; set; }
    public DateTime CreatedAt { get; set; }

    public int UnlearnedKanji => Math.Max(0, TotalKanji - LearnedKanji);
    public double ProgressPercent => TotalKanji > 0 ? Math.Round((double)LearnedKanji * 100 / TotalKanji, 1) : 0;
}

/// <summary>
/// Lightweight projection of a Kanji entry optimized for fast grid rendering and instant client-side filtering.
/// <para>VN: Dữ liệu rút gọn của một chữ Kanji tối ưu cho lưới hiển thị nhanh và tìm kiếm tức thì phía giao diện.</para>
/// </summary>
public class KanjiGridCellDto
{
    public int Id { get; set; }
    public int KanjiGroupId { get; set; }
    public string Character { get; set; } = string.Empty;
    public string HanViet { get; set; } = string.Empty;
    public string? MeaningNote { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsLearned { get; set; }
    public int WriteCount { get; set; }
    public int VocabCount { get; set; }

    /// <summary>
    /// Pre-built lowercase searchable blob (kanji, Hán Việt with/without accents, On/Kun, vocab words and meanings).
    /// </summary>
    public string SearchIndex { get; set; } = string.Empty;
}

/// <summary>
/// Study session modes available in the Kanji study hub.
/// <para>VN: Các chế độ ôn tập có sẵn trong trang Ôn tập Kanji.</para>
/// </summary>
public enum KanjiStudyMode
{
    Flashcard = 0,
    Quiz = 1,
    WritingDrill = 2
}

/// <summary>
/// Question styles available for Kanji &amp; vocabulary multiple-choice quizzes.
/// <para>VN: Các dạng câu hỏi trắc nghiệm Kanji và từ vựng.</para>
/// </summary>
public enum KanjiQuizType
{
    Mixed = 0,
    KanjiToHanViet = 1,
    VocabToMeaning = 2,
    VocabToHiragana = 3
}

/// <summary>
/// Filter option for selecting which Kanji items to include in a study session.
/// <para>VN: Bộ lọc chọn tập chữ Kanji đưa vào phiên ôn tập.</para>
/// </summary>
public enum KanjiProgressFilter
{
    All = 0,
    UnlearnedOnly = 1,
    LearnedOnly = 2
}

/// <summary>
/// Represents a single generated 4-choice question for Kanji quiz practice.
/// <para>VN: Đại diện cho một câu hỏi trắc nghiệm 4 đáp án trong phần luyện tập Kanji.</para>
/// </summary>
public class KanjiQuizQuestionDto
{
    public int KanjiItemId { get; set; }
    public string KanjiCharacter { get; set; } = string.Empty;
    public string HanViet { get; set; } = string.Empty;
    public string PromptBadge { get; set; } = string.Empty;
    public string PromptMain { get; set; } = string.Empty;
    public string? PromptSub { get; set; }
    public string? SpeakText { get; set; }
    public string CorrectAnswer { get; set; } = string.Empty;
    public List<string> Options { get; set; } = new();
    public string Explanation { get; set; } = string.Empty;
}

/// <summary>
/// Individual SVG stroke vector extracted from KanjiVG for animated stroke-order playback.
/// <para>VN: Đường nét SVG đơn lẻ trích xuất từ KanjiVG phục vụ phát animation hướng dẫn thứ tự nét.</para>
/// </summary>
public class KanjiStrokePathDto
{
    public int Order { get; set; }
    public string PathData { get; set; } = string.Empty;
    public double StartX { get; set; }
    public double StartY { get; set; }
}

/// <summary>
/// Stroke order vector payload returned by the local KanjiVG cache/proxy endpoint.
/// <para>VN: Gói dữ liệu thứ tự nét vẽ Kanji trả về từ bộ đệm KanjiVG cục bộ.</para>
/// </summary>
public class KanjiStrokeOrderDto
{
    public string Character { get; set; } = string.Empty;
    public bool Available { get; set; }
    public string ViewBox { get; set; } = "0 0 109 109";
    public List<KanjiStrokePathDto> Strokes { get; set; } = new();
}

/// <summary>
/// Persisted client-side visual preferences for the Kanji workspace.
/// <para>VN: Cấu hình giao diện người dùng cho không gian học Kanji (lưu trong localStorage).</para>
/// </summary>
public class KanjiUserSettingsModel
{
    public bool LightTheme { get; set; } = false;
    public int MobileColumns { get; set; } = 8;
    public bool ShowHanVietOnGrid { get; set; } = false;
    public bool SoundEnabled { get; set; } = true;
    public bool ShowGhostByDefault { get; set; } = true;
    public bool ShowStrokeNumbersByDefault { get; set; } = true;
}

namespace LearnNN_WebBlazor.Models.Kanji;

/// <summary>
/// Determines how duplicate Kanji characters within the same group are handled during JSON import.
/// <para>VN: Quy định cách xử lý khi gặp chữ Kanji bị trùng trong cùng một nhóm lúc nhập JSON.</para>
/// </summary>
public enum KanjiDuplicateStrategy
{
    /// <summary>
    /// Keep existing Kanji untouched and skip incoming duplicate entries.
    /// </summary>
    Skip = 0,

    /// <summary>
    /// Update Hán Việt, readings, and vocabularies while preserving the learner's learned progress.
    /// </summary>
    UpdateKeepProgress = 1
}

/// <summary>
/// Determines the target group destination mode for bulk JSON import.
/// <para>VN: Xác định chế độ nhóm đích khi nhập hàng loạt từ vựng Kanji bằng JSON.</para>
/// </summary>
public enum KanjiImportTargetMode
{
    ExistingGroup = 0,
    NewGroup = 1,
    MultiGroupFromJson = 2
}

/// <summary>
/// Options controlling a bulk JSON import preview or execution.
/// <para>VN: Tùy chọn cấu hình cho quá trình xem trước hoặc thực thi nhập dữ liệu Kanji từ JSON.</para>
/// </summary>
public class KanjiImportOptions
{
    public KanjiImportTargetMode TargetMode { get; set; } = KanjiImportTargetMode.NewGroup;
    public int? ExistingGroupId { get; set; }
    public string NewGroupName { get; set; } = string.Empty;
    public string? NewGroupDescription { get; set; }
    public KanjiDuplicateStrategy DuplicateStrategy { get; set; } = KanjiDuplicateStrategy.Skip;
}

/// <summary>
/// Preview summary for a single group bundle parsed from JSON before persisting.
/// <para>VN: Thông tin xem trước cho từng nhóm Kanji được phân tích từ chuỗi JSON trước khi lưu.</para>
/// </summary>
public class KanjiGroupPreviewItemDto
{
    public string GroupName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool GroupAlreadyExists { get; set; }
    public int TotalKanjiInPayload { get; set; }
    public int NewKanjiCount { get; set; }
    public int DuplicateKanjiCount { get; set; }
    public int TotalVocabCount { get; set; }
    public List<string> SampleCharacters { get; set; } = new();
}

/// <summary>
/// Validation and dry-run preview result produced when parsing user JSON input.
/// <para>VN: Kết quả kiểm tra hợp lệ và xem trước dữ liệu khi phân tích JSON người dùng cung cấp.</para>
/// </summary>
public class KanjiImportPreviewDto
{
    public bool IsValid { get; set; }
    public string DetectedFormat { get; set; } = string.Empty;
    public int TotalGroups { get; set; }
    public int TotalKanji { get; set; }
    public int TotalNewKanji { get; set; }
    public int TotalDuplicateKanji { get; set; }
    public int TotalVocabularies { get; set; }
    public List<KanjiGroupPreviewItemDto> Groups { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}

/// <summary>
/// Final summary returned after committing a bulk JSON import into SQLite.
/// <para>VN: Kết quả tổng hợp trả về sau khi lưu thành công đợt nhập JSON Kanji vào SQLite.</para>
/// </summary>
public class KanjiImportResultDto
{
    public bool Success { get; set; }
    public int GroupsCreated { get; set; }
    public int KanjiAdded { get; set; }
    public int KanjiUpdated { get; set; }
    public int KanjiSkipped { get; set; }
    public int VocabulariesImported { get; set; }
    public int? PrimaryGroupId { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();
}

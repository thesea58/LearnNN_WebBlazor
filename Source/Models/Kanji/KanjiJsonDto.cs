using System.Text.Json.Serialization;

namespace LearnNN_WebBlazor.Models.Kanji;

/// <summary>
/// Represents a single Kanji entry matching the canonical kanji_n4.json schema for import and export.
/// <para>VN: Đại diện cho một bản ghi chữ Kanji theo chuẩn cấu trúc kanji_n4.json dùng cho nhập/xuất dữ liệu.</para>
/// </summary>
public class KanjiJsonItemDto
{
    [JsonPropertyName("kanji")]
    public string Kanji { get; set; } = string.Empty;

    [JsonPropertyName("han_viet")]
    public string HanViet { get; set; } = string.Empty;

    [JsonPropertyName("meaning_note")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MeaningNote { get; set; }

    [JsonPropertyName("cach_nho")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CachNho { get; set; }

    [JsonPropertyName("am_on")]
    public List<KanjiJsonReadingDto> AmOn { get; set; } = new();

    [JsonPropertyName("am_kun")]
    public List<KanjiJsonReadingDto> AmKun { get; set; } = new();
}

/// <summary>
/// Represents a reading group (On-yomi or Kun-yomi) and its linked vocabulary list in JSON.
/// <para>VN: Đại diện cho một nhóm âm đọc On hoặc Kun cùng danh sách từ vựng đi kèm trong JSON.</para>
/// </summary>
public class KanjiJsonReadingDto
{
    [JsonPropertyName("am")]
    public string Am { get; set; } = string.Empty;

    [JsonPropertyName("tu_vung")]
    public List<KanjiJsonVocabDto> TuVung { get; set; } = new();
}

/// <summary>
/// Represents an individual compound vocabulary item in JSON.
/// <para>VN: Đại diện cho một từ vựng ghép (chữ Hán, Hiragana, nghĩa tiếng Việt) trong JSON.</para>
/// </summary>
public class KanjiJsonVocabDto
{
    [JsonPropertyName("kanji")]
    public string Kanji { get; set; } = string.Empty;

    [JsonPropertyName("hiragana")]
    public string Hiragana { get; set; } = string.Empty;

    [JsonPropertyName("tieng_viet")]
    public string TiengViet { get; set; } = string.Empty;
}

/// <summary>
/// Represents a named group bundle for multi-group JSON import/export.
/// <para>VN: Đại diện cho gói một nhóm Kanji có tên và mô tả khi nhập/xuất nhiều nhóm bằng JSON.</para>
/// </summary>
public class KanjiJsonGroupBundleDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("items")]
    public List<KanjiJsonItemDto> Items { get; set; } = new();
}

/// <summary>
/// Root wrapper for importing or exporting multiple Kanji groups simultaneously in a single JSON file.
/// <para>VN: Đối tượng gốc hỗ trợ nhập hoặc xuất nhiều nhóm Kanji cùng lúc trong một file JSON.</para>
/// </summary>
public class KanjiMultiGroupJsonDto
{
    [JsonPropertyName("groups")]
    public List<KanjiJsonGroupBundleDto> Groups { get; set; } = new();
}

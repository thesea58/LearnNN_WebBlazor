using System.ComponentModel.DataAnnotations;

namespace LearnNN_WebBlazor.Models.Kanji;

/// <summary>
/// Editable form model for creating or updating a Kanji character along with its readings and vocabularies.
/// <para>VN: Mô hình form dùng để thêm mới hoặc chỉnh sửa chữ Kanji cùng các âm On/Kun và từ vựng liên quan.</para>
/// </summary>
public class KanjiFormModel
{
    public int Id { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn nhóm Kanji")]
    public int KanjiGroupId { get; set; }

    [Required(ErrorMessage = "Chữ Kanji không được để trống")]
    [MaxLength(10, ErrorMessage = "Chữ Kanji tối đa 10 ký tự")]
    public string Character { get; set; } = string.Empty;

    [Required(ErrorMessage = "Âm Hán Việt không được để trống")]
    [MaxLength(100, ErrorMessage = "Âm Hán Việt tối đa 100 ký tự")]
    public string HanViet { get; set; } = string.Empty;

    [MaxLength(300, ErrorMessage = "Ghi chú nghĩa tối đa 300 ký tự")]
    public string? MeaningNote { get; set; }

    [MaxLength(1500, ErrorMessage = "Cách nhớ mặt chữ tối đa 1500 ký tự")]
    public string? Mnemonic { get; set; }

    public bool IsLearned { get; set; }

    public List<KanjiReadingFormModel> Readings { get; set; } = new();
}

/// <summary>
/// Editable sub-form model representing one On-yomi or Kun-yomi reading group.
/// <para>VN: Mô hình form con đại diện cho một nhóm âm đọc On hoặc Kun.</para>
/// </summary>
public class KanjiReadingFormModel
{
    /// <summary>
    /// Unique client-side key to preserve Blazor @key stability during dynamic list edits.
    /// </summary>
    public Guid ClientKey { get; set; } = Guid.NewGuid();

    public string ReadingType { get; set; } = "On";

    public string Reading { get; set; } = string.Empty;

    public List<KanjiVocabFormModel> Vocabularies { get; set; } = new();
}

/// <summary>
/// Editable sub-form model representing one vocabulary example under a reading.
/// <para>VN: Mô hình form con đại diện cho một từ vựng ghép thuộc một âm đọc.</para>
/// </summary>
public class KanjiVocabFormModel
{
    /// <summary>
    /// Unique client-side key to preserve Blazor @key stability during dynamic list edits.
    /// </summary>
    public Guid ClientKey { get; set; } = Guid.NewGuid();

    public string Word { get; set; } = string.Empty;

    public string Hiragana { get; set; } = string.Empty;

    public string Meaning { get; set; } = string.Empty;
}

/// <summary>
/// Editable form model for creating or renaming a Kanji group.
/// <para>VN: Mô hình form dùng để tạo mới hoặc chỉnh sửa tên/mô tả nhóm Kanji.</para>
/// </summary>
public class KanjiGroupFormModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Tên nhóm Kanji không được để trống")]
    [MaxLength(120, ErrorMessage = "Tên nhóm Kanji tối đa 120 ký tự")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự")]
    public string? Description { get; set; }
}

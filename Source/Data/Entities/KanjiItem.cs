using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace LearnNN_WebBlazor.Data.Entities;

/// <summary>
/// Represents a single Kanji character entry with Sino-Vietnamese reading, learning status, and associated On/Kun readings.
/// <para>VN: Đại diện cho một chữ Kanji kèm âm Hán Việt, trạng thái tiến độ học và danh sách âm On/Kun.</para>
/// </summary>
[Table("KanjiItems")]
public class KanjiItem
{
    [Key]
    public int Id { get; set; }

    [Required]
    public int KanjiGroupId { get; set; }

    [Required(ErrorMessage = "Chữ Kanji không được để trống")]
    [MaxLength(10, ErrorMessage = "Chữ Kanji tối đa 10 ký tự")]
    public string Character { get; set; } = string.Empty;

    [Required(ErrorMessage = "Âm Hán Việt không được để trống")]
    [MaxLength(100, ErrorMessage = "Âm Hán Việt tối đa 100 ký tự")]
    public string HanViet { get; set; } = string.Empty;

    /// <summary>
    /// Optional concise Vietnamese meaning or short note for this Kanji.
    /// </summary>
    [MaxLength(300, ErrorMessage = "Ghi chú nghĩa tối đa 300 ký tự")]
    public string? MeaningNote { get; set; }

    /// <summary>
    /// Optional Mazii-style radical breakdown, component analysis, and visual mnemonic text for remembering the character shape.
    /// </summary>
    [MaxLength(1500, ErrorMessage = "Cách nhớ mặt chữ tối đa 1500 ký tự")]
    public string? Mnemonic { get; set; }

    /// <summary>
    /// Preserves the canonical curriculum sequence on the Kanji grid.
    /// </summary>
    public int DisplayOrder { get; set; }

    /// <summary>
    /// Binary learning progress state (false = unlearned, true = learned/highlighted on grid).
    /// </summary>
    public bool IsLearned { get; set; }

    /// <summary>
    /// Total number of completed handwriting practice attempts recorded for this Kanji.
    /// </summary>
    public int WriteCount { get; set; }

    public DateTime? LearnedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }

    [ForeignKey(nameof(KanjiGroupId))]
    public KanjiGroup? KanjiGroup { get; set; }

    /// <summary>
    /// On-yomi and Kun-yomi readings attached to this Kanji.
    /// </summary>
    public ICollection<KanjiReading> Readings { get; set; } = new List<KanjiReading>();
}

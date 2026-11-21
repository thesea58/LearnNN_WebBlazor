using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace LearnNN_WebBlazor.Data.Entities;

/// <summary>
/// Represents an On-yomi or Kun-yomi reading group for a specific Kanji character.
/// <para>VN: Đại diện cho một nhóm âm đọc On-yomi hoặc Kun-yomi của một chữ Kanji.</para>
/// </summary>
[Table("KanjiReadings")]
public class KanjiReading
{
    [Key]
    public int Id { get; set; }

    [Required]
    public int KanjiItemId { get; set; }

    /// <summary>
    /// Reading classification: "On" (音読み / Katakana) or "Kun" (訓読み / Hiragana).
    /// </summary>
    [Required]
    [MaxLength(10)]
    public string ReadingType { get; set; } = "On";

    [Required(ErrorMessage = "Âm đọc không được để trống")]
    [MaxLength(100, ErrorMessage = "Âm đọc tối đa 100 ký tự")]
    public string Reading { get; set; } = string.Empty;

    public int DisplayOrder { get; set; }

    [ForeignKey(nameof(KanjiItemId))]
    public KanjiItem? KanjiItem { get; set; }

    /// <summary>
    /// Compound words and vocabulary examples demonstrating this reading.
    /// </summary>
    public ICollection<KanjiVocabulary> Vocabularies { get; set; } = new List<KanjiVocabulary>();
}

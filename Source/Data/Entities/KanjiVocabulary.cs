using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace LearnNN_WebBlazor.Data.Entities;

/// <summary>
/// Represents a Japanese vocabulary example linked to a Kanji reading (Kanji form, Hiragana reading, Vietnamese meaning).
/// <para>VN: Đại diện cho một từ vựng tiếng Nhật gắn với âm đọc Kanji (chữ Hán, cách đọc Hiragana, nghĩa tiếng Việt).</para>
/// </summary>
[Table("KanjiVocabularies")]
public class KanjiVocabulary
{
    [Key]
    public int Id { get; set; }

    [Required]
    public int KanjiReadingId { get; set; }

    [Required(ErrorMessage = "Từ vựng Kanji không được để trống")]
    [MaxLength(100, ErrorMessage = "Từ vựng tối đa 100 ký tự")]
    public string Word { get; set; } = string.Empty;

    [Required(ErrorMessage = "Cách đọc Hiragana không được để trống")]
    [MaxLength(150, ErrorMessage = "Cách đọc Hiragana tối đa 150 ký tự")]
    public string Hiragana { get; set; } = string.Empty;

    [Required(ErrorMessage = "Nghĩa tiếng Việt không được để trống")]
    [MaxLength(300, ErrorMessage = "Nghĩa tiếng Việt tối đa 300 ký tự")]
    public string Meaning { get; set; } = string.Empty;

    public int DisplayOrder { get; set; }

    [ForeignKey(nameof(KanjiReadingId))]
    public KanjiReading? KanjiReading { get; set; }
}

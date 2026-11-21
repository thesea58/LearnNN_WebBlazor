using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace LearnNN_WebBlazor.Data.Entities;

/// <summary>
/// Represents a logical collection/deck of Kanji characters (e.g., Kanji N4, Kanji N5, Minna Lesson 26).
/// Isolated completely from English vocabulary topics.
/// <para>VN: Đại diện cho một nhóm/bộ chữ Kanji (VD: Kanji N4, Kanji N5), tách biệt hoàn toàn với chủ đề tiếng Anh.</para>
/// </summary>
[Table("KanjiGroups")]
public class KanjiGroup
{
    [Key]
    public int Id { get; set; }

    [Required(ErrorMessage = "Tên nhóm Kanji không được để trống")]
    [MaxLength(120, ErrorMessage = "Tên nhóm Kanji tối đa 120 ký tự")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự")]
    public string? Description { get; set; }

    /// <summary>
    /// Controls custom display ordering of groups in the Kanji workspace.
    /// </summary>
    public int DisplayOrder { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }

    /// <summary>
    /// Kanji items belonging to this group. Cascade-deleted when the group is removed.
    /// </summary>
    public ICollection<KanjiItem> KanjiItems { get; set; } = new List<KanjiItem>();
}

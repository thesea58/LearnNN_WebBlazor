using LearnNN_WebBlazor.Models.Kanji;

namespace LearnNN_WebBlazor.Services;

/// <summary>
/// Contract for retrieving and caching KanjiVG stroke order vector paths for animated writing guidance.
/// <para>VN: Giao diện dịch vụ lấy và lưu đệm dữ liệu vector thứ tự nét KanjiVG phục vụ hướng dẫn tập viết.</para>
/// </summary>
public interface IKanjiStrokeService
{
    /// <summary>
    /// Retrieves ordered SVG stroke paths for a single Kanji character.
    /// Always returns gracefully with Available = false when offline or unavailable.
    /// </summary>
    Task<KanjiStrokeOrderDto> GetStrokeOrderAsync(string character, CancellationToken cancellationToken = default);
}

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LearnNN_WebBlazor.Models.Kanji;

namespace LearnNN_WebBlazor.Services;

/// <summary>
/// Fetches, caches, and parses KanjiVG stroke order SVG data so the writing canvas can display stroke numbers and animations.
/// Gracefully falls back to Available = false when offline or when a character is missing from KanjiVG.
/// <para>VN: Dịch vụ tải, lưu đệm và phân tích dữ liệu nét viết SVG từ KanjiVG; tự động chuyển về chế độ mẫu chữ mờ khi ngoại tuyến.</para>
/// </summary>
public partial class KanjiStrokeService : IKanjiStrokeService
{
    #region Fields & Constants

    private readonly HttpClient _httpClient;
    private readonly ILogger<KanjiStrokeService> _logger;
    private readonly string _cacheDir;

    private static readonly ConcurrentDictionary<string, KanjiStrokeOrderDto> MemoryCache = new(StringComparer.Ordinal);
    private const string KanjiVgCdnTemplate = "https://cdn.jsdelivr.net/gh/KanjiVG/kanjivg@master/kanji/{0}.svg";

    [GeneratedRegex(@"^[Mm]\s*(-?\d+(?:\.\d+)?)[\s,]+(-?\d+(?:\.\d+)?)")]
    private static partial Regex MoveToRegex();

    [GeneratedRegex(@"<path\b[^>]*\bd=""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex SvgPathRegex();

    [GeneratedRegex(@"viewBox=""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex ViewBoxRegex();

    [GeneratedRegex(@"<text\b[^>]*transform=""matrix\(\s*1\s+0\s+0\s+1\s+(-?\d+(?:\.\d+)?)\s+(-?\d+(?:\.\d+)?)\s*\)""[^>]*>\s*(\d+)\s*</text>", RegexOptions.IgnoreCase)]
    private static partial Regex SvgStrokeNumberRegex();

    #endregion

    public KanjiStrokeService(HttpClient httpClient, ILogger<KanjiStrokeService> logger)
    {
        _httpClient = httpClient;
        _httpClient.Timeout = TimeSpan.FromSeconds(4);
        _logger = logger;
        _cacheDir = Path.Combine(AppContext.BaseDirectory, "KanjiVgCache");
    }

    #region Public Methods

    /// <inheritdoc />
    public async Task<KanjiStrokeOrderDto> GetStrokeOrderAsync(string character, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(character))
        {
            return new KanjiStrokeOrderDto { Character = string.Empty, Available = false };
        }

        // Extract the first Unicode scalar value (Kanji character)
        var rune = character.Trim().EnumerateRunes().First();
        string singleChar = rune.ToString();
        string hex = rune.Value.ToString("x5", CultureInfo.InvariantCulture);

        if (MemoryCache.TryGetValue(hex, out var cached))
        {
            return cached;
        }

        // A. Try local disk cache first
        string? svgContent = await TryReadDiskCacheAsync(hex, cancellationToken);

        // B. If not cached locally, attempt fast fetch from KanjiVG CDN
        if (svgContent is null)
        {
            svgContent = await TryFetchFromCdnAsync(hex, cancellationToken);
            if (svgContent is not null)
            {
                await TryWriteDiskCacheAsync(hex, svgContent, cancellationToken);
            }
        }

        if (string.IsNullOrWhiteSpace(svgContent))
        {
            // Do not permanently cache transient offline failures in memory
            return new KanjiStrokeOrderDto { Character = singleChar, Available = false };
        }

        // C. Parse SVG stroke paths and start coordinates
        var parsed = ParseKanjiVgSvg(singleChar, svgContent);
        if (parsed.Available)
        {
            MemoryCache[hex] = parsed;
        }

        return parsed;
    }

    #endregion

    #region Private Helpers

    private async Task<string?> TryReadDiskCacheAsync(string hex, CancellationToken ct)
    {
        try
        {
            string filePath = Path.Combine(_cacheDir, $"{hex}.svg");
            if (File.Exists(filePath))
            {
                return await File.ReadAllTextAsync(filePath, Encoding.UTF8, ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read KanjiVG cache file for {Hex}.", hex);
        }
        return null;
    }

    private async Task TryWriteDiskCacheAsync(string hex, string content, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(_cacheDir);
            string filePath = Path.Combine(_cacheDir, $"{hex}.svg");
            await File.WriteAllTextAsync(filePath, content, Encoding.UTF8, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not write KanjiVG cache file for {Hex}.", hex);
        }
    }

    private async Task<string?> TryFetchFromCdnAsync(string hex, CancellationToken ct)
    {
        try
        {
            string url = string.Format(CultureInfo.InvariantCulture, KanjiVgCdnTemplate, hex);
            using var response = await _httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            return await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "KanjiVG CDN unavailable for {Hex}; falling back to ghost character rendering.", hex);
            return null;
        }
    }

    private static KanjiStrokeOrderDto ParseKanjiVgSvg(string character, string svgContent)
    {
        var dto = new KanjiStrokeOrderDto
        {
            Character = character,
            Available = false,
            ViewBox = "0 0 109 109"
        };

        try
        {
            var vbMatch = ViewBoxRegex().Match(svgContent);
            if (vbMatch.Success)
            {
                dto.ViewBox = vbMatch.Groups[1].Value.Trim();
            }

            // Extract official hand-placed KanjiVG stroke number positions so adjacent stroke labels never overlap
            var numberPositions = new Dictionary<int, (double X, double Y)>();
            foreach (Match nm in SvgStrokeNumberRegex().Matches(svgContent))
            {
                if (double.TryParse(nm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double tx) &&
                    double.TryParse(nm.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double ty) &&
                    int.TryParse(nm.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int num))
                {
                    // Adjust SVG baseline y slightly upward so the circular badge centers neatly on the KanjiVG text spot
                    numberPositions[num] = (Math.Clamp(tx + 2.0, 5.5, 103.5), Math.Clamp(ty - 2.2, 5.5, 103.5));
                }
            }

            // Extract ordered stroke <path d="..."> elements directly (avoids KanjiVG custom DTD namespace errors)
            var matches = SvgPathRegex().Matches(svgContent);
            int order = 1;

            foreach (Match m in matches)
            {
                string d = m.Groups[1].Value.Trim();
                if (string.IsNullOrWhiteSpace(d))
                {
                    continue;
                }

                double startX = 0;
                double startY = 0;
                if (numberPositions.TryGetValue(order, out var officialPos))
                {
                    startX = officialPos.X;
                    startY = officialPos.Y;
                }
                else
                {
                    var moveMatch = MoveToRegex().Match(d);
                    if (moveMatch.Success)
                    {
                        double.TryParse(moveMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out startX);
                        double.TryParse(moveMatch.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out startY);
                    }
                }

                dto.Strokes.Add(new KanjiStrokePathDto
                {
                    Order = order++,
                    PathData = d,
                    StartX = startX,
                    StartY = startY
                });
            }

            dto.Available = dto.Strokes.Count > 0;
        }
        catch
        {
            dto.Available = false;
            dto.Strokes.Clear();
        }

        return dto;
    }

    #endregion
}

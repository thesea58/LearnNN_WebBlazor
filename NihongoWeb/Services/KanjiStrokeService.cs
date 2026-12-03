using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using NihongoWeb.Models.Kanji;

namespace NihongoWeb.Services;

/// <summary>
/// Fetches and parses KanjiVG stroke order SVG data directly in the browser (with in-memory caching) so the writing canvas
/// can display stroke numbers and animated stroke order guidance.
/// <para>VN: Dịch vụ tải và phân tích dữ liệu nét viết SVG từ KanjiVG trực tiếp trên trình duyệt; tự động chuyển về chữ mờ khi ngoại tuyến.</para>
/// </summary>
public partial class KanjiStrokeService : IKanjiStrokeService
{
    #region Fields & Constants

    private readonly HttpClient _httpClient;
    private readonly ILogger<KanjiStrokeService> _logger;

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
        _logger = logger;
    }

    #region Public Methods

    /// <inheritdoc />
    public async Task<KanjiStrokeOrderDto> GetStrokeOrderAsync(string character, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(character))
        {
            return new KanjiStrokeOrderDto { Character = string.Empty, Available = false };
        }

        var rune = character.Trim().EnumerateRunes().First();
        string singleChar = rune.ToString();
        string hex = rune.Value.ToString("x5", CultureInfo.InvariantCulture);

        if (MemoryCache.TryGetValue(hex, out var cached))
        {
            return cached;
        }

        string? svgContent = await TryFetchFromCdnAsync(hex, cancellationToken);
        if (string.IsNullOrWhiteSpace(svgContent))
        {
            return new KanjiStrokeOrderDto { Character = singleChar, Available = false };
        }

        var parsed = ParseKanjiVgSvg(singleChar, svgContent);
        if (parsed.Available)
        {
            MemoryCache[hex] = parsed;
        }

        return parsed;
    }

    #endregion

    #region Private Helpers

    private async Task<string?> TryFetchFromCdnAsync(string hex, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));

            string url = string.Format(CultureInfo.InvariantCulture, KanjiVgCdnTemplate, hex);
            using var response = await _httpClient.GetAsync(url, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            return await response.Content.ReadAsStringAsync(cts.Token);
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

            var numberPositions = new Dictionary<int, (double X, double Y)>();
            foreach (Match nm in SvgStrokeNumberRegex().Matches(svgContent))
            {
                if (double.TryParse(nm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double tx) &&
                    double.TryParse(nm.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double ty) &&
                    int.TryParse(nm.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int num))
                {
                    numberPositions[num] = (Math.Clamp(tx + 2.0, 5.5, 103.5), Math.Clamp(ty - 2.2, 5.5, 103.5));
                }
            }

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

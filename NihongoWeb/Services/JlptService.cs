using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NihongoWeb.Data.Entities;
using NihongoWeb.Models.Jlpt;

namespace NihongoWeb.Services;

/// <summary>
/// Browser-backed implementation of IJlptService storing all JLPT exam sets, questions, bookmarks, attempts, and history in IndexedDB.
/// Auto-seeds the bundled 200-question Kanji and 200-question Mondai 3 N4 banks from static JSON on first visit.
/// <para>VN: Triển khai nghiệp vụ luyện thi JLPT chạy hoàn toàn trên trình duyệt (IndexedDB), tự động nạp 400 câu JLPT N4 từ JSON tĩnh.</para>
/// </summary>
public class JlptService(
    BrowserDbStore dbStore,
    HttpClient httpClient,
    ILogger<JlptService> logger) : IJlptService
{
    #region Constants, State & JSON Options

    public const string DefaultN4KanjiSetCode = "jlpt-n4-kanji-200";
    public const string DefaultN4Mondai3SetCode = "jlpt-n4-mondai3-200";
    public const string DefaultN4Mondai4SetCode = "jlpt-n4-mondai4-150";
    public const string DefaultN4Mondai5SetCode = "jlpt-n4-mondai5-150";

    private const string StorageKey = "jlpt_state_v1";
    private const string DefaultN4SeedUrl = "data-json/jlpt_n4_kanji_200.json";
    private const string DefaultN4Mondai3SeedUrl = "data-json/jlpt_n4_mondai3_200.json";
    private const string DefaultN4Mondai4SeedUrl = "data-json/jlpt_n4_mondai4_150.json";
    private const string DefaultN4Mondai5SeedUrl = "data-json/jlpt_n4_mondai5_150.json";

    private static readonly JsonSerializerOptions ReadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private static readonly JsonSerializerOptions WriteJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions StoreJsonOptions = new()
    {
        WriteIndented = false,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private JlptDbState? _state;
    private bool _seedChecked;

    private sealed class JlptDbState
    {
        public int NextSetId { get; set; } = 1;
        public int NextQuestionId { get; set; } = 1;
        public int NextSessionId { get; set; } = 1;
        public List<JlptExamSet> ExamSets { get; set; } = new();
        public List<JlptQuestion> Questions { get; set; } = new();
        public List<JlptPracticeSession> Sessions { get; set; } = new();
    }

    #endregion

    #region Persistence & Seeding

    private async Task<JlptDbState> EnsureLoadedAsync()
    {
        if (_state is not null)
        {
            return _state;
        }

        await _gate.WaitAsync();
        try
        {
            if (_state is not null)
            {
                return _state;
            }

            string? raw = await dbStore.GetStringAsync(StorageKey);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    var loaded = JsonSerializer.Deserialize<JlptDbState>(raw, ReadJsonOptions);
                    if (loaded is not null)
                    {
                        NormalizeState(loaded);
                        _state = loaded;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not deserialize stored JLPT state; reinitializing.");
                }
            }

            _state ??= new JlptDbState();
        }
        finally
        {
            _gate.Release();
        }

        if (!_seedChecked)
        {
            _seedChecked = true;
            await SeedDefaultJlptIfEmptyAsync();
        }

        return _state;
    }

    private async Task SaveStateAsync()
    {
        if (_state is null) return;
        string json = JsonSerializer.Serialize(_state, StoreJsonOptions);
        await dbStore.SetStringAsync(StorageKey, json);
    }

    private static void NormalizeState(JlptDbState state)
    {
        state.ExamSets ??= new();
        state.Questions ??= new();
        state.Sessions ??= new();

        int maxSetId = state.ExamSets.Count > 0 ? state.ExamSets.Max(s => s.Id) : 0;
        int maxQuestionId = state.Questions.Count > 0 ? state.Questions.Max(q => q.Id) : 0;
        int maxSessionId = state.Sessions.Count > 0 ? state.Sessions.Max(s => s.Id) : 0;

        state.NextSetId = Math.Max(state.NextSetId, maxSetId + 1);
        state.NextQuestionId = Math.Max(state.NextQuestionId, maxQuestionId + 1);
        state.NextSessionId = Math.Max(state.NextSessionId, maxSessionId + 1);
    }

    public sealed class JlptQuestionProgressEntry
    {
        public string SetCode { get; set; } = string.Empty;
        public int QuestionNumber { get; set; }
        public int AttemptCount { get; set; }
        public int CorrectCount { get; set; }
        public int WrongCount { get; set; }
        public bool? LastAnswerCorrect { get; set; }
        public bool IsBookmarked { get; set; }
        public DateTime? LastAnsweredAt { get; set; }
    }

    public sealed class JlptSessionProgressEntry
    {
        public string SetCode { get; set; } = string.Empty;
        public string Mode { get; set; } = "Practice";
        public string ScopeLabel { get; set; } = string.Empty;
        public int TotalQuestions { get; set; }
        public int CorrectAnswers { get; set; }
        public int DurationSeconds { get; set; }
        public DateTime CompletedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// Exports only lightweight JLPT learner progress &amp; session history — typically &lt;20 KB.
    /// </summary>
    public async Task<(List<JlptQuestionProgressEntry> Questions, List<JlptSessionProgressEntry> Sessions)> ExportProgressOnlyAsync()
    {
        var state = await EnsureLoadedAsync();
        var codeBySetId = state.ExamSets.ToDictionary(s => s.Id, s => s.Code);

        var qList = state.Questions
            .Where(q => q.AttemptCount > 0 || q.IsBookmarked)
            .Select(q => new JlptQuestionProgressEntry
            {
                SetCode = codeBySetId.TryGetValue(q.JlptExamSetId, out var code) ? code : string.Empty,
                QuestionNumber = q.QuestionNumber,
                AttemptCount = q.AttemptCount,
                CorrectCount = q.CorrectCount,
                WrongCount = q.WrongCount,
                LastAnswerCorrect = q.LastAnswerCorrect,
                IsBookmarked = q.IsBookmarked,
                LastAnsweredAt = q.LastAnsweredAt
            })
            .ToList();

        var sList = state.Sessions
            .Select(s => new JlptSessionProgressEntry
            {
                SetCode = codeBySetId.TryGetValue(s.JlptExamSetId, out var code) ? code : string.Empty,
                Mode = s.Mode,
                ScopeLabel = s.ScopeLabel,
                TotalQuestions = s.TotalQuestions,
                CorrectAnswers = s.CorrectAnswers,
                DurationSeconds = s.DurationSeconds,
                CompletedAt = s.CompletedAt
            })
            .ToList();

        return (qList, sList);
    }

    /// <summary>
    /// Applies lightweight JLPT question progress and session history onto the loaded exam sets.
    /// </summary>
    public async Task<(bool Success, int AppliedQuestions, int AppliedSessions, string? Error)> ImportProgressOnlyAsync(
        List<JlptQuestionProgressEntry>? questionEntries,
        List<JlptSessionProgressEntry>? sessionEntries)
    {
        if (questionEntries is null && sessionEntries is null)
            return (false, 0, 0, "Không có dữ liệu JlptProgress.");

        try
        {
            var state = await EnsureLoadedAsync();
            var setIdByCode = state.ExamSets.ToDictionary(s => s.Code.Trim().ToLowerInvariant(), s => s.Id);
            var questionMap = state.Questions.ToDictionary(q => (q.JlptExamSetId, q.QuestionNumber));

            int appliedQ = 0;
            if (questionEntries is not null)
            {
                foreach (var entry in questionEntries)
                {
                    string codeKey = (entry.SetCode ?? string.Empty).Trim().ToLowerInvariant();
                    if (!setIdByCode.TryGetValue(codeKey, out int setId)) continue;
                    if (!questionMap.TryGetValue((setId, entry.QuestionNumber), out var target)) continue;

                    target.AttemptCount = entry.AttemptCount;
                    target.CorrectCount = entry.CorrectCount;
                    target.WrongCount = entry.WrongCount;
                    target.LastAnswerCorrect = entry.LastAnswerCorrect;
                    target.IsBookmarked = entry.IsBookmarked;
                    target.LastAnsweredAt = entry.LastAnsweredAt;
                    appliedQ++;
                }
            }

            int appliedS = 0;
            if (sessionEntries is not null && sessionEntries.Count > 0)
            {
                state.Sessions.Clear();
                foreach (var s in sessionEntries)
                {
                    string codeKey = (s.SetCode ?? string.Empty).Trim().ToLowerInvariant();
                    if (!setIdByCode.TryGetValue(codeKey, out int setId)) continue;

                    state.Sessions.Add(new JlptPracticeSession
                    {
                        Id = state.NextSessionId++,
                        JlptExamSetId = setId,
                        Mode = s.Mode,
                        ScopeLabel = s.ScopeLabel,
                        TotalQuestions = s.TotalQuestions,
                        CorrectAnswers = s.CorrectAnswers,
                        DurationSeconds = s.DurationSeconds,
                        CompletedAt = s.CompletedAt
                    });
                    appliedS++;
                }
            }

            await SaveStateAsync();
            return (true, appliedQ, appliedS, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to apply compact JLPT progress.");
            return (false, 0, 0, ex.Message);
        }
    }

    /// <summary>
    /// Exports the raw browser JLPT state JSON (including attempts, bookmarks, and session history) for full backup/sync.
    /// </summary>
    public async Task<string> ExportRawStateJsonAsync()
    {
        var state = await EnsureLoadedAsync();
        return JsonSerializer.Serialize(state, StoreJsonOptions);
    }

    /// <summary>
    /// Restores a previously exported raw browser JLPT state JSON (including all progress).
    /// </summary>
    public async Task<(bool Success, string? Error)> ImportRawStateJsonAsync(string rawStateJson)
    {
        if (string.IsNullOrWhiteSpace(rawStateJson)) return (false, "Dữ liệu JlptState trống.");

        try
        {
            var loaded = JsonSerializer.Deserialize<JlptDbState>(rawStateJson, ReadJsonOptions);
            if (loaded is null) return (false, "Không thể phân tích JlptState.");
            NormalizeState(loaded);
            _state = loaded;
            _seedChecked = true;
            await SaveStateAsync();
            return (true, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to restore JLPT raw state.");
            return (false, ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task SeedDefaultJlptIfEmptyAsync()
    {
        await SeedBundledExamSetAsync(DefaultN4KanjiSetCode, DefaultN4SeedUrl, expectedCount: 200);
        await SeedBundledExamSetAsync(DefaultN4Mondai3SetCode, DefaultN4Mondai3SeedUrl, expectedCount: 200);
        await SeedBundledExamSetAsync(DefaultN4Mondai4SetCode, DefaultN4Mondai4SeedUrl, expectedCount: 150);
        await SeedBundledExamSetAsync(DefaultN4Mondai5SetCode, DefaultN4Mondai5SeedUrl, expectedCount: 150);
    }

    private async Task SeedBundledExamSetAsync(string setCode, string seedUrl, int expectedCount)
    {
        var state = _state ?? await EnsureLoadedAsync();

        var existingSet = state.ExamSets.FirstOrDefault(s => s.Code == setCode);
        if (existingSet is not null)
        {
            var existingQuestions = state.Questions.Where(q => q.JlptExamSetId == existingSet.Id).ToList();
            if (existingQuestions.Count >= expectedCount)
            {
                // Backfill bundled enrichments (4-option translations, Mondai 4 prompt translations & full furigana)
                // for existing IndexedDB users without overwriting custom user edits.
                bool needsOptionMeanings =
                    (string.Equals(setCode, DefaultN4Mondai3SetCode, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(setCode, DefaultN4Mondai4SetCode, StringComparison.OrdinalIgnoreCase))
                    && existingQuestions.All(q => string.IsNullOrWhiteSpace(q.OptionsMeaningViJson));

                bool needsMondai4PromptAndFurigana =
                    string.Equals(setCode, DefaultN4Mondai4SetCode, StringComparison.OrdinalIgnoreCase)
                    && (existingQuestions.Any(q =>
                            string.IsNullOrWhiteSpace(q.SentenceTranslationVi)
                            || q.SentenceTranslationVi.StartsWith("Tương đương:", StringComparison.Ordinal))
                        || existingQuestions.All(q =>
                            string.IsNullOrWhiteSpace(q.SentenceFurigana)
                            || !q.SentenceFurigana.Contains('{', StringComparison.Ordinal)));

                if (needsOptionMeanings || needsMondai4PromptAndFurigana)
                {
                    await BackfillBundledEnrichmentAsync(
                        existingQuestions,
                        seedUrl,
                        setCode,
                        backfillOptions: needsOptionMeanings,
                        backfillPromptAndFurigana: needsMondai4PromptAndFurigana);
                }
                return;
            }
        }

        try
        {
            string rawJson = await httpClient.GetStringAsync(seedUrl);
            var result = await ImportExamSetJsonAsync(rawJson);
            if (result.Success)
            {
                logger.LogInformation("Seeded JLPT dataset {SetCode} in browser: {Added} added, {Updated} updated.",
                    setCode, result.QuestionsAdded, result.QuestionsUpdated);
            }
            else
            {
                logger.LogWarning("Failed to seed JLPT dataset {SetCode}: {Errors}", setCode, string.Join("; ", result.Errors));
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error while seeding JLPT dataset {SetCode} from {SeedUrl}.", setCode, seedUrl);
        }
    }

    private async Task BackfillBundledEnrichmentAsync(
        List<JlptQuestion> existingQuestions,
        string seedUrl,
        string setCode,
        bool backfillOptions,
        bool backfillPromptAndFurigana)
    {
        try
        {
            string cacheBustedUrl = seedUrl.Contains('?', StringComparison.Ordinal)
                ? $"{seedUrl}&v=3"
                : $"{seedUrl}?v=3";
            string rawJson = await httpClient.GetStringAsync(cacheBustedUrl);
            var payload = JsonSerializer.Deserialize<JlptExamSetJsonDto>(rawJson.Trim().TrimStart('\uFEFF'), ReadJsonOptions);
            if (payload is null || payload.Questions.Count == 0) return;

            var byNum = existingQuestions.ToDictionary(q => q.QuestionNumber);
            int updated = 0;
            foreach (var dto in payload.Questions)
            {
                if (!byNum.TryGetValue(dto.Number, out var target)) continue;
                bool touched = false;

                if (backfillOptions
                    && dto.OptionsMeaningVi is { Count: >= 4 }
                    && string.IsNullOrWhiteSpace(target.OptionsMeaningViJson))
                {
                    target.OptionsMeaningViJson = SerializeOptionList(dto.OptionsMeaningVi);
                    touched = true;
                }

                if (backfillPromptAndFurigana)
                {
                    if (!string.IsNullOrWhiteSpace(dto.SentenceTranslationVi)
                        && (string.IsNullOrWhiteSpace(target.SentenceTranslationVi)
                            || target.SentenceTranslationVi.StartsWith("Tương đương:", StringComparison.Ordinal)))
                    {
                        target.SentenceTranslationVi = dto.SentenceTranslationVi.Trim();
                        touched = true;
                    }

                    if (!string.IsNullOrWhiteSpace(dto.SentenceFurigana)
                        && dto.SentenceFurigana.Contains('{', StringComparison.Ordinal)
                        && (string.IsNullOrWhiteSpace(target.SentenceFurigana)
                            || !target.SentenceFurigana.Contains('{', StringComparison.Ordinal)))
                    {
                        target.SentenceFurigana = dto.SentenceFurigana.Trim();
                        touched = true;
                    }
                }

                if (touched) updated++;
            }

            if (updated > 0)
            {
                await SaveStateAsync();
                logger.LogInformation("Backfilled bundled enrichments for {Count} questions in {SetCode}.", updated, setCode);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not backfill bundled enrichments for {SetCode} from {SeedUrl}.", setCode, seedUrl);
        }
    }

    #endregion

    #region Exam Bank Queries

    /// <inheritdoc />
    public async Task<List<JlptExamSetSummaryDto>> GetExamSetsWithStatsAsync()
    {
        var state = await EnsureLoadedAsync();

        var sets = state.ExamSets
            .OrderBy(s => s.DisplayOrder)
            .ThenBy(s => s.Id)
            .ToList();

        var questionsBySet = state.Questions
            .GroupBy(q => q.JlptExamSetId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<JlptExamSetSummaryDto>(sets.Count);

        foreach (var set in sets)
        {
            questionsBySet.TryGetValue(set.Id, out var qs);
            qs ??= [];

            var parts = qs
                .GroupBy(q => q.PartNumber)
                .OrderBy(g => g.Key)
                .Select(g =>
                {
                    var ordered = g.OrderBy(x => x.QuestionNumber).ToList();
                    string title = ordered.Select(x => x.PartTitle).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                        ?? $"Phần {g.Key}";
                    return new JlptPartSummaryDto
                    {
                        PartNumber = g.Key,
                        PartTitle = title,
                        QuestionStart = ordered.First().QuestionNumber,
                        QuestionEnd = ordered.Last().QuestionNumber,
                        TotalQuestions = ordered.Count,
                        AttemptedCount = ordered.Count(x => x.AttemptCount > 0),
                        MasteredCount = ordered.Count(x => x.LastAnswerCorrect == true),
                        WrongCount = ordered.Count(x => x.LastAnswerCorrect == false),
                        Mondai1Count = ordered.Count(x => x.MondaiType == 1),
                        Mondai2Count = ordered.Count(x => x.MondaiType == 2),
                        Mondai3Count = ordered.Count(x => x.MondaiType == 3),
                        Mondai4Count = ordered.Count(x => x.MondaiType == 4),
                        Mondai5Count = ordered.Count(x => x.MondaiType == 5)
                    };
                })
                .ToList();

            result.Add(new JlptExamSetSummaryDto
            {
                Id = set.Id,
                Code = set.Code,
                Title = set.Title,
                Subtitle = set.Subtitle,
                Level = set.Level,
                Category = set.Category,
                SourceName = set.SourceName,
                StudyTips = DeserializeStudyTips(set.StudyTipsJson),
                TotalQuestions = qs.Count,
                AttemptedCount = qs.Count(q => q.AttemptCount > 0),
                MasteredCount = qs.Count(q => q.LastAnswerCorrect == true),
                WrongCount = qs.Count(q => q.LastAnswerCorrect == false),
                BookmarkedCount = qs.Count(q => q.IsBookmarked),
                Parts = parts
            });
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<List<JlptQuestionItemDto>> GetSessionQuestionsAsync(JlptSessionFilterOptions options)
    {
        var state = await EnsureLoadedAsync();

        IEnumerable<JlptQuestion> query = state.Questions.Where(q => q.JlptExamSetId == options.ExamSetId);

        if (options.PartNumber.HasValue && options.PartNumber.Value > 0)
        {
            query = query.Where(q => q.PartNumber == options.PartNumber.Value);
        }

        query = options.MondaiFilter switch
        {
            JlptMondaiFilter.Mondai1 => query.Where(q => q.MondaiType == 1),
            JlptMondaiFilter.Mondai2 => query.Where(q => q.MondaiType == 2),
            JlptMondaiFilter.Mondai3 => query.Where(q => q.MondaiType == 3),
            JlptMondaiFilter.Mondai4 => query.Where(q => q.MondaiType == 4),
            JlptMondaiFilter.Mondai5 => query.Where(q => q.MondaiType == 5),
            _ => query
        };

        query = options.QuestionFilter switch
        {
            JlptQuestionFilter.Unanswered => query.Where(q => q.AttemptCount == 0),
            JlptQuestionFilter.WrongOnly => query.Where(q => q.LastAnswerCorrect == false),
            JlptQuestionFilter.BookmarkedOnly => query.Where(q => q.IsBookmarked),
            JlptQuestionFilter.MasteredOnly => query.Where(q => q.LastAnswerCorrect == true),
            _ => query
        };

        var dtos = query
            .OrderBy(q => q.QuestionNumber)
            .Select(MapToDto)
            .ToList();

        if (options.ShuffleQuestions && dtos.Count > 1)
        {
            ShuffleList(dtos);
        }

        if (options.Limit > 0 && dtos.Count > options.Limit)
        {
            dtos = dtos.Take(options.Limit).ToList();
        }

        if (options.ShuffleOptions)
        {
            foreach (var dto in dtos)
            {
                dto.ShuffleAnswerOptions();
            }
        }

        return dtos;
    }

    /// <inheritdoc />
    public async Task<List<JlptQuestionItemDto>> GetAllQuestionsInSetAsync(int examSetId)
    {
        var state = await EnsureLoadedAsync();

        return state.Questions
            .Where(q => q.JlptExamSetId == examSetId)
            .OrderBy(q => q.QuestionNumber)
            .Select(MapToDto)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<JlptQuestionItemDto?> GetQuestionByIdAsync(int questionId)
    {
        var state = await EnsureLoadedAsync();
        var entity = state.Questions.FirstOrDefault(q => q.Id == questionId);
        return entity is null ? null : MapToDto(entity);
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message, JlptQuestionItemDto? UpdatedQuestion)> UpdateQuestionAsync(JlptQuestionEditModel model)
    {
        // A. Validate required fields before mutating persisted browser state
        if (model is null || model.Id <= 0)
        {
            return (false, "Không xác định được câu hỏi cần chỉnh sửa.", null);
        }

        string sentence = (model.Sentence ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(sentence))
        {
            return (false, "Nội dung câu hỏi tiếng Nhật không được để trống.", null);
        }

        string[] opts =
        [
            (model.Option1 ?? string.Empty).Trim(),
            (model.Option2 ?? string.Empty).Trim(),
            (model.Option3 ?? string.Empty).Trim(),
            (model.Option4 ?? string.Empty).Trim()
        ];

        if (opts.Any(string.IsNullOrWhiteSpace))
        {
            return (false, "Cần nhập đầy đủ cả 4 đáp án lựa chọn.", null);
        }

        if (model.CorrectOption < 1 || model.CorrectOption > 4)
        {
            return (false, "Đáp án đúng phải nằm trong khoảng từ 1 đến 4.", null);
        }

        // B. Locate entity in state and apply updates while preserving learner progress
        var state = await EnsureLoadedAsync();
        var entity = state.Questions.FirstOrDefault(q => q.Id == model.Id);
        if (entity is null)
        {
            return (false, "Không tìm thấy câu hỏi trong ngân hàng dữ liệu.", null);
        }

        entity.Sentence = sentence;
        entity.SentenceFurigana = string.IsNullOrWhiteSpace(model.SentenceFurigana) ? null : model.SentenceFurigana.Trim();
        entity.SentenceTranslationVi = string.IsNullOrWhiteSpace(model.SentenceTranslationVi) ? null : model.SentenceTranslationVi.Trim();
        entity.TargetText = string.IsNullOrWhiteSpace(model.TargetText) ? entity.TargetText : model.TargetText.Trim();
        entity.Option1 = opts[0];
        entity.Option2 = opts[1];
        entity.Option3 = opts[2];
        entity.Option4 = opts[3];

        var kanjiList = new List<string>
        {
            (model.OptionKanji1 ?? string.Empty).Trim(),
            (model.OptionKanji2 ?? string.Empty).Trim(),
            (model.OptionKanji3 ?? string.Empty).Trim(),
            (model.OptionKanji4 ?? string.Empty).Trim()
        };
        entity.OptionsKanjiJson = kanjiList.Any(s => !string.IsNullOrWhiteSpace(s))
            ? SerializeOptionList(kanjiList)
            : null;

        var meaningList = new List<string>
        {
            (model.OptionMeaningVi1 ?? string.Empty).Trim(),
            (model.OptionMeaningVi2 ?? string.Empty).Trim(),
            (model.OptionMeaningVi3 ?? string.Empty).Trim(),
            (model.OptionMeaningVi4 ?? string.Empty).Trim()
        };
        entity.OptionsMeaningViJson = meaningList.Any(s => !string.IsNullOrWhiteSpace(s))
            ? SerializeOptionList(meaningList)
            : null;

        entity.CorrectOption = model.CorrectOption;
        entity.KanjiWord = (model.KanjiWord ?? string.Empty).Trim();
        entity.Reading = (model.Reading ?? string.Empty).Trim();
        entity.HanViet = (model.HanViet ?? string.Empty).Trim();
        entity.MeaningVi = (model.MeaningVi ?? string.Empty).Trim();
        entity.Explanation = (model.Explanation ?? string.Empty).Trim();

        // C. Persist state to IndexedDB and return refreshed canonical DTO
        await SaveStateAsync();
        return (true, $"Đã cập nhật câu #{entity.QuestionNumber}.", MapToDto(entity));
    }

    #endregion

    #region Progress, Bookmarks & Session History

    /// <inheritdoc />
    public async Task RecordAnswerAsync(int questionId, bool isCorrect)
    {
        var state = await EnsureLoadedAsync();
        var question = state.Questions.FirstOrDefault(q => q.Id == questionId);
        if (question is null) return;

        ApplyAnswerUpdate(question, isCorrect, DateTime.UtcNow);
        await SaveStateAsync();
    }

    /// <inheritdoc />
    public async Task RecordBatchAnswersAsync(IEnumerable<(int QuestionId, bool IsCorrect)> results)
    {
        var items = results.ToList();
        if (items.Count == 0) return;

        var state = await EnsureLoadedAsync();
        var byId = state.Questions.ToDictionary(q => q.Id);
        DateTime now = DateTime.UtcNow;

        foreach (var (questionId, isCorrect) in items)
        {
            if (byId.TryGetValue(questionId, out var q))
            {
                ApplyAnswerUpdate(q, isCorrect, now);
            }
        }

        await SaveStateAsync();
    }

    /// <inheritdoc />
    public async Task<bool> ToggleBookmarkAsync(int questionId)
    {
        var state = await EnsureLoadedAsync();
        var question = state.Questions.FirstOrDefault(q => q.Id == questionId);
        if (question is null) return false;

        question.IsBookmarked = !question.IsBookmarked;
        await SaveStateAsync();
        return question.IsBookmarked;
    }

    /// <inheritdoc />
    public async Task SavePracticeSessionAsync(JlptPracticeSession session)
    {
        var state = await EnsureLoadedAsync();
        session.Id = state.NextSessionId++;
        session.CompletedAt = DateTime.UtcNow;
        session.ExamSet = null;
        state.Sessions.Add(session);
        await SaveStateAsync();
    }

    /// <inheritdoc />
    public async Task<List<JlptPracticeSession>> GetRecentSessionsAsync(int examSetId, int take = 8)
    {
        var state = await EnsureLoadedAsync();

        return state.Sessions
            .Where(s => s.JlptExamSetId == examSetId)
            .OrderByDescending(s => s.CompletedAt)
            .ThenByDescending(s => s.Id)
            .Take(take)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> ResetSetProgressAsync(int examSetId)
    {
        var state = await EnsureLoadedAsync();
        var questions = state.Questions.Where(q => q.JlptExamSetId == examSetId).ToList();
        if (questions.Count == 0)
        {
            return (false, "Bộ đề không có câu hỏi nào.");
        }

        foreach (var q in questions)
        {
            q.AttemptCount = 0;
            q.CorrectCount = 0;
            q.WrongCount = 0;
            q.LastAnswerCorrect = null;
            q.LastAnsweredAt = null;
        }

        await SaveStateAsync();
        return (true, $"Đã đặt lại tiến độ của {questions.Count} câu hỏi về trạng thái Chưa làm.");
    }

    #endregion

    #region JSON Import & Export

    /// <inheritdoc />
    public async Task<JlptImportResultDto> ImportExamSetJsonAsync(string rawJson)
    {
        var result = new JlptImportResultDto();

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            result.Errors.Add("Nội dung JSON không được để trống.");
            result.Message = result.Errors[0];
            return result;
        }

        JlptExamSetJsonDto? payload;
        try
        {
            payload = JsonSerializer.Deserialize<JlptExamSetJsonDto>(rawJson.Trim().TrimStart('\uFEFF'), ReadJsonOptions);
        }
        catch (JsonException ex)
        {
            result.Errors.Add($"Cú pháp JSON không hợp lệ: {ex.Message}");
            result.Message = result.Errors[0];
            return result;
        }

        if (payload is null || payload.Questions.Count == 0)
        {
            result.Errors.Add("JSON không chứa danh sách câu hỏi (`questions`).");
            result.Message = result.Errors[0];
            return result;
        }

        string title = string.IsNullOrWhiteSpace(payload.Title) ? "Bộ đề JLPT nhập mới" : payload.Title.Trim();
        string code = string.IsNullOrWhiteSpace(payload.Code)
            ? BuildSlug(title)
            : payload.Code.Trim().ToLowerInvariant();

        var validQuestions = new List<JlptQuestionJsonDto>();
        for (int i = 0; i < payload.Questions.Count; i++)
        {
            var q = payload.Questions[i];
            int qNum = q.Number > 0 ? q.Number : i + 1;
            if (string.IsNullOrWhiteSpace(q.Sentence))
            {
                result.Errors.Add($"Câu {qNum}: thiếu nội dung câu hỏi (`sentence`).");
                continue;
            }
            if (q.Options is null || q.Options.Count < 4 || q.Options.Take(4).Any(string.IsNullOrWhiteSpace))
            {
                result.Errors.Add($"Câu {qNum}: cần đủ 4 đáp án hợp lệ (`options`).");
                continue;
            }
            if (q.CorrectOption < 1 || q.CorrectOption > 4)
            {
                result.Errors.Add($"Câu {qNum}: `correct_option` phải nằm trong khoảng 1..4.");
                continue;
            }

            q.Number = qNum;
            validQuestions.Add(q);
        }

        if (result.Errors.Count > 0 || validQuestions.Count == 0)
        {
            result.Success = false;
            result.Message = result.Errors.FirstOrDefault() ?? "Không có câu hỏi hợp lệ để nhập.";
            return result;
        }

        var state = _state ?? await EnsureLoadedAsync();

        try
        {
            var examSet = state.ExamSets.FirstOrDefault(s => s.Code == code);
            string? tipsJson = payload.StudyTips is not null
                ? JsonSerializer.Serialize(payload.StudyTips, WriteJsonOptions)
                : null;

            if (examSet is null)
            {
                int nextOrder = state.ExamSets.Count > 0 ? state.ExamSets.Max(s => s.DisplayOrder) + 1 : 0;
                examSet = new JlptExamSet
                {
                    Id = state.NextSetId++,
                    Code = code,
                    Title = title,
                    Subtitle = string.IsNullOrWhiteSpace(payload.Subtitle) ? null : payload.Subtitle.Trim(),
                    Level = string.IsNullOrWhiteSpace(payload.Level) ? "N4" : payload.Level.Trim().ToUpperInvariant(),
                    Category = string.IsNullOrWhiteSpace(payload.Category) ? "Kanji" : payload.Category.Trim(),
                    SourceName = string.IsNullOrWhiteSpace(payload.Source) ? null : payload.Source.Trim(),
                    StudyTipsJson = tipsJson,
                    DisplayOrder = nextOrder,
                    CreatedAt = DateTime.UtcNow
                };
                state.ExamSets.Add(examSet);
            }
            else
            {
                examSet.Title = title;
                examSet.Subtitle = string.IsNullOrWhiteSpace(payload.Subtitle) ? examSet.Subtitle : payload.Subtitle.Trim();
                examSet.Level = string.IsNullOrWhiteSpace(payload.Level) ? examSet.Level : payload.Level.Trim().ToUpperInvariant();
                examSet.Category = string.IsNullOrWhiteSpace(payload.Category) ? examSet.Category : payload.Category.Trim();
                examSet.SourceName = string.IsNullOrWhiteSpace(payload.Source) ? examSet.SourceName : payload.Source.Trim();
                if (!string.IsNullOrWhiteSpace(tipsJson))
                {
                    examSet.StudyTipsJson = tipsJson;
                }
                examSet.UpdatedAt = DateTime.UtcNow;
            }

            var existingByNum = state.Questions
                .Where(q => q.JlptExamSetId == examSet.Id)
                .ToDictionary(q => q.QuestionNumber);

            foreach (var dto in validQuestions)
            {
                int partNum = dto.Part > 0 ? dto.Part : 1;
                int mondai = dto.Mondai > 0 ? dto.Mondai : 1;
                string partTitle = string.IsNullOrWhiteSpace(dto.PartTitle) ? $"Phần {partNum}" : dto.PartTitle.Trim();
                string mondaiLabel = string.IsNullOrWhiteSpace(dto.MondaiLabel)
                    ? mondai switch
                    {
                        1 => "Mondai 1: Cách đọc Kanji",
                        2 => "Mondai 2: Chọn chữ Hán",
                        3 => "Mondai 3: Điền từ theo ngữ cảnh",
                        4 => "Mondai 4: Tìm câu đồng nghĩa",
                        5 => "Mondai 5: Cách dùng từ",
                        _ => $"Mondai {mondai}"
                    }
                    : dto.MondaiLabel.Trim();
                string target = string.IsNullOrWhiteSpace(dto.Target) ? (dto.Kanji?.Trim() ?? string.Empty) : dto.Target.Trim();
                string? optionsKanjiJson = SerializeOptionList(dto.OptionsKanji);
                string? optionsMeaningViJson = SerializeOptionList(dto.OptionsMeaningVi);

                if (existingByNum.TryGetValue(dto.Number, out var existing))
                {
                    existing.PartNumber = partNum;
                    existing.PartTitle = partTitle;
                    existing.MondaiType = mondai;
                    existing.MondaiLabel = mondaiLabel;
                    existing.Sentence = dto.Sentence.Trim();
                    existing.SentenceFurigana = string.IsNullOrWhiteSpace(dto.SentenceFurigana) ? null : dto.SentenceFurigana.Trim();
                    existing.SentenceTranslationVi = string.IsNullOrWhiteSpace(dto.SentenceTranslationVi) ? null : dto.SentenceTranslationVi.Trim();
                    existing.TargetText = target;
                    existing.Option1 = dto.Options[0].Trim();
                    existing.Option2 = dto.Options[1].Trim();
                    existing.Option3 = dto.Options[2].Trim();
                    existing.Option4 = dto.Options[3].Trim();
                    existing.OptionsKanjiJson = optionsKanjiJson;
                    existing.OptionsMeaningViJson = optionsMeaningViJson;
                    existing.CorrectOption = dto.CorrectOption;
                    existing.KanjiWord = dto.Kanji?.Trim() ?? string.Empty;
                    existing.Reading = dto.Reading?.Trim() ?? string.Empty;
                    existing.HanViet = dto.HanViet?.Trim() ?? string.Empty;
                    existing.MeaningVi = dto.MeaningVi?.Trim() ?? string.Empty;
                    existing.Explanation = dto.Explanation?.Trim() ?? string.Empty;
                    result.QuestionsUpdated++;
                }
                else
                {
                    var entity = new JlptQuestion
                    {
                        Id = state.NextQuestionId++,
                        JlptExamSetId = examSet.Id,
                        QuestionNumber = dto.Number,
                        PartNumber = partNum,
                        PartTitle = partTitle,
                        MondaiType = mondai,
                        MondaiLabel = mondaiLabel,
                        Sentence = dto.Sentence.Trim(),
                        SentenceFurigana = string.IsNullOrWhiteSpace(dto.SentenceFurigana) ? null : dto.SentenceFurigana.Trim(),
                        SentenceTranslationVi = string.IsNullOrWhiteSpace(dto.SentenceTranslationVi) ? null : dto.SentenceTranslationVi.Trim(),
                        TargetText = target,
                        Option1 = dto.Options[0].Trim(),
                        Option2 = dto.Options[1].Trim(),
                        Option3 = dto.Options[2].Trim(),
                        Option4 = dto.Options[3].Trim(),
                        OptionsKanjiJson = optionsKanjiJson,
                        OptionsMeaningViJson = optionsMeaningViJson,
                        CorrectOption = dto.CorrectOption,
                        KanjiWord = dto.Kanji?.Trim() ?? string.Empty,
                        Reading = dto.Reading?.Trim() ?? string.Empty,
                        HanViet = dto.HanViet?.Trim() ?? string.Empty,
                        MeaningVi = dto.MeaningVi?.Trim() ?? string.Empty,
                        Explanation = dto.Explanation?.Trim() ?? string.Empty
                    };
                    state.Questions.Add(entity);
                    existingByNum[dto.Number] = entity;
                    result.QuestionsAdded++;
                }
            }

            await SaveStateAsync();

            result.Success = true;
            result.ExamSetId = examSet.Id;
            result.SetTitle = examSet.Title;
            result.Message = $"Nhập thành công bộ đề \"{examSet.Title}\": +{result.QuestionsAdded} câu mới"
                + (result.QuestionsUpdated > 0 ? $", cập nhật {result.QuestionsUpdated} câu." : ".");
            return result;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "JLPT JSON import failed.");
            result.Success = false;
            result.Errors.Add($"Lỗi lưu dữ liệu: {ex.Message}");
            result.Message = result.Errors[0];
            return result;
        }
    }

    /// <inheritdoc />
    public async Task<(string FileName, string JsonContent)> ExportExamSetJsonAsync(int examSetId)
    {
        var state = await EnsureLoadedAsync();
        var set = state.ExamSets.FirstOrDefault(s => s.Id == examSetId);
        if (set is null)
        {
            return ("jlpt_empty.json", "{}");
        }

        var ordered = state.Questions
            .Where(q => q.JlptExamSetId == set.Id)
            .OrderBy(q => q.QuestionNumber)
            .ToList();

        var parts = ordered
            .GroupBy(q => q.PartNumber)
            .OrderBy(g => g.Key)
            .Select(g => new JlptPartJsonDto
            {
                Part = g.Key,
                Title = g.Select(x => x.PartTitle).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? $"Phần {g.Key}",
                QuestionStart = g.Min(x => x.QuestionNumber),
                QuestionEnd = g.Max(x => x.QuestionNumber),
                TotalQuestions = g.Count(),
                Mondai1Count = g.Count(x => x.MondaiType == 1),
                Mondai2Count = g.Count(x => x.MondaiType == 2),
                Mondai3Count = g.Count(x => x.MondaiType == 3),
                Mondai4Count = g.Count(x => x.MondaiType == 4),
                Mondai5Count = g.Count(x => x.MondaiType == 5)
            })
            .ToList();

        var dto = new JlptExamSetJsonDto
        {
            Code = set.Code,
            Title = set.Title,
            Subtitle = set.Subtitle,
            Level = set.Level,
            Category = set.Category,
            Source = set.SourceName,
            TotalQuestions = ordered.Count,
            StudyTips = DeserializeStudyTips(set.StudyTipsJson),
            Parts = parts,
            Questions = ordered.Select(q => new JlptQuestionJsonDto
            {
                Number = q.QuestionNumber,
                Part = q.PartNumber,
                PartTitle = q.PartTitle,
                Mondai = q.MondaiType,
                MondaiLabel = q.MondaiLabel,
                Sentence = q.Sentence,
                SentenceFurigana = q.SentenceFurigana,
                SentenceTranslationVi = q.SentenceTranslationVi,
                Target = q.TargetText,
                Options = [q.Option1, q.Option2, q.Option3, q.Option4],
                OptionsKanji = DeserializeOptionList(q.OptionsKanjiJson),
                OptionsMeaningVi = DeserializeOptionList(q.OptionsMeaningViJson),
                CorrectOption = q.CorrectOption,
                Kanji = q.KanjiWord,
                Reading = q.Reading,
                HanViet = q.HanViet,
                MeaningVi = q.MeaningVi,
                Explanation = q.Explanation
            }).ToList()
        };

        string safeCode = string.IsNullOrWhiteSpace(set.Code) ? "jlpt_bank" : set.Code.Replace('-', '_');
        string json = JsonSerializer.Serialize(dto, WriteJsonOptions);
        return ($"{safeCode}.json", json);
    }

    #endregion

    #region Private Helpers

    private static void ApplyAnswerUpdate(JlptQuestion q, bool isCorrect, DateTime timestampUtc)
    {
        q.AttemptCount += 1;
        if (isCorrect) q.CorrectCount += 1;
        else q.WrongCount += 1;
        q.LastAnswerCorrect = isCorrect;
        q.LastAnsweredAt = timestampUtc;
    }

    private static JlptQuestionItemDto MapToDto(JlptQuestion q)
    {
        var optionsKanji = DeserializeOptionList(q.OptionsKanjiJson);
        var optionsMeaningVi = DeserializeOptionList(q.OptionsMeaningViJson);
        string kanjiOptionsSearch = optionsKanji is { Count: > 0 } ? string.Join(' ', optionsKanji) : string.Empty;
        string meaningOptionsSearch = optionsMeaningVi is { Count: > 0 } ? string.Join(' ', optionsMeaningVi) : string.Empty;
        string rawIndex = $"{q.QuestionNumber} {q.Sentence} {q.SentenceTranslationVi} {q.TargetText} {q.KanjiWord} {q.Reading} {q.HanViet} {q.MeaningVi} {q.Explanation} {q.Option1} {q.Option2} {q.Option3} {q.Option4} {kanjiOptionsSearch} {meaningOptionsSearch}"
            .ToLowerInvariant();
        string asciiIndex = KanjiService.RemoveVietnameseDiacritics(rawIndex);

        return new JlptQuestionItemDto
        {
            Id = q.Id,
            JlptExamSetId = q.JlptExamSetId,
            QuestionNumber = q.QuestionNumber,
            PartNumber = q.PartNumber,
            PartTitle = q.PartTitle,
            MondaiType = q.MondaiType,
            MondaiLabel = q.MondaiLabel,
            Sentence = q.Sentence,
            SentenceFurigana = q.SentenceFurigana,
            SentenceTranslationVi = q.SentenceTranslationVi,
            TargetText = q.TargetText,
            Options = [q.Option1, q.Option2, q.Option3, q.Option4],
            OptionsKanji = optionsKanji,
            OptionsMeaningVi = optionsMeaningVi,
            CorrectOption = q.CorrectOption,
            KanjiWord = q.KanjiWord,
            Reading = q.Reading,
            HanViet = q.HanViet,
            MeaningVi = q.MeaningVi,
            Explanation = q.Explanation,
            AttemptCount = q.AttemptCount,
            CorrectCount = q.CorrectCount,
            WrongCount = q.WrongCount,
            LastAnswerCorrect = q.LastAnswerCorrect,
            IsBookmarked = q.IsBookmarked,
            SearchIndex = $"{rawIndex} {asciiIndex}"
        };
    }

    private static string? SerializeOptionList(List<string>? items)
    {
        if (items is null || items.Count < 4) return null;
        var trimmed = items.Take(4).Select(s => s?.Trim() ?? string.Empty).ToList();
        return JsonSerializer.Serialize(trimmed, CompactJsonOptions);
    }

    private static List<string>? DeserializeOptionList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json, ReadJsonOptions);
            return list is { Count: >= 4 } ? list.Take(4).ToList() : null;
        }
        catch { return null; }
    }

    private static JlptStudyTipsJsonDto? DeserializeStudyTips(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<JlptStudyTipsJsonDto>(json, ReadJsonOptions);
        }
        catch { return null; }
    }

    private static void ShuffleList<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static string BuildSlug(string title)
    {
        string ascii = KanjiService.RemoveVietnameseDiacritics(title.ToLowerInvariant());
        var sb = new StringBuilder();
        bool prevDash = false;
        foreach (char c in ascii)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
                prevDash = false;
            }
            else if (!prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }
        }
        string slug = sb.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? $"jlpt-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}" : slug;
    }

    #endregion
}

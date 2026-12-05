using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LearnNN_WebBlazor.Data;
using LearnNN_WebBlazor.Data.Entities;
using LearnNN_WebBlazor.Models.Jlpt;
using Microsoft.EntityFrameworkCore;

namespace LearnNN_WebBlazor.Services;

/// <summary>
/// Implements JLPT exam bank seeding, filtered practice/exam generation, progress persistence, and JSON import/export via EF Core SQLite.
/// <para>VN: Triển khai khởi tạo bộ đề JLPT, sinh phiên luyện tập/thi thử, lưu tiến độ và nhập/xuất JSON thông qua EF Core SQLite.</para>
/// </summary>
public class JlptService(
    IDbContextFactory<AppDbContext> dbFactory,
    ILogger<JlptService> logger) : IJlptService
{
    #region Constants & JSON Options

    public const string DefaultN4KanjiSetCode = "jlpt-n4-kanji-200";
    public const string DefaultN4Mondai3SetCode = "jlpt-n4-mondai3-200";
    public const string DefaultN4Mondai4SetCode = "jlpt-n4-mondai4-150";
    public const string DefaultN4Mondai5SetCode = "jlpt-n4-mondai5-150";

    private const string DefaultN4SeedFileName = "jlpt_n4_kanji_200.json";
    private const string DefaultN4Mondai3SeedFileName = "jlpt_n4_mondai3_200.json";
    private const string DefaultN4Mondai4SeedFileName = "jlpt_n4_mondai4_150.json";
    private const string DefaultN4Mondai5SeedFileName = "jlpt_n4_mondai5_150.json";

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

    #endregion

    #region Seeding & Exam Bank Queries

    /// <inheritdoc />
    public async Task SeedDefaultJlptIfEmptyAsync()
    {
        // A. Seed bundled 200-question JLPT N4 Kanji (Mondai 1 + 2) bank
        await SeedBundledExamSetAsync(
            setCode: DefaultN4KanjiSetCode,
            seedFileName: DefaultN4SeedFileName,
            expectedCount: 200,
            requireOptionsKanji: false);

        // B. Seed bundled 200-question JLPT N4 Vocabulary (Mondai 3) bank
        await SeedBundledExamSetAsync(
            setCode: DefaultN4Mondai3SetCode,
            seedFileName: DefaultN4Mondai3SeedFileName,
            expectedCount: 200,
            requireOptionsKanji: true);

        // C. Seed bundled 150-question JLPT N4 Paraphrase (Mondai 4) bank
        await SeedBundledExamSetAsync(
            setCode: DefaultN4Mondai4SetCode,
            seedFileName: DefaultN4Mondai4SeedFileName,
            expectedCount: 150,
            requireOptionsKanji: false);

        // D. Seed bundled 150-question JLPT N4 Word Usage (Mondai 5) bank
        await SeedBundledExamSetAsync(
            setCode: DefaultN4Mondai5SetCode,
            seedFileName: DefaultN4Mondai5SeedFileName,
            expectedCount: 150,
            requireOptionsKanji: false);
    }

    private async Task SeedBundledExamSetAsync(
        string setCode,
        string seedFileName,
        int expectedCount,
        bool requireOptionsKanji)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var existingSet = await db.JlptExamSets
            .AsNoTracking()
            .Where(s => s.Code == setCode)
            .Select(s => new
            {
                s.Id,
                Count = s.Questions.Count,
                MissingEnrichment = s.Questions.Any(q =>
                    q.SentenceFurigana == null || q.SentenceFurigana == "" ||
                    q.SentenceTranslationVi == null || q.SentenceTranslationVi == "" ||
                    q.SentenceTranslationVi.StartsWith("Tương đương:") ||
                    (requireOptionsKanji && (q.OptionsKanjiJson == null || q.OptionsKanjiJson == "")))
            })
            .FirstOrDefaultAsync();

        if (existingSet is not null && existingSet.Count >= expectedCount && !existingSet.MissingEnrichment)
        {
            return;
        }

        string? seedPath = ResolveSeedFilePath(seedFileName);
        if (string.IsNullOrWhiteSpace(seedPath))
        {
            logger.LogWarning("Bundled {SeedFile} seed file was not found; skipping JLPT seed for {SetCode}.", seedFileName, setCode);
            return;
        }

        try
        {
            string rawJson = await File.ReadAllTextAsync(seedPath, Encoding.UTF8);
            var result = await ImportExamSetJsonAsync(rawJson);
            if (result.Success)
            {
                logger.LogInformation("Seeded JLPT dataset {SetCode}: {Added} added, {Updated} updated.",
                    setCode, result.QuestionsAdded, result.QuestionsUpdated);
            }
            else
            {
                logger.LogWarning("Failed to seed JLPT dataset {SetCode}: {Errors}", setCode, string.Join("; ", result.Errors));
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error while seeding JLPT dataset {SetCode} from {SeedPath}.", setCode, seedPath);
        }
    }

    /// <inheritdoc />
    public async Task<List<JlptExamSetSummaryDto>> GetExamSetsWithStatsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var sets = await db.JlptExamSets
            .AsNoTracking()
            .OrderBy(s => s.DisplayOrder)
            .ThenBy(s => s.Id)
            .ToListAsync();

        var allQuestions = await db.JlptQuestions
            .AsNoTracking()
            .Select(q => new
            {
                q.JlptExamSetId,
                q.QuestionNumber,
                q.PartNumber,
                q.PartTitle,
                q.MondaiType,
                q.AttemptCount,
                q.LastAnswerCorrect,
                q.IsBookmarked
            })
            .ToListAsync();

        var questionsBySet = allQuestions.GroupBy(q => q.JlptExamSetId).ToDictionary(g => g.Key, g => g.ToList());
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
        await using var db = await dbFactory.CreateDbContextAsync();

        var query = db.JlptQuestions
            .AsNoTracking()
            .Where(q => q.JlptExamSetId == options.ExamSetId);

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

        var entities = await query
            .OrderBy(q => q.QuestionNumber)
            .ToListAsync();

        var dtos = entities.Select(MapToDto).ToList();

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
        await using var db = await dbFactory.CreateDbContextAsync();

        var entities = await db.JlptQuestions
            .AsNoTracking()
            .Where(q => q.JlptExamSetId == examSetId)
            .OrderBy(q => q.QuestionNumber)
            .ToListAsync();

        return entities.Select(MapToDto).ToList();
    }

    #endregion

    #region Progress, Bookmarks & Session History

    /// <inheritdoc />
    public async Task RecordAnswerAsync(int questionId, bool isCorrect)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var question = await db.JlptQuestions.FindAsync(questionId);
        if (question is null)
        {
            return;
        }

        ApplyAnswerUpdate(question, isCorrect, DateTime.UtcNow);
        await db.SaveChangesAsync();
    }

    /// <inheritdoc />
    public async Task RecordBatchAnswersAsync(IEnumerable<(int QuestionId, bool IsCorrect)> results)
    {
        var items = results.ToList();
        if (items.Count == 0)
        {
            return;
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        try
        {
            var ids = items.Select(x => x.QuestionId).Distinct().ToList();
            var entities = await db.JlptQuestions
                .Where(q => ids.Contains(q.Id))
                .ToDictionaryAsync(q => q.Id);

            DateTime now = DateTime.UtcNow;
            foreach (var (questionId, isCorrect) in items)
            {
                if (entities.TryGetValue(questionId, out var q))
                {
                    ApplyAnswerUpdate(q, isCorrect, now);
                }
            }

            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<bool> ToggleBookmarkAsync(int questionId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var question = await db.JlptQuestions.FindAsync(questionId);
        if (question is null)
        {
            return false;
        }

        question.IsBookmarked = !question.IsBookmarked;
        await db.SaveChangesAsync();
        return question.IsBookmarked;
    }

    /// <inheritdoc />
    public async Task SavePracticeSessionAsync(JlptPracticeSession session)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        session.CompletedAt = DateTime.UtcNow;
        db.JlptPracticeSessions.Add(session);
        await db.SaveChangesAsync();
    }

    /// <inheritdoc />
    public async Task<List<JlptPracticeSession>> GetRecentSessionsAsync(int examSetId, int take = 8)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        return await db.JlptPracticeSessions
            .AsNoTracking()
            .Where(s => s.JlptExamSetId == examSetId)
            .OrderByDescending(s => s.CompletedAt)
            .ThenByDescending(s => s.Id)
            .Take(take)
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> ResetSetProgressAsync(int examSetId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var questions = await db.JlptQuestions.Where(q => q.JlptExamSetId == examSetId).ToListAsync();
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

        await db.SaveChangesAsync();
        return (true, $"Đã đặt lại tiến độ của {questions.Count} câu hỏi về trạng thái Chưa làm.");
    }

    #endregion

    #region JSON Import & Export

    /// <inheritdoc />
    public async Task<JlptImportResultDto> ImportExamSetJsonAsync(string rawJson)
    {
        var result = new JlptImportResultDto();

        // A. Parse and validate JSON payload
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            result.Errors.Add("Nội dung JSON không được để trống.");
            result.Message = result.Errors[0];
            return result;
        }

        JlptExamSetJsonDto? payload;
        try
        {
            payload = JsonSerializer.Deserialize<JlptExamSetJsonDto>(rawJson, ReadJsonOptions);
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

        // Validate every question before starting DB transaction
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

        // B. Upsert exam set and questions atomically in SQLite
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        try
        {
            var examSet = await db.JlptExamSets
                .Include(s => s.Questions)
                .FirstOrDefaultAsync(s => s.Code == code);

            string? tipsJson = payload.StudyTips is not null
                ? JsonSerializer.Serialize(payload.StudyTips, WriteJsonOptions)
                : null;

            if (examSet is null)
            {
                int nextOrder = (await db.JlptExamSets.MaxAsync(s => (int?)s.DisplayOrder) ?? -1) + 1;
                examSet = new JlptExamSet
                {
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
                db.JlptExamSets.Add(examSet);
                await db.SaveChangesAsync();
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

            var existingByNum = examSet.Questions.ToDictionary(q => q.QuestionNumber);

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
                string? optionsKanjiJson = SerializeOptionsKanji(dto.OptionsKanji);

                if (existingByNum.TryGetValue(dto.Number, out var existing))
                {
                    // Update content metadata while strictly preserving learner progress & bookmark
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
                        CorrectOption = dto.CorrectOption,
                        KanjiWord = dto.Kanji?.Trim() ?? string.Empty,
                        Reading = dto.Reading?.Trim() ?? string.Empty,
                        HanViet = dto.HanViet?.Trim() ?? string.Empty,
                        MeaningVi = dto.MeaningVi?.Trim() ?? string.Empty,
                        Explanation = dto.Explanation?.Trim() ?? string.Empty
                    };
                    db.JlptQuestions.Add(entity);
                    existingByNum[dto.Number] = entity;
                    result.QuestionsAdded++;
                }
            }

            await db.SaveChangesAsync();
            await tx.CommitAsync();

            result.Success = true;
            result.ExamSetId = examSet.Id;
            result.SetTitle = examSet.Title;
            result.Message = $"Nhập thành công bộ đề \"{examSet.Title}\": +{result.QuestionsAdded} câu mới"
                + (result.QuestionsUpdated > 0 ? $", cập nhật {result.QuestionsUpdated} câu." : ".");
            return result;
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            logger.LogError(ex, "JLPT JSON import failed and was rolled back.");
            result.Success = false;
            result.Errors.Add($"Lỗi lưu dữ liệu: {ex.Message}");
            result.Message = result.Errors[0];
            return result;
        }
    }

    /// <inheritdoc />
    public async Task<(string FileName, string JsonContent)> ExportExamSetJsonAsync(int examSetId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var set = await db.JlptExamSets
            .AsNoTracking()
            .Include(s => s.Questions)
            .FirstOrDefaultAsync(s => s.Id == examSetId);

        if (set is null)
        {
            return ("jlpt_empty.json", "{}");
        }

        var ordered = set.Questions.OrderBy(q => q.QuestionNumber).ToList();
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
                OptionsKanji = DeserializeOptionsKanji(q.OptionsKanjiJson),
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
        if (isCorrect)
        {
            q.CorrectCount += 1;
        }
        else
        {
            q.WrongCount += 1;
        }
        q.LastAnswerCorrect = isCorrect;
        q.LastAnsweredAt = timestampUtc;
    }

    private static JlptQuestionItemDto MapToDto(JlptQuestion q)
    {
        var optionsKanji = DeserializeOptionsKanji(q.OptionsKanjiJson);
        string kanjiOptionsSearch = optionsKanji is { Count: > 0 } ? string.Join(' ', optionsKanji) : string.Empty;
        string rawIndex = $"{q.QuestionNumber} {q.Sentence} {q.SentenceTranslationVi} {q.TargetText} {q.KanjiWord} {q.Reading} {q.HanViet} {q.MeaningVi} {q.Explanation} {q.Option1} {q.Option2} {q.Option3} {q.Option4} {kanjiOptionsSearch}"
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

    private static string? SerializeOptionsKanji(List<string>? optionsKanji)
    {
        if (optionsKanji is null || optionsKanji.Count < 4)
        {
            return null;
        }

        var trimmed = optionsKanji.Take(4).Select(s => s?.Trim() ?? string.Empty).ToList();
        return JsonSerializer.Serialize(trimmed, CompactJsonOptions);
    }

    private static List<string>? DeserializeOptionsKanji(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json, ReadJsonOptions);
            return list is { Count: >= 4 } ? list.Take(4).ToList() : null;
        }
        catch
        {
            return null;
        }
    }

    private static JlptStudyTipsJsonDto? DeserializeStudyTips(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<JlptStudyTipsJsonDto>(json, ReadJsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveSeedFilePath(string fileName)
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "Data", "Seed", fileName),
            Path.Combine(Directory.GetCurrentDirectory(), "Data", "Seed", fileName),
            Path.Combine(Directory.GetCurrentDirectory(), "Source", "Data", "Seed", fileName)
        ];

        return candidates.FirstOrDefault(File.Exists);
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

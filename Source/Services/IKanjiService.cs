using LearnNN_WebBlazor.Data.Entities;
using LearnNN_WebBlazor.Models.Kanji;

namespace LearnNN_WebBlazor.Services;

/// <summary>
/// Contract for all Kanji learning, group management, progress tracking, study generation, and JSON import/export operations.
/// <para>VN: Giao diện dịch vụ quản lý toàn bộ nghiệp vụ học Kanji, nhóm chữ, tiến độ, ôn tập và nhập/xuất JSON.</para>
/// </summary>
public interface IKanjiService
{
    #region Initialization & Seeding

    /// <summary>
    /// Seeds the default JLPT N4 Kanji group from kanji_n4.json if no Kanji groups exist yet.
    /// </summary>
    Task SeedDefaultN4IfEmptyAsync();

    #endregion

    #region Group Operations

    /// <summary>
    /// Returns all Kanji groups with aggregate counts (total Kanji, learned count, vocabulary count, total writes).
    /// </summary>
    Task<List<KanjiGroupStatsDto>> GetGroupsWithStatsAsync();

    /// <summary>
    /// Creates a new Kanji group after verifying name uniqueness.
    /// </summary>
    Task<(bool Success, string Message, KanjiGroup? Group)> CreateGroupAsync(KanjiGroupFormModel model);

    /// <summary>
    /// Updates an existing Kanji group's name and description.
    /// </summary>
    Task<(bool Success, string Message)> UpdateGroupAsync(KanjiGroupFormModel model);

    /// <summary>
    /// Deletes a Kanji group and all of its Kanji items, readings, and vocabularies.
    /// </summary>
    Task<(bool Success, string Message)> DeleteGroupAsync(int groupId);

    /// <summary>
    /// Resets IsLearned progress back to false for all Kanji in a specific group.
    /// </summary>
    Task<(bool Success, string Message)> ResetGroupProgressAsync(int groupId);

    #endregion

    #region Kanji Query & Progress Operations

    /// <summary>
    /// Returns lightweight grid cell projections with precomputed search indexes for a group (or all groups when null).
    /// </summary>
    Task<List<KanjiGridCellDto>> GetGridCellsAsync(int? groupId);

    /// <summary>
    /// Loads full details (group, On/Kun readings, vocabularies) for a single Kanji item.
    /// </summary>
    Task<KanjiItem?> GetKanjiDetailAsync(int kanjiId);

    /// <summary>
    /// Returns the ordered sequence of Kanji cells in the same group for Prev/Next navigation.
    /// </summary>
    Task<List<KanjiGridCellDto>> GetGroupKanjiSequenceAsync(int groupId);

    /// <summary>
    /// Loads full Kanji items with readings and vocabularies filtered by group and progress state.
    /// </summary>
    Task<List<KanjiItem>> GetKanjiItemsWithDetailsAsync(
        int? groupId,
        KanjiProgressFilter filter = KanjiProgressFilter.All,
        bool shuffle = false);

    /// <summary>
    /// Toggles the binary learned state of a Kanji item and returns the new IsLearned state.
    /// </summary>
    Task<bool> ToggleLearnedAsync(int kanjiId);

    /// <summary>
    /// Explicitly sets the binary learned state of a Kanji item.
    /// </summary>
    Task SetLearnedAsync(int kanjiId, bool isLearned);

    /// <summary>
    /// Increments the recorded handwriting practice counter and optionally marks the Kanji as learned.
    /// </summary>
    Task<(int WriteCount, bool IsLearned)> RecordWritePracticeAsync(int kanjiId, bool markLearned = false);

    #endregion

    #region Kanji CRUD Operations

    /// <summary>
    /// Creates a new Kanji character with its readings and vocabularies inside the target group.
    /// </summary>
    Task<(bool Success, string Message, int? CreatedId)> CreateKanjiAsync(KanjiFormModel model);

    /// <summary>
    /// Updates an existing Kanji character and replaces its readings/vocabularies while keeping write history.
    /// </summary>
    Task<(bool Success, string Message)> UpdateKanjiAsync(KanjiFormModel model);

    /// <summary>
    /// Deletes a single Kanji item along with its readings and vocabularies.
    /// </summary>
    Task<(bool Success, string Message)> DeleteKanjiAsync(int kanjiId);

    #endregion

    #region Bulk JSON Import & Export

    /// <summary>
    /// Parses and validates a raw JSON string without mutating the database, returning a structured preview.
    /// </summary>
    Task<KanjiImportPreviewDto> PreviewJsonImportAsync(string rawJson, KanjiImportOptions options);

    /// <summary>
    /// Persists parsed JSON Kanji data into SQLite inside an atomic transaction.
    /// </summary>
    Task<KanjiImportResultDto> ExecuteJsonImportAsync(string rawJson, KanjiImportOptions options);

    /// <summary>
    /// Exports a single Kanji group back to the canonical kanji_n4.json array format.
    /// </summary>
    Task<(string FileName, string JsonContent)> ExportGroupToJsonAsync(int groupId);

    /// <summary>
    /// Exports all Kanji groups into a multi-group JSON bundle for full backup.
    /// </summary>
    Task<(string FileName, string JsonContent)> ExportAllGroupsToJsonAsync();

    #endregion

    #region Study & Quiz Generation

    /// <summary>
    /// Generates randomized 4-choice quiz questions from Kanji items and their compound vocabularies.
    /// </summary>
    Task<List<KanjiQuizQuestionDto>> GenerateQuizAsync(
        int? groupId,
        KanjiProgressFilter filter,
        KanjiQuizType quizType,
        int maxQuestions = 15);

    /// <summary>
    /// Divides a Kanji group into sequential lessons of fixed size (default 5 Kanji per lesson) preserving data order.
    /// </summary>
    Task<List<KanjiLessonSummaryDto>> GetLessonsForGroupAsync(int groupId, int lessonSize = 5);

    /// <summary>
    /// Builds an interleaved guided writing and recall step sequence for a specific sequential 5-Kanji lesson.
    /// </summary>
    Task<(List<KanjiItem> LessonItems, List<KanjiLessonStepDto> Steps)> BuildLessonSessionAsync(
        int groupId,
        int lessonNumber,
        KanjiLessonMode mode = KanjiLessonMode.Full,
        int lessonSize = 5);

    #endregion
}

using NihongoWeb.Data.Entities;
using NihongoWeb.Models.Jlpt;

namespace NihongoWeb.Services;

/// <summary>
/// Business contract for the standalone JLPT practice &amp; mock exam module.
/// <para>VN: Giao diện dịch vụ nghiệp vụ cho phân hệ luyện thi &amp; thi thử JLPT độc lập.</para>
/// </summary>
public interface IJlptService
{
    #region Seeding & Exam Bank Queries

    /// <summary>
    /// Seeds the bundled JLPT N4 exam banks (200-question Kanji Mondai 1+2 and 200-question Vocabulary Mondai 3) if missing or incomplete in SQLite.
    /// </summary>
    Task SeedDefaultJlptIfEmptyAsync();

    /// <summary>
    /// Retrieves all JLPT exam banks along with overall and per-part learner progress statistics.
    /// </summary>
    Task<List<JlptExamSetSummaryDto>> GetExamSetsWithStatsAsync();

    /// <summary>
    /// Retrieves a filtered list of questions ready for a practice or mock exam session.
    /// </summary>
    Task<List<JlptQuestionItemDto>> GetSessionQuestionsAsync(JlptSessionFilterOptions options);

    /// <summary>
    /// Retrieves all questions in a JLPT exam set ordered by question number for browsing and searching.
    /// </summary>
    Task<List<JlptQuestionItemDto>> GetAllQuestionsInSetAsync(int examSetId);

    /// <summary>
    /// Retrieves a single canonical (unshuffled) JLPT question by its identifier for editing.
    /// </summary>
    Task<JlptQuestionItemDto?> GetQuestionByIdAsync(int questionId);

    /// <summary>
    /// Updates an existing JLPT question's content, options, translations, and explanation while preserving learner progress.
    /// </summary>
    Task<(bool Success, string Message, JlptQuestionItemDto? UpdatedQuestion)> UpdateQuestionAsync(JlptQuestionEditModel model);

    #endregion

    #region Progress, Bookmarks & Session History

    /// <summary>
    /// Records a single answer outcome for a JLPT question in SQLite.
    /// </summary>
    Task RecordAnswerAsync(int questionId, bool isCorrect);

    /// <summary>
    /// Records multiple answer outcomes atomically inside one transaction (used when submitting a mock exam).
    /// </summary>
    Task RecordBatchAnswersAsync(IEnumerable<(int QuestionId, bool IsCorrect)> results);

    /// <summary>
    /// Toggles the starred bookmark state on a question and returns the updated state.
    /// </summary>
    Task<bool> ToggleBookmarkAsync(int questionId);

    /// <summary>
    /// Persists a completed JLPT practice or mock exam session record.
    /// </summary>
    Task SavePracticeSessionAsync(JlptPracticeSession session);

    /// <summary>
    /// Retrieves the most recent completed sessions for a given JLPT exam set.
    /// </summary>
    Task<List<JlptPracticeSession>> GetRecentSessionsAsync(int examSetId, int take = 8);

    /// <summary>
    /// Resets attempt counts and mastery status for all questions in an exam set.
    /// </summary>
    Task<(bool Success, string Message)> ResetSetProgressAsync(int examSetId);

    #endregion

    #region JSON Import & Export

    /// <summary>
    /// Imports or updates a JLPT exam bank from a JSON payload while preserving existing learner progress.
    /// </summary>
    Task<JlptImportResultDto> ImportExamSetJsonAsync(string rawJson);

    /// <summary>
    /// Exports an existing JLPT exam bank into formatted UTF-8 JSON.
    /// </summary>
    Task<(string FileName, string JsonContent)> ExportExamSetJsonAsync(int examSetId);

    #endregion
}

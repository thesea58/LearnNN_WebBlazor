namespace LearnNN_WebBlazor.Models.Jlpt;

/// <summary>
/// Practice mode options for JLPT training sessions.
/// <para>VN: Chế độ luyện thi JLPT (Luyện tập tức thì hoặc Thi thử bấm giờ).</para>
/// </summary>
public enum JlptSessionMode
{
    Practice = 0,
    MockExam = 1
}

/// <summary>
/// Filter criteria based on learner answer history for JLPT questions.
/// <para>VN: Bộ lọc câu hỏi JLPT theo trạng thái tiến độ của người học.</para>
/// </summary>
public enum JlptQuestionFilter
{
    All = 0,
    Unanswered = 1,
    WrongOnly = 2,
    BookmarkedOnly = 3,
    MasteredOnly = 4
}

/// <summary>
/// Filter criteria for JLPT Mondai sections (Mondai 1 through 5).
/// <para>VN: Bộ lọc dạng đề Mondai của bài thi JLPT (Mondai 1 đến 5).</para>
/// </summary>
public enum JlptMondaiFilter
{
    All = 0,
    Mondai1 = 1,
    Mondai2 = 2,
    Mondai3 = 3,
    Mondai4 = 4,
    Mondai5 = 5
}

/// <summary>
/// Aggregated statistics and part breakdown for a JLPT exam set displayed on the JLPT hub.
/// <para>VN: Thống kê tổng hợp và phân rã từng phần của một bộ đề JLPT hiển thị trên trang chủ Luyện JLPT.</para>
/// </summary>
public class JlptExamSetSummaryDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Subtitle { get; set; }
    public string Level { get; set; } = "N4";
    public string Category { get; set; } = "Kanji";
    public string? SourceName { get; set; }
    public JlptStudyTipsJsonDto? StudyTips { get; set; }

    public int TotalQuestions { get; set; }
    public int AttemptedCount { get; set; }
    public int MasteredCount { get; set; }
    public int WrongCount { get; set; }
    public int BookmarkedCount { get; set; }
    public int UnansweredCount => Math.Max(0, TotalQuestions - AttemptedCount);
    public double MasteredPercent => TotalQuestions > 0 ? Math.Round((double)MasteredCount * 100 / TotalQuestions, 1) : 0;

    public List<JlptPartSummaryDto> Parts { get; set; } = new();

    public bool HasMondai1 => Parts.Any(p => p.Mondai1Count > 0);
    public bool HasMondai2 => Parts.Any(p => p.Mondai2Count > 0);
    public bool HasMondai3 => Parts.Any(p => p.Mondai3Count > 0);
    public bool HasMondai4 => Parts.Any(p => p.Mondai4Count > 0);
    public bool HasMondai5 => Parts.Any(p => p.Mondai5Count > 0);
    public bool IsMondai3Only => HasMondai3 && !HasMondai1 && !HasMondai2 && !HasMondai4 && !HasMondai5;
    public bool IsMondai4Only => HasMondai4 && !HasMondai1 && !HasMondai2 && !HasMondai3 && !HasMondai5;
    public bool IsMondai5Only => HasMondai5 && !HasMondai1 && !HasMondai2 && !HasMondai3 && !HasMondai4;
    public bool IsSingleMondaiSet => IsMondai3Only || IsMondai4Only || IsMondai5Only;
}

/// <summary>
/// Per-part progress breakdown inside a JLPT exam set (e.g., Phần 1 Câu 01–50).
/// <para>VN: Thống kê tiến độ từng phần trong một bộ đề JLPT.</para>
/// </summary>
public class JlptPartSummaryDto
{
    public int PartNumber { get; set; }
    public string PartTitle { get; set; } = string.Empty;
    public int QuestionStart { get; set; }
    public int QuestionEnd { get; set; }
    public int TotalQuestions { get; set; }
    public int AttemptedCount { get; set; }
    public int MasteredCount { get; set; }
    public int WrongCount { get; set; }
    public int Mondai1Count { get; set; }
    public int Mondai2Count { get; set; }
    public int Mondai3Count { get; set; }
    public int Mondai4Count { get; set; }
    public int Mondai5Count { get; set; }
    public double MasteredPercent => TotalQuestions > 0 ? Math.Round((double)MasteredCount * 100 / TotalQuestions, 1) : 0;
}

/// <summary>
/// Query options used to assemble a filtered JLPT practice or mock exam question deck.
/// <para>VN: Tùy chọn lọc để tạo danh sách câu hỏi cho phiên luyện tập hoặc thi thử JLPT.</para>
/// </summary>
public class JlptSessionFilterOptions
{
    public int ExamSetId { get; set; }
    public int? PartNumber { get; set; }
    public JlptMondaiFilter MondaiFilter { get; set; } = JlptMondaiFilter.All;
    public JlptQuestionFilter QuestionFilter { get; set; } = JlptQuestionFilter.All;
    public int Limit { get; set; } = 20;
    public bool ShuffleQuestions { get; set; } = true;

    /// <summary>When true, randomizes the 4 answer choices per question and updates CorrectOption accordingly.</summary>
    public bool ShuffleOptions { get; set; } = true;
}

/// <summary>
/// Result summary returned after importing a JLPT JSON exam bank.
/// <para>VN: Kết quả trả về sau khi nhập bộ đề JLPT từ tệp hoặc chuỗi JSON.</para>
/// </summary>
public class JlptImportResultDto
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int? ExamSetId { get; set; }
    public string? SetTitle { get; set; }
    public int QuestionsAdded { get; set; }
    public int QuestionsUpdated { get; set; }
    public List<string> Errors { get; set; } = new();
}

/// <summary>
/// Lightweight DTO representing a single JLPT question item in the searchable reference bank or practice deck.
/// <para>VN: DTO biểu diễn một câu hỏi JLPT kèm lựa chọn và tiến độ cho trang luyện tập và kho tra cứu.</para>
/// </summary>
public class JlptQuestionItemDto
{
    public int Id { get; set; }
    public int JlptExamSetId { get; set; }
    public int QuestionNumber { get; set; }
    public int PartNumber { get; set; }
    public string PartTitle { get; set; } = string.Empty;
    public int MondaiType { get; set; }
    public string MondaiLabel { get; set; } = string.Empty;
    public string Sentence { get; set; } = string.Empty;
    public string? SentenceFurigana { get; set; }
    public string? SentenceTranslationVi { get; set; }
    public string TargetText { get; set; } = string.Empty;
    public List<string> Options { get; set; } = new();

    /// <summary>Optional 4 Kanji option forms revealed strictly during explanation/review (e.g., Mondai 3).</summary>
    public List<string>? OptionsKanji { get; set; }

    /// <summary>1-based correct option index (1..4) matching <see cref="Options"/>.</summary>
    public int CorrectOption { get; set; }

    public string KanjiWord { get; set; } = string.Empty;
    public string Reading { get; set; } = string.Empty;
    public string HanViet { get; set; } = string.Empty;
    public string MeaningVi { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;

    public int AttemptCount { get; set; }
    public int CorrectCount { get; set; }
    public int WrongCount { get; set; }
    public bool? LastAnswerCorrect { get; set; }
    public bool IsBookmarked { get; set; }

    /// <summary>Precomputed accent-folded search index for fast client-side filtering.</summary>
    public string SearchIndex { get; set; } = string.Empty;

    /// <summary>Returns the text of the correct option (1-based index).</summary>
    public string CorrectOptionText =>
        CorrectOption >= 1 && CorrectOption <= Options.Count ? Options[CorrectOption - 1] : string.Empty;

    /// <summary>
    /// Returns the Kanji form for the given 1-based option index only when it exists and differs from the displayed kana option.
    /// </summary>
    public string? GetDistinctOptionKanji(int oneBasedOption)
    {
        if (OptionsKanji is null || oneBasedOption < 1 || oneBasedOption > OptionsKanji.Count || oneBasedOption > Options.Count)
        {
            return null;
        }

        string kanjiForm = OptionsKanji[oneBasedOption - 1];
        string kanaForm = Options[oneBasedOption - 1];
        if (string.IsNullOrWhiteSpace(kanjiForm) || string.Equals(kanjiForm, kanaForm, StringComparison.Ordinal))
        {
            return null;
        }

        return kanjiForm;
    }

    /// <summary>
    /// Formats a 1-based option with its Kanji annotation in Japanese brackets when distinct (used strictly in post-answer explanations).
    /// </summary>
    public string FormatOptionWithKanji(int oneBasedOption)
    {
        if (oneBasedOption < 1 || oneBasedOption > Options.Count)
        {
            return string.Empty;
        }

        string baseText = Options[oneBasedOption - 1];
        string? kanjiForm = GetDistinctOptionKanji(oneBasedOption);
        return string.IsNullOrEmpty(kanjiForm) ? baseText : $"{baseText}（{kanjiForm}）";
    }

    /// <summary>
    /// Randomizes the order of <see cref="Options"/> (and keeps <see cref="OptionsKanji"/> aligned)
    /// while updating <see cref="CorrectOption"/> to the new 1-based position so learners cannot memorize answer slots.
    /// </summary>
    public void ShuffleAnswerOptions()
    {
        int count = Options.Count;
        if (count <= 1 || CorrectOption < 1 || CorrectOption > count)
        {
            return;
        }

        // A. Build a random Fisher-Yates permutation of option indices
        int[] perm = new int[count];
        for (int i = 0; i < count; i++)
        {
            perm[i] = i;
        }

        for (int i = count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (perm[i], perm[j]) = (perm[j], perm[i]);
        }

        // B. Apply the same permutation to Options and optional OptionsKanji, then remap CorrectOption
        var shuffledOptions = new List<string>(count);
        bool hasAlignedKanji = OptionsKanji is not null && OptionsKanji.Count == count;
        var shuffledKanji = hasAlignedKanji ? new List<string>(count) : null;
        int originalCorrectZeroBased = CorrectOption - 1;
        int newCorrectOneBased = CorrectOption;

        for (int newIdx = 0; newIdx < count; newIdx++)
        {
            int oldIdx = perm[newIdx];
            shuffledOptions.Add(Options[oldIdx]);
            if (shuffledKanji is not null)
            {
                shuffledKanji.Add(OptionsKanji![oldIdx]);
            }
            if (oldIdx == originalCorrectZeroBased)
            {
                newCorrectOneBased = newIdx + 1;
            }
        }

        Options = shuffledOptions;
        if (shuffledKanji is not null)
        {
            OptionsKanji = shuffledKanji;
        }
        CorrectOption = newCorrectOneBased;
    }
}

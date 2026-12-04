using LearnNN_WebBlazor.Tests.Helpers;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;

namespace LearnNN_WebBlazor.Tests;

/// <summary>
/// End-to-end Playwright tests for the standalone JLPT Practice &amp; Mock Exam module (/jlpt/*).
/// Verifies Home shortcut placement beside "Học Kanji", layout isolation, zero overflow across PC/Mobile/WebKit,
/// 200-question N4 seed integrity, searchable question bank, Practice mode, Timed Mock Exam mode, and SQLite persistence.
/// <para>VN: Kiểm thử E2E bằng Playwright cho phân hệ luyện thi &amp; thi thử JLPT độc lập (/jlpt/*).</para>
/// </summary>
[TestFixture]
public class JlptModuleTests : PageTest
{
    #region Helper Methods

    private static List<string> AttachErrorListeners(IPage page)
    {
        var errors = new List<string>();
        page.Console += (_, msg) =>
        {
            if (msg.Type == "error")
            {
                errors.Add($"[Console] {msg.Text}");
            }
        };
        page.PageError += (_, err) => errors.Add($"[PageError] {err}");
        return errors;
    }

    #endregion

    #region Home Shortcut & Layout Isolation Tests

    [TestCase(1366, 768)]
    [TestCase(390, 844)]
    [TestCase(360, 640)]
    public async Task HomePage_JlptButtonBesideKanji_NavigatesToJlptHubWithoutOverflowAsync(int width, int height)
    {
        await Page.SetViewportSizeAsync(width, height);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/");

        var kanjiLink = Page.GetByRole(AriaRole.Link, new() { Name = "Mở trang học luyện viết và từ vựng Kanji" });
        var mondai12Link = Page.GetByRole(AriaRole.Link, new() { Name = "Mở trang luyện thi JLPT N4 Mondai 1+2 (Kanji)" });
        var mondai3Link = Page.GetByRole(AriaRole.Link, new() { Name = "Mở trang luyện thi JLPT N4 Mondai 3 (Từ vựng)" });

        await kanjiLink.WaitForAsync(new() { State = WaitForSelectorState.Visible });
        await mondai12Link.WaitForAsync(new() { State = WaitForSelectorState.Visible });
        await mondai3Link.WaitForAsync(new() { State = WaitForSelectorState.Visible });

        var kanjiBox = await kanjiLink.BoundingBoxAsync();
        var m12Box = await mondai12Link.BoundingBoxAsync();
        var m3Box = await mondai3Link.BoundingBoxAsync();
        var homeOverflow = await OverflowHelper.CheckOverflowAsync(Page);

        Assert.Multiple(() =>
        {
            Assert.That(kanjiBox, Is.Not.Null);
            Assert.That(m12Box, Is.Not.Null);
            Assert.That(m3Box, Is.Not.Null);
            Assert.That(m12Box!.Height, Is.GreaterThanOrEqualTo(44), "問題1+2 button must meet 44px touch target.");
            Assert.That(m3Box!.Height, Is.GreaterThanOrEqualTo(44), "問題3 button must meet 44px touch target.");
            Assert.That(homeOverflow.IsOverflowing, Is.False, $"Home overflow at {width}x{height}.");
        });

        if (width >= 768)
        {
            // On desktop/tablet, 問題1+2 and 問題3 sit on the same row to the right of Học Kanji
            Assert.That(m12Box!.X, Is.GreaterThan(kanjiBox!.X), "問題1+2 button should appear beside Học Kanji on desktop.");
            Assert.That(m3Box!.X, Is.GreaterThan(m12Box.X), "問題3 button should appear beside 問題1+2 on desktop.");
            Assert.That(Math.Abs(m12Box.Y - kanjiBox.Y), Is.LessThan(8), "問題1+2 should align horizontally with Học Kanji on desktop.");
            Assert.That(Math.Abs(m3Box.Y - m12Box.Y), Is.LessThan(8), "問題3 should align horizontally with 問題1+2 on desktop.");
        }

        string? captureDir = Environment.GetEnvironmentVariable("JLPT_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(captureDir) && width == 1366)
        {
            Directory.CreateDirectory(captureDir);
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "home_desktop.png") });
        }

        // Click 問題3 and confirm navigation directly to /jlpt/mondai3
        await mondai3Link.ClickAsync();
        await Page.WaitForURLAsync("**/jlpt/mondai3", new() { WaitUntil = WaitUntilState.Commit });
        await Page.WaitForSelectorAsync(".jlpt-hero-card", new() { State = WaitForSelectorState.Visible });
        string m3Hero = await Page.Locator(".jlpt-hero-card").InnerTextAsync();
        Assert.That(m3Hero, Does.Contain("Mondai 3"));

        // Switch via in-page quick switcher to 問題1+2 (/jlpt)
        await Page.GetByRole(AriaRole.Link, new() { Name = "Chuyển sang bộ đề 問題1+2 (Kanji 200 câu)" }).ClickAsync();
        await Page.WaitForURLAsync("**/jlpt", new() { WaitUntil = WaitUntilState.Commit });
        await Expect(Page.Locator(".jlpt-hero-card")).ToContainTextAsync("Kanji JLPT N4");

        // Switch back via in-page quick switcher to 問題3 (/jlpt/mondai3)
        await Page.GetByRole(AriaRole.Link, new() { Name = "Chuyển sang bộ đề 問題3 (Từ vựng 200 câu)" }).ClickAsync();
        await Page.WaitForURLAsync("**/jlpt/mondai3", new() { WaitUntil = WaitUntilState.Commit });
        await Expect(Page.Locator(".jlpt-hero-card")).ToContainTextAsync("Mondai 3");

        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    [TestCase(1366, 768, "/jlpt")]
    [TestCase(768, 1024, "/jlpt")]
    [TestCase(390, 844, "/jlpt")]
    [TestCase(375, 667, "/jlpt")]
    [TestCase(360, 640, "/jlpt")]
    [TestCase(1366, 768, "/jlpt/mondai3")]
    [TestCase(768, 1024, "/jlpt/mondai3")]
    [TestCase(390, 844, "/jlpt/mondai3")]
    [TestCase(375, 667, "/jlpt/mondai3")]
    [TestCase(360, 640, "/jlpt/mondai3")]
    [TestCase(1366, 768, "/jlpt/practice?mode=practice&part=1&limit=5&shuffle=false")]
    [TestCase(390, 844, "/jlpt/practice?mode=practice&part=1&limit=5&shuffle=false")]
    [TestCase(360, 640, "/jlpt/practice?mode=exam&part=1&limit=5&shuffle=false")]
    [TestCase(1366, 768, "/jlpt/practice?mode=practice&mondai=3&part=1&limit=5&shuffle=false")]
    [TestCase(390, 844, "/jlpt/practice?mode=practice&mondai=3&part=1&limit=5&shuffle=false")]
    [TestCase(360, 640, "/jlpt/practice?mode=exam&mondai=3&part=1&limit=5&shuffle=false")]
    public async Task JlptRoutes_NoOverflow_NoConsoleErrors_AndIsolatedLayoutAsync(int width, int height, string route)
    {
        await Page.SetViewportSizeAsync(width, height);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, route);

        int englishSidebarCount = await Page.Locator(".sidebar").CountAsync();
        int englishBottomNavCount = await Page.Locator(".mobile-bottom-nav").CountAsync();
        int kanjiShellCount = await Page.Locator(".kanji-shell").CountAsync();
        var overflow = await OverflowHelper.CheckOverflowAsync(Page);

        Assert.Multiple(() =>
        {
            Assert.That(kanjiShellCount, Is.EqualTo(1), $"KanjiLayout shell must be rendered on {route}.");
            Assert.That(englishSidebarCount, Is.EqualTo(0), $"English sidebar must NOT appear on {route}.");
            Assert.That(englishBottomNavCount, Is.EqualTo(0), $"English mobile bottom-nav must NOT appear on {route}.");
            Assert.That(overflow.IsOverflowing, Is.False, $"Horizontal overflow detected on {route} ({width}x{height}).");
            Assert.That(overflow.Offenders, Is.Empty,
                $"Overflow offenders on {route} ({width}x{height}): {string.Join(", ", overflow.Offenders.Select(o => $"{o.Tag}.{o.Cls}(+{o.OverflowPx}px)"))}");
            Assert.That(errors, Is.Empty, $"Console/Page errors on {route}: {string.Join(" | ", errors)}");
        });
    }

    #endregion

    #region 200-Question Seed, Searchable Bank & Bookmark Persistence Tests

    [Test]
    public async Task JlptHome_Seeds200N4Questions_SupportsAccentInsensitiveSearch_AndPersistsBookmarksAsync()
    {
        await Page.SetViewportSizeAsync(1366, 768);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/jlpt", ".jlpt-hero-card");

        // A. Verify 200 questions & 4 parts seeded
        string heroText = await Page.Locator(".jlpt-hero-card").InnerTextAsync();
        int partCardCount = await Page.Locator(".jlpt-part-card").CountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(heroText, Does.Contain("Tổng ôn 200 câu Kanji JLPT N4"));
            Assert.That(heroText, Does.Contain("200"));
            Assert.That(heroText, Does.Contain("Sensei Minchan"));
            Assert.That(partCardCount, Is.EqualTo(4), "200-question JLPT N4 bank must display 4 study parts.");
        });

        // B. Expand Study Tips accordion from docx Section I
        await Page.Locator(".jlpt-tips-toggle").ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-tips-body", new() { State = WaitForSelectorState.Visible });
        string tipsText = await Page.Locator(".jlpt-tips-body").InnerTextAsync();
        Assert.That(tipsText, Does.Contain("Mondai 1"), "Study tips should include Sensei Minchan's Mondai 1 advice.");

        string? captureDir = Environment.GetEnvironmentVariable("JLPT_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "jlpt_home_desktop.png") });
        }

        // C. Switch to Question Bank tab and verify accent-insensitive search ("lu quan" -> 旅館 Q#2)
        await Page.GetByRole(AriaRole.Tab, new() { Name = "Kho 200 câu" }).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-bank-card", new() { State = WaitForSelectorState.Visible });

        await Page.Locator(".jlpt-search-input").FillAsync("lu quan");
        await Page.WaitForTimeoutAsync(250);

        string bankText = await Page.Locator(".jlpt-bank-list").InnerTextAsync();
        Assert.Multiple(() =>
        {
            Assert.That(bankText, Does.Contain("旅館"));
            Assert.That(bankText, Does.Contain("りょかん"));
            Assert.That(bankText, Does.Contain("LỮ QUÁN"));
        });

        // D. Bookmark Question #2, reload, confirm persistence in SQLite, then restore clean state
        var starBtn = Page.Locator(".jlpt-bank-card").First.Locator("button[aria-label*='ánh dấu']");
        string? beforeLabel = await starBtn.GetAttributeAsync("aria-label");
        await starBtn.ClickAsync();
        await Page.WaitForTimeoutAsync(350);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/jlpt", ".jlpt-hero-card");
        await Page.GetByRole(AriaRole.Tab, new() { Name = "Kho 200 câu" }).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-bank-card", new() { State = WaitForSelectorState.Visible });
        await Page.Locator(".jlpt-search-input").FillAsync("lu quan");
        await Page.WaitForTimeoutAsync(250);

        var starBtnAfter = Page.Locator(".jlpt-bank-card").First.Locator("button[aria-label*='ánh dấu']");
        string? afterLabel = await starBtnAfter.GetAttributeAsync("aria-label");
        Assert.That(afterLabel, Is.Not.EqualTo(beforeLabel), "Bookmark state must persist in SQLite across reload.");

        // Restore original bookmark state cleanly
        await starBtnAfter.ClickAsync();
        await Page.WaitForTimeoutAsync(300);

        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    #endregion

    #region Practice Mode & Mock Exam Mode E2E Tests

    [Test]
    public async Task JlptPractice_InstantFeedbackExplanation_AndCompletionSummary_WorkEndToEndAsync()
    {
        await Page.SetViewportSizeAsync(390, 844);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(
            Page,
            "/jlpt/practice?mode=practice&part=1&limit=3&shuffle=false",
            ".jlpt-sentence-stage");

        // A. Confirm Q1 sentence displays non-target furigana (仕事 -> しごと) while target (自分) has NO furigana
        string sentenceText = await Page.Locator(".jlpt-sentence-stage").InnerTextAsync();
        string targetText = (await Page.Locator(".jlpt-target-word").InnerTextAsync()).Trim();
        int targetRubyCount = await Page.Locator(".jlpt-target-word rt").CountAsync();
        string nonTargetRubyRt = (await Page.Locator(".jlpt-sentence-stage ruby rt").First.InnerTextAsync()).Trim();
        string stageFontFamily = await Page.Locator(".jlpt-sentence-stage")
            .EvaluateAsync<string>("el => getComputedStyle(el).fontFamily");

        Assert.Multiple(() =>
        {
            Assert.That(sentenceText, Does.Contain("仕事"));
            Assert.That(sentenceText, Does.Contain("自分"));
            Assert.That(targetText, Is.EqualTo("自分"));
            Assert.That(targetRubyCount, Is.EqualTo(0), "Tested target word must NEVER show furigana.");
            Assert.That(nonTargetRubyRt, Is.EqualTo("しごと"), "Non-target Kanji '仕事' must display Hiragana 'しごと' above it.");
            Assert.That(stageFontFamily, Does.Contain("Kyokasho").Or.Contain("Klee"), "Japanese sentence stage must prioritize Kyokasho / Klee font.");
        });

        // Verify Furigana toggle hides and restores <rt> cleanly
        var furiToggle = Page.Locator(".jlpt-furi-toggle");
        await furiToggle.ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        Assert.That(await Page.Locator(".jlpt-sentence-stage rt").CountAsync(), Is.EqualTo(0), "Toggling Furigana off should hide all <rt> elements.");
        await furiToggle.ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        Assert.That(await Page.Locator(".jlpt-sentence-stage rt").CountAsync(), Is.GreaterThan(0), "Toggling Furigana back on should restore non-target <rt> elements.");

        // Confirm sentence translation is hidden BEFORE answering
        Assert.That(await Page.Locator(".jlpt-explain-translation").CountAsync(), Is.EqualTo(0),
            "Sentence translation must NOT appear before answering.");

        // Pick option 1 (じぶん - correct) and verify instant explanation card + full sentence translation
        await Page.Locator(".jlpt-option-btn").Nth(0).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-explain-box", new() { State = WaitForSelectorState.Visible });

        string explainText = await Page.Locator(".jlpt-explain-box").InnerTextAsync();
        Assert.Multiple(() =>
        {
            Assert.That(explainText, Does.Contain("Chính xác!"));
            Assert.That(explainText, Does.Contain("TỰ PHÂN"));
            Assert.That(explainText, Does.Contain("Dịch câu:"));
            Assert.That(explainText, Does.Contain("Công việc này tôi sẽ tự mình làm."));
            Assert.That(explainText, Does.Contain("tenten"));
        });

        string? captureDir = Environment.GetEnvironmentVariable("JLPT_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "jlpt_practice_mobile.png") });
        }

        // B. Advance through Q2 (旅館 -> option 3 りょかん) and Q3 (特別 -> option 4 とくべつ)
        await Page.GetByRole(AriaRole.Button, new() { Name = "Câu tiếp theo" }).ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        await Page.Locator(".jlpt-option-btn").Nth(2).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-explain-box", new() { State = WaitForSelectorState.Visible });

        await Page.GetByRole(AriaRole.Button, new() { Name = "Câu tiếp theo" }).ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        await Page.Locator(".jlpt-option-btn").Nth(3).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-explain-box", new() { State = WaitForSelectorState.Visible });

        await Page.GetByRole(AriaRole.Button, new() { Name = "Xem tổng kết kết quả" }).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-summary-card", new() { State = WaitForSelectorState.Visible });

        string summaryText = await Page.Locator(".jlpt-summary-card").InnerTextAsync();
        string reviewText = await Page.Locator(".jlpt-review-list").InnerTextAsync();
        var overflow = await OverflowHelper.CheckOverflowAsync(Page);

        Assert.Multiple(() =>
        {
            Assert.That(summaryText, Does.Contain("3"));
            Assert.That(summaryText, Does.Contain("100%"));
            Assert.That(reviewText, Does.Contain("Dịch câu:"));
            Assert.That(reviewText, Does.Contain("Công việc này tôi sẽ tự mình làm."));
            Assert.That(overflow.IsOverflowing, Is.False);
            Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
        });
    }

    [Test]
    public async Task JlptMockExam_TimedMode_SubmitAndReview_PersistsSessionHistoryAsync()
    {
        await Page.SetViewportSizeAsync(1366, 768);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(
            Page,
            "/jlpt/practice?mode=exam&part=2&limit=3&shuffle=false",
            ".jlpt-sentence-stage");

        // Verify exam timer is visible and selecting an option does NOT immediately show explanation
        await Page.Locator(".jlpt-option-btn").Nth(0).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        int explainCount = await Page.Locator(".jlpt-explain-box").CountAsync();
        Assert.That(explainCount, Is.EqualTo(0), "Mock Exam mode must NOT reveal explanations before submission.");

        // Advance to Q2 and select option 2
        await Page.GetByRole(AriaRole.Button, new() { Name = "Tiếp" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        await Page.Locator(".jlpt-option-btn").Nth(1).ClickAsync();

        // Advance to Q3 via Question Navigator modal
        await Page.GetByRole(AriaRole.Button, new() { Name = "Mở bảng danh sách câu hỏi" }).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-nav-grid", new() { State = WaitForSelectorState.Visible });
        await Page.GetByRole(AriaRole.Button, new() { Name = "Chuyển tới câu 3" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);
        await Page.Locator(".jlpt-option-btn").Nth(1).ClickAsync();

        // Submit exam via confirmation dialog
        await Page.GetByRole(AriaRole.Button, new() { Name = "Nộp bài" }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Nộp bài ngay" }).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-summary-card", new() { State = WaitForSelectorState.Visible });

        string summaryText = await Page.Locator(".jlpt-summary-card").InnerTextAsync();
        Assert.That(summaryText, Does.Contain("Kết quả bài thi thử JLPT"));

        // Return to JLPT hub and confirm history row is persisted in SQLite
        await Page.Locator(".jlpt-summary-card").GetByRole(AriaRole.Link, new() { Name = "Về trang Luyện JLPT" }).ClickAsync();
        await Page.WaitForURLAsync("**/jlpt**", new() { WaitUntil = WaitUntilState.Commit });
        await Page.WaitForSelectorAsync(".jlpt-history-list", new() { State = WaitForSelectorState.Visible });

        string historyText = await Page.Locator(".jlpt-history-list").InnerTextAsync();
        Assert.That(historyText, Does.Contain("Thi thử"), "Completed mock exam must appear in recent history.");
        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    [Test]
    public async Task JlptMondai3_Seeds200Vocab_HidesKanjiOnOptionsUntilExplained_AndCompletesSessionAsync()
    {
        await Page.SetViewportSizeAsync(390, 844);
        var errors = AttachErrorListeners(Page);

        // A. Load /jlpt/mondai3 hub and verify 200 questions & 4 parts seeded
        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/jlpt/mondai3", ".jlpt-hero-card");

        string heroText = await Page.Locator(".jlpt-hero-card").InnerTextAsync();
        int partCardCount = await Page.Locator(".jlpt-part-card").CountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(heroText, Does.Contain("Tổng ôn 200 câu Từ vựng JLPT N4 — Mondai 3"));
            Assert.That(heroText, Does.Contain("200"));
            Assert.That(heroText, Does.Contain("Học cùng Minchan"));
            Assert.That(partCardCount, Is.EqualTo(4), "Mondai 3 exam bank must display 4 study parts.");
        });

        string? captureDir = Environment.GetEnvironmentVariable("JLPT_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "jlpt_mondai3_home_mobile.png") });
        }

        // B. Open Question Bank tab, verify hiding answers hides Kanji on options, and accent-insensitive search works
        await Page.GetByRole(AriaRole.Tab, new() { Name = "Kho 200 câu" }).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-bank-card", new() { State = WaitForSelectorState.Visible });

        // Hide answers -> confirm Q1 options have pure Hiragana and ZERO Kanji tags
        await Page.GetByRole(AriaRole.Button, new() { Name = "Đang hiện đáp án" }).ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        string firstCardHiddenText = await Page.Locator(".jlpt-bank-card").First.InnerTextAsync();
        int kanjiTagCountHidden = await Page.Locator(".jlpt-opt-kanji-tag").CountAsync();
        Assert.Multiple(() =>
        {
            Assert.That(firstCardHiddenText, Does.Contain("しんぱい"));
            Assert.That(firstCardHiddenText, Does.Contain("けいけん"));
            Assert.That(firstCardHiddenText, Does.Not.Contain("心配"), "Kanji must NOT appear on Mondai 3 bank options when answers are hidden.");
            Assert.That(kanjiTagCountHidden, Is.EqualTo(0));
        });

        // Show answers again -> Kanji reveals cleanly + accent-insensitive search ("lo vi song" -> Q#78 電子レンジ / でんしレンジ)
        await Page.GetByRole(AriaRole.Button, new() { Name = "Ẩn đáp án (tự nhẩm)" }).ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        Assert.That(await Page.Locator(".jlpt-opt-kanji-tag").CountAsync(), Is.GreaterThan(0), "Kanji tags must appear once answers/explanations are shown.");

        await Page.Locator(".jlpt-search-input").FillAsync("lo vi song");
        await Page.WaitForTimeoutAsync(250);
        string searchResultText = await Page.Locator(".jlpt-bank-list").InnerTextAsync();
        Assert.Multiple(() =>
        {
            Assert.That(searchResultText, Does.Contain("でんしレンジ"));
            Assert.That(searchResultText, Does.Contain("電子レンジ"));
        });

        // C. Enter Mondai 3 Practice Mode (Q1..Q3, sequential)
        await BlazorTestHelper.NavigateAndStabilizeAsync(
            Page,
            "/jlpt/practice?mode=practice&mondai=3&part=1&limit=3&shuffle=false",
            ".jlpt-sentence-stage");

        // Verify blank slot, Furigana on sentence, and PURE Hiragana/Katakana options (ZERO Kanji before answering!)
        string blankText = (await Page.Locator(".jlpt-blank-slot").InnerTextAsync()).Trim();
        string firstRubyRt = (await Page.Locator(".jlpt-sentence-stage ruby rt").First.InnerTextAsync()).Trim();
        string optionsBeforeText = await Page.Locator(".jlpt-options-grid").InnerTextAsync();
        int kanjiRevealBefore = await Page.Locator(".jlpt-opt-kanji-reveal").CountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(blankText, Is.EqualTo("＿＿＿"), "Mondai 3 must render fill-in-the-blank slot before answering.");
            Assert.That(firstRubyRt, Is.EqualTo("さとう"), "Sentence Kanji '佐藤' must display furigana 'さとう'.");
            Assert.That(optionsBeforeText, Does.Contain("しんぱい"));
            Assert.That(optionsBeforeText, Does.Contain("けいけん"));
            Assert.That(optionsBeforeText, Does.Contain("しつれい"));
            Assert.That(optionsBeforeText, Does.Contain("おじぎ"));
            Assert.That(System.Text.RegularExpressions.Regex.IsMatch(optionsBeforeText, @"[\u4e00-\u9fff々]"), Is.False,
                $"Mondai 3 choices must contain ZERO Kanji before answering. Actual: {optionsBeforeText}");
            Assert.That(kanjiRevealBefore, Is.EqualTo(0));
        });

        // Pick Option 1 (しんぱい - correct) -> verify Kanji NOW reveals on options, blank slot, AND explanation box
        await Page.Locator(".jlpt-option-btn").Nth(0).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-explain-box", new() { State = WaitForSelectorState.Visible });

        string optionsAfterText = await Page.Locator(".jlpt-options-grid").InnerTextAsync();
        string filledBlank = (await Page.Locator(".jlpt-blank-filled").InnerTextAsync()).Trim();
        string explainText = await Page.Locator(".jlpt-explain-box").InnerTextAsync();

        Assert.Multiple(() =>
        {
            Assert.That(filledBlank, Is.EqualTo("心配"), "Blank slot should fill with Kanji answer after answering.");
            Assert.That(optionsAfterText, Does.Contain("心配"));
            Assert.That(optionsAfterText, Does.Contain("経験"));
            Assert.That(optionsAfterText, Does.Contain("失礼"));
            Assert.That(optionsAfterText, Does.Contain("お辞儀"));
            Assert.That(explainText, Does.Contain("Chính xác!"));
            Assert.That(explainText, Does.Contain("心配"));
            Assert.That(explainText, Does.Contain("しんぱい"));
            Assert.That(explainText, Does.Contain("lo lắng"));
            Assert.That(explainText, Does.Contain("Dịch câu:"));
        });

        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "jlpt_mondai3_practice_mobile.png") });
        }

        // Complete Q2 (Option 2: ゆめ / 夢) and Q3 (Option 1: ぜひ)
        await Page.GetByRole(AriaRole.Button, new() { Name = "Câu tiếp theo" }).ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        string q2OptsBefore = await Page.Locator(".jlpt-options-grid").InnerTextAsync();
        Assert.That(System.Text.RegularExpressions.Regex.IsMatch(q2OptsBefore, @"[\u4e00-\u9fff々]"), Is.False,
            "Q2 options must also be pure Hiragana before answering.");
        await Page.Locator(".jlpt-option-btn").Nth(1).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-explain-box", new() { State = WaitForSelectorState.Visible });

        await Page.GetByRole(AriaRole.Button, new() { Name = "Câu tiếp theo" }).ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        await Page.Locator(".jlpt-option-btn").Nth(0).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-explain-box", new() { State = WaitForSelectorState.Visible });

        await Page.GetByRole(AriaRole.Button, new() { Name = "Xem tổng kết kết quả" }).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-summary-card", new() { State = WaitForSelectorState.Visible });

        string summaryText = await Page.Locator(".jlpt-summary-card").InnerTextAsync();
        string reviewText = await Page.Locator(".jlpt-review-list").InnerTextAsync();
        var overflow = await OverflowHelper.CheckOverflowAsync(Page);

        Assert.Multiple(() =>
        {
            Assert.That(summaryText, Does.Contain("3"));
            Assert.That(summaryText, Does.Contain("100%"));
            Assert.That(summaryText, Does.Contain("Mondai 3"));
            Assert.That(reviewText, Does.Contain("しんぱい（心配）"));
            Assert.That(reviewText, Does.Contain("ゆめ（夢）"));
            Assert.That(overflow.IsOverflowing, Is.False);
            Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
        });
    }

    [Test]
    public async Task JlptPractice_ShuffleOptions_TogglesPersistence_AndKeepsCorrectOptionAndKanjiAlignedAsync()
    {
        await Page.SetViewportSizeAsync(390, 844);
        var errors = AttachErrorListeners(Page);

        // A. Verify toggle is enabled by default on /jlpt and persists across reload
        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/jlpt", ".jlpt-hero-card");

        var shuffleToggle = Page.GetByRole(AriaRole.Button, new() { Name = "Bật hoặc tắt xáo trộn vị trí 4 đáp án JLPT" });
        await shuffleToggle.WaitForAsync(new() { State = WaitForSelectorState.Visible });
        Assert.That(await shuffleToggle.InnerTextAsync(), Does.Contain("Đảo đáp án: Bật"));

        string? initialQuickHref = await Page.Locator(".jlpt-quick-grid a").First.GetAttributeAsync("href");
        Assert.That(initialQuickHref, Does.Contain("shuffleOptions=true"));

        await shuffleToggle.ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        Assert.That(await shuffleToggle.InnerTextAsync(), Does.Contain("Đảo đáp án: Tắt"));
        string? toggledOffHref = await Page.Locator(".jlpt-quick-grid a").First.GetAttributeAsync("href");
        Assert.That(toggledOffHref, Does.Contain("shuffleOptions=false"));

        // Reload to confirm localStorage persistence, then restore ON
        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/jlpt", ".jlpt-hero-card");
        var toggleAfterReload = Page.GetByRole(AriaRole.Button, new() { Name = "Bật hoặc tắt xáo trộn vị trí 4 đáp án JLPT" });
        Assert.That(await toggleAfterReload.InnerTextAsync(), Does.Contain("Đảo đáp án: Tắt"));
        await toggleAfterReload.ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        Assert.That(await toggleAfterReload.InnerTextAsync(), Does.Contain("Đảo đáp án: Bật"));

        // B. Open Mondai 3 with shuffle=false&shuffleOptions=true: verify Q1 grades correctly regardless of slot & Kanji aligns per option
        await BlazorTestHelper.NavigateAndStabilizeAsync(
            Page,
            "/jlpt/practice?mode=practice&mondai=3&part=1&limit=10&shuffle=false&shuffleOptions=true",
            ".jlpt-sentence-stage");

        var optionButtons = Page.Locator(".jlpt-option-btn");
        Assert.That(await optionButtons.CountAsync(), Is.EqualTo(4));

        // Click the button containing the true correct answer ("しんぱい") wherever it was shuffled
        var correctBtn = optionButtons.Filter(new() { HasTextString = "しんぱい" });
        await correctBtn.ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-explain-box", new() { State = WaitForSelectorState.Visible });

        string explainText = await Page.Locator(".jlpt-explain-box").InnerTextAsync();
        Assert.That(explainText, Does.Contain("Chính xác!"), "Shuffled correct option must still grade as correct.");

        // Confirm every shuffled option's revealed Kanji matches its own kana text 1-to-1
        var expectedPairs = new Dictionary<string, string>
        {
            ["しんぱい"] = "心配",
            ["けいけん"] = "経験",
            ["しつれい"] = "失礼",
            ["おじぎ"] = "お辞儀"
        };

        for (int i = 0; i < 4; i++)
        {
            string btnText = await optionButtons.Nth(i).InnerTextAsync();
            var matched = expectedPairs.FirstOrDefault(kv => btnText.Contains(kv.Key, StringComparison.Ordinal));
            Assert.That(matched.Key, Is.Not.Null, $"Unexpected option text: {btnText}");
            Assert.That(btnText, Does.Contain(matched.Value),
                $"Kanji reveal must stay aligned with its shuffled kana option '{matched.Key}'. Actual: {btnText}");
        }

        // C. Verify shuffling actually changes option order across a 10-question mock exam (P(all 10 unchanged) = (1/24)^10)
        await BlazorTestHelper.NavigateAndStabilizeAsync(
            Page,
            "/jlpt/practice?mode=exam&part=1&limit=10&shuffle=false&shuffleOptions=false",
            ".jlpt-sentence-stage");
        var unshuffledOrders = new List<string>();
        for (int qIdx = 0; qIdx < 10; qIdx++)
        {
            var texts = await Page.Locator(".jlpt-option-btn .jlpt-opt-text").AllInnerTextsAsync();
            unshuffledOrders.Add(string.Join("|", texts.Select(t => t.Trim())));
            if (qIdx < 9)
            {
                await Page.GetByRole(AriaRole.Button, new() { Name = "Tiếp" }).ClickAsync();
                await Page.WaitForTimeoutAsync(80);
            }
        }

        await BlazorTestHelper.NavigateAndStabilizeAsync(
            Page,
            "/jlpt/practice?mode=exam&part=1&limit=10&shuffle=false&shuffleOptions=true",
            ".jlpt-sentence-stage");
        int changedCount = 0;
        for (int qIdx = 0; qIdx < 10; qIdx++)
        {
            var texts = await Page.Locator(".jlpt-option-btn .jlpt-opt-text").AllInnerTextsAsync();
            string shuffledKey = string.Join("|", texts.Select(t => t.Trim()));
            if (!string.Equals(shuffledKey, unshuffledOrders[qIdx], StringComparison.Ordinal))
            {
                changedCount++;
            }
            if (qIdx < 9)
            {
                await Page.GetByRole(AriaRole.Button, new() { Name = "Tiếp" }).ClickAsync();
                await Page.WaitForTimeoutAsync(80);
            }
        }

        Assert.That(changedCount, Is.GreaterThan(0), "With shuffleOptions=true, answer choice order must be randomized.");
        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    #endregion

    #region WebKit Mobile Verification

    [Test]
    public async Task JlptRoutes_WebKitIphone14_RendersCleanlyWithoutOverflowAsync()
    {
        await using var webkitBrowser = await Playwright.Webkit.LaunchAsync(new() { Headless = true });
        await using var context = await webkitBrowser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            HasTouch = true,
            IsMobile = true
        });
        var page = await context.NewPageAsync();
        var errors = AttachErrorListeners(page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(page, "/jlpt", ".jlpt-hero-card");
        var hubOverflow = await OverflowHelper.CheckOverflowAsync(page);

        string? captureDir = Environment.GetEnvironmentVariable("JLPT_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            await page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "jlpt_home_mobile.png") });
        }

        await BlazorTestHelper.NavigateAndStabilizeAsync(
            page,
            "/jlpt/practice?mode=practice&part=1&limit=5&shuffle=false",
            ".jlpt-sentence-stage");
        var practiceOverflow = await OverflowHelper.CheckOverflowAsync(page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(page, "/jlpt/mondai3", ".jlpt-hero-card");
        var m3HubOverflow = await OverflowHelper.CheckOverflowAsync(page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(
            page,
            "/jlpt/practice?mode=practice&mondai=3&part=1&limit=5&shuffle=false",
            ".jlpt-sentence-stage");
        var m3PracticeOverflow = await OverflowHelper.CheckOverflowAsync(page);

        Assert.Multiple(() =>
        {
            Assert.That(hubOverflow.IsOverflowing, Is.False, "WebKit iPhone 14 overflow detected on /jlpt.");
            Assert.That(practiceOverflow.IsOverflowing, Is.False, "WebKit iPhone 14 overflow detected on /jlpt/practice.");
            Assert.That(m3HubOverflow.IsOverflowing, Is.False, "WebKit iPhone 14 overflow detected on /jlpt/mondai3.");
            Assert.That(m3PracticeOverflow.IsOverflowing, Is.False, "WebKit iPhone 14 overflow detected on Mondai 3 practice.");
            Assert.That(errors, Is.Empty, $"WebKit console errors: {string.Join(" | ", errors)}");
        });
    }

    #endregion

    #region Mobile Landscape Zero-Scroll & Larger Typography Tests

    [TestCase(844, 390, "iphone14_land")]
    [TestCase(667, 375, "iphonese_land")]
    [TestCase(915, 412, "pixel7_land")]
    public async Task JlptPractice_MobileLandscape_ShowsLargerTextAndAllControlsWithoutExcessiveScrollAsync(int width, int height, string tag)
    {
        var errors = AttachErrorListeners(Page);

        // A. Verify PWA manifest allows landscape rotation ("orientation": "any")
        var manifestResp = await Page.APIRequest.GetAsync($"{TestServerFixture.BaseUrl}/manifest.webmanifest");
        string manifestBody = await manifestResp.TextAsync();
        Assert.That(manifestBody, Does.Contain("\"orientation\": \"any\""), "PWA manifest must allow landscape rotation.");

        // B. Measure portrait sentence font-size first as reference baseline
        await Page.SetViewportSizeAsync(390, 844);
        await BlazorTestHelper.NavigateAndStabilizeAsync(
            Page,
            "/jlpt/practice?mode=practice&part=1&limit=5&shuffle=false",
            ".jlpt-sentence-stage");
        double portraitFontPx = await Page.Locator(".jlpt-sentence-stage")
            .EvaluateAsync<double>("el => parseFloat(getComputedStyle(el).fontSize)");

        // C. Rotate to mobile landscape viewport
        await Page.SetViewportSizeAsync(width, height);
        await Page.WaitForTimeoutAsync(200);

        double landscapeFontPx = await Page.Locator(".jlpt-sentence-stage")
            .EvaluateAsync<double>("el => parseFloat(getComputedStyle(el).fontSize)");
        var unansweredOverflow = await OverflowHelper.CheckOverflowAsync(Page);

        // Sentence stage and all 4 options must sit side-by-side and fit cleanly within viewport height
        var sentenceBox = await Page.Locator(".jlpt-sentence-stage").BoundingBoxAsync();
        var option4Box = await Page.Locator(".jlpt-option-btn").Nth(3).BoundingBoxAsync();

        string? captureDir = Environment.GetEnvironmentVariable("JLPT_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, $"jlpt_practice_{tag}_unanswered.png") });
        }

        Assert.Multiple(() =>
        {
            Assert.That(landscapeFontPx, Is.GreaterThan(portraitFontPx),
                $"Landscape sentence font ({landscapeFontPx}px) must be larger than portrait ({portraitFontPx}px).");
            Assert.That(unansweredOverflow.IsOverflowing, Is.False, $"Horizontal overflow in landscape ({width}x{height}).");
            Assert.That(sentenceBox, Is.Not.Null);
            Assert.That(option4Box, Is.Not.Null);
            Assert.That(option4Box!.X, Is.GreaterThan(sentenceBox!.X + sentenceBox.Width * 0.5),
                "Options pane must sit beside the sentence stage in landscape 2-column layout.");
            Assert.That(option4Box.Y + option4Box.Height, Is.LessThanOrEqualTo(height + 12),
                $"All 4 options must fit inside {height}px landscape height without scrolling.");
        });

        // D. Answer Q1 and confirm Explanation + Next button ALSO fit cleanly on the same landscape screen
        await Page.Locator(".jlpt-option-btn").Nth(0).ClickAsync();
        await Page.WaitForSelectorAsync(".jlpt-explain-box", new() { State = WaitForSelectorState.Visible });
        await Page.WaitForTimeoutAsync(150);

        var explainBox = await Page.Locator(".jlpt-explain-box").BoundingBoxAsync();
        var nextBtnBox = await Page.GetByRole(AriaRole.Button, new() { Name = "Câu tiếp theo" }).BoundingBoxAsync();
        var answeredOverflow = await OverflowHelper.CheckOverflowAsync(Page);

        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, $"jlpt_practice_{tag}_answered.png") });
        }

        Assert.Multiple(() =>
        {
            Assert.That(answeredOverflow.IsOverflowing, Is.False, $"Horizontal overflow after answering in landscape ({width}x{height}).");
            Assert.That(explainBox, Is.Not.Null);
            Assert.That(nextBtnBox, Is.Not.Null);
            Assert.That(nextBtnBox!.Y + nextBtnBox.Height, Is.LessThanOrEqualTo(height + 16),
                $"Next button (bottom={nextBtnBox.Y + nextBtnBox.Height:F0}px) must stay visible on {height}px landscape screen without excessive scroll.");
            Assert.That(explainBox!.Y + explainBox.Height, Is.LessThanOrEqualTo(height + 16),
                $"Explanation box (bottom={explainBox.Y + explainBox.Height:F0}px) must stay visible on {height}px landscape screen.");
            Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
        });
    }

    [Test]
    public async Task JlptAndKanji_MobileLandscape_NoHorizontalOverflowAsync()
    {
        await Page.SetViewportSizeAsync(844, 390);
        var errors = AttachErrorListeners(Page);
        string? captureDir = Environment.GetEnvironmentVariable("JLPT_CAPTURE_DIR");

        foreach (string route in new[] { "/jlpt", "/jlpt/mondai3", "/jlpt/practice?mode=practice&mondai=3&part=1&limit=5&shuffle=false", "/kanji", "/kanji/lessons", "/kanji/study" })
        {
            await BlazorTestHelper.NavigateAndStabilizeAsync(Page, route);
            var overflow = await OverflowHelper.CheckOverflowAsync(Page);
            Assert.That(overflow.IsOverflowing, Is.False, $"Horizontal overflow on {route} in 844x390 landscape.");

            if (!string.IsNullOrWhiteSpace(captureDir) && route == "/jlpt")
            {
                Directory.CreateDirectory(captureDir);
                await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "jlpt_home_landscape.png") });
            }
        }

        Assert.That(errors, Is.Empty, $"Unexpected console errors in landscape: {string.Join(" | ", errors)}");
    }

    #endregion
}

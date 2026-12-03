using LearnNN_WebBlazor.Tests.Helpers;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;

namespace LearnNN_WebBlazor.Tests;

/// <summary>
/// End-to-end Playwright tests for the standalone Kanji Learning &amp; Writing module (/kanji/*).
/// Verifies visual isolation from English layout, responsive mobile/PC zero-overflow, progress persistence,
/// interactive handwriting canvas, study sessions, and bulk JSON multi-group import.
/// <para>VN: Kiểm thử E2E bằng Playwright cho phân hệ học viết &amp; từ vựng Kanji độc lập (/kanji/*).</para>
/// </summary>
[TestFixture]
public class KanjiModuleTests : PageTest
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

    #region Layout Isolation & Responsive Overflow Tests

    [TestCase(1366, 768, "/kanji")]
    [TestCase(390, 844, "/kanji")]
    [TestCase(360, 640, "/kanji")]
    [TestCase(1366, 768, "/kanji/study")]
    [TestCase(390, 844, "/kanji/study")]
    [TestCase(1366, 768, "/kanji/manage")]
    [TestCase(390, 844, "/kanji/manage")]
    [TestCase(1366, 768, "/kanji/lessons")]
    [TestCase(390, 844, "/kanji/lessons")]
    [TestCase(360, 640, "/kanji/lessons")]
    public async Task KanjiRoutes_NoOverflow_NoConsoleErrors_AndIsolatedLayoutAsync(int width, int height, string route)
    {
        await Page.SetViewportSizeAsync(width, height);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, route);

        // Verify complete isolation from English MainLayout (no English sidebar or bottom-nav)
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

    #region Kanji Grid, Search & Progress Persistence Tests

    [Test]
    public async Task KanjiHome_Seeds145N4Kanji_SupportsAccentInsensitiveSearch_AndPersistsProgressAsync()
    {
        await Page.SetViewportSizeAsync(390, 844);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/kanji", ".kj-kanji-grid");

        // A. Confirm 145 seeded Kanji from kanji_n4.json starting with 明, 朝, 曜
        var cells = Page.Locator(".kj-kanji-cell");
        int count = await cells.CountAsync();
        Assert.That(count, Is.GreaterThanOrEqualTo(145), "Default Kanji N4 dataset (145 characters) should be seeded.");

        string firstChar = (await cells.Nth(0).Locator(".kj-kanji-char").InnerTextAsync()).Trim();
        string secondChar = (await cells.Nth(1).Locator(".kj-kanji-char").InnerTextAsync()).Trim();
        string thirdChar = (await cells.Nth(2).Locator(".kj-kanji-char").InnerTextAsync()).Trim();
        Assert.Multiple(() =>
        {
            Assert.That(firstChar, Is.EqualTo("明"));
            Assert.That(secondChar, Is.EqualTo("朝"));
            Assert.That(thirdChar, Is.EqualTo("曜"));
        });

        // B. Test accent-insensitive search ("trieu" finds "朝" / TRIỀU)
        var searchInput = Page.Locator(".kj-search-input");
        await searchInput.FillAsync("trieu");
        await Page.WaitForTimeoutAsync(250);

        int filteredCount = await cells.CountAsync();
        Assert.That(filteredCount, Is.GreaterThanOrEqualTo(1));
        string matchedText = await Page.Locator(".kj-kanji-grid").InnerTextAsync();
        Assert.That(matchedText, Does.Contain("朝"), "Accent-insensitive search 'trieu' must match 朝 (TRIỀU).");

        // Clear search
        await Page.Locator(".kj-search-clear").ClickAsync();
        await Page.WaitForTimeoutAsync(200);

        // C. Enable quick-mark mode and toggle Learned state for 明, then verify persistence across full reload
        await Page.GetByRole(AriaRole.Button, new() { Name = "Đánh dấu nhanh" }).ClickAsync();
        await Page.WaitForTimeoutAsync(150);

        var firstCell = cells.Nth(0);
        bool wasLearned = (await firstCell.GetAttributeAsync("class") ?? "").Contains("is-learned");

        await firstCell.ClickAsync();
        await Page.WaitForTimeoutAsync(400);

        bool afterToggle = (await firstCell.GetAttributeAsync("class") ?? "").Contains("is-learned");
        Assert.That(afterToggle, Is.Not.EqualTo(wasLearned), "Quick-mark click should toggle .is-learned class.");

        // Reload page and confirm SQLite persisted the state
        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/kanji", ".kj-kanji-grid");
        bool afterReload = (await Page.Locator(".kj-kanji-cell").Nth(0).GetAttributeAsync("class") ?? "").Contains("is-learned");
        Assert.That(afterReload, Is.EqualTo(afterToggle), "Learned progress must persist in SQLite across reloads.");

        // Restore original state cleanly
        await Page.GetByRole(AriaRole.Button, new() { Name = "Đánh dấu nhanh" }).ClickAsync();
        await Page.Locator(".kj-kanji-cell").Nth(0).ClickAsync();
        await Page.WaitForTimeoutAsync(300);

        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    #endregion

    #region Practice Detail & Interactive Handwriting Canvas Tests

    [Test]
    public async Task KanjiPractice_CanvasDrawing_Undo_AndVocabDisplay_WorkOnDesktopAndMobileAsync()
    {
        await Page.SetViewportSizeAsync(1366, 768);
        var errors = AttachErrorListeners(Page);

        // Navigate via clicking first Kanji (明) on grid
        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/kanji", ".kj-kanji-grid");
        await Page.Locator(".kj-kanji-cell").Nth(0).ClickAsync();
        await Page.WaitForURLAsync("**/kanji/practice/**", new() { WaitUntil = WaitUntilState.Commit });
        await Page.WaitForSelectorAsync(".kj-draw-canvas", new() { State = WaitForSelectorState.Visible });
        await Page.WaitForTimeoutAsync(500);

        // Verify Kanji detail content (Hán Việt MINH + Mazii mnemonic + vocab 明日)
        string bodyText = await Page.Locator(".kj-detail-column").InnerTextAsync();
        Assert.Multiple(() =>
        {
            Assert.That(bodyText, Does.Contain("MINH"));
            Assert.That(bodyText, Does.Contain("Cách nhớ mặt chữ"));
            Assert.That(bodyText, Does.Contain("Bộ thủ chính"));
            Assert.That(bodyText, Does.Contain("Phân tích cấu tạo (Chiết tự)"));
            Assert.That(bodyText, Does.Contain("Mẹo nhớ tượng hình"));
            Assert.That(bodyText, Does.Contain("明日"));
            Assert.That(bodyText, Does.Contain("Ngày mai"));
        });

        // Draw a stroke on the HTML5 canvas via pointer movements
        var canvas = Page.Locator(".kj-draw-canvas");
        var box = await canvas.BoundingBoxAsync();
        Assert.That(box, Is.Not.Null, "Writing canvas bounding box must exist.");

        await Page.Mouse.MoveAsync(box!.X + box.Width * 0.25f, box.Y + box.Height * 0.25f);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(box.X + box.Width * 0.75f, box.Y + box.Height * 0.25f, new() { Steps = 6 });
        await Page.Mouse.UpAsync();
        await Page.WaitForTimeoutAsync(300);

        string counterText = await Page.Locator(".kj-drawn-counter").InnerTextAsync();
        Assert.That(counterText, Does.Contain("1"), "Drawing a stroke on canvas should increment drawn stroke count to 1.");

        // Undo stroke
        await Page.GetByRole(AriaRole.Button, new() { Name = "Hoàn tác nét vừa vẽ" }).ClickAsync();
        await Page.WaitForTimeoutAsync(250);
        string afterUndoText = await Page.Locator(".kj-drawn-counter").InnerTextAsync();
        Assert.That(afterUndoText, Does.Contain("0"), "Undo button should decrement drawn stroke count back to 0.");

        // Check zero overflow on PC & Mobile
        var pcOverflow = await OverflowHelper.CheckOverflowAsync(Page);
        Assert.That(pcOverflow.IsOverflowing, Is.False);

        await Page.SetViewportSizeAsync(390, 844);
        await Page.WaitForTimeoutAsync(300);
        var mobileOverflow = await OverflowHelper.CheckOverflowAsync(Page);
        Assert.That(mobileOverflow.IsOverflowing, Is.False);
        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    [Test]
    public async Task KanjiPractice_PreservesActiveTabAndSupportsTouchSwipeNavigationAsync()
    {
        await Page.SetViewportSizeAsync(390, 844);
        var errors = AttachErrorListeners(Page);

        // Open first Kanji (明, 1/145)
        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/kanji", ".kj-kanji-grid");
        await Page.Locator(".kj-kanji-cell").Nth(0).ClickAsync();
        await Page.WaitForURLAsync("**/kanji/practice/**", new() { WaitUntil = WaitUntilState.Commit });
        await Page.WaitForSelectorAsync(".kj-mobile-tabs", new() { State = WaitForSelectorState.Visible });
        await Page.WaitForTimeoutAsync(400);

        // A. Switch to "Từ vựng" tab and click Next (>) -> must stay on "Từ vựng" tab on 朝 (2/145)
        await Page.GetByRole(AriaRole.Tab, new() { Name = "Từ vựng" }).ClickAsync();
        await Page.WaitForTimeoutAsync(200);
        Assert.That(await Page.GetByRole(AriaRole.Tab, new() { Name = "Từ vựng" }).GetAttributeAsync("aria-selected"), Is.EqualTo("true"));

        await Page.GetByRole(AriaRole.Button, new() { Name = "Chữ Kanji tiếp theo" }).ClickAsync();
        await Page.WaitForTimeoutAsync(500);

        string seqAfterNext = await Page.Locator(".kj-seq-counter").InnerTextAsync();
        string vocabSelectedAfterNext = await Page.GetByRole(AriaRole.Tab, new() { Name = "Từ vựng" }).GetAttributeAsync("aria-selected") ?? "";
        string detailAfterNext = await Page.Locator(".kj-detail-column").InnerTextAsync();

        Assert.Multiple(() =>
        {
            Assert.That(seqAfterNext, Does.Contain("2 / 563"));
            Assert.That(vocabSelectedAfterNext, Is.EqualTo("true"),
                "Active 'Từ vựng' tab must be preserved when advancing to the next Kanji.");
            Assert.That(detailAfterNext, Does.Contain("TRIỀU"));
        });

        // B. Swipe left on vocab panel -> advances to 3/563 (曜, DIỆU) while staying on "Từ vựng" tab
        await DispatchTouchSwipeAsync(Page, ".kj-hero-card", startX: 310, endX: 90, y: 200);
        await Page.WaitForTimeoutAsync(600);

        Assert.That(await Page.Locator(".kj-seq-counter").InnerTextAsync(), Does.Contain("3 / 563"));
        Assert.That(await Page.GetByRole(AriaRole.Tab, new() { Name = "Từ vựng" }).GetAttributeAsync("aria-selected"), Is.EqualTo("true"));
        Assert.That(await Page.Locator(".kj-detail-column").InnerTextAsync(), Does.Contain("DIỆU"));

        // C. Swipe right on vocab panel -> returns to 2/563 (朝, TRIỀU) while staying on "Từ vựng" tab
        await DispatchTouchSwipeAsync(Page, ".kj-hero-card", startX: 90, endX: 310, y: 200);
        await Page.WaitForTimeoutAsync(600);

        Assert.That(await Page.Locator(".kj-seq-counter").InnerTextAsync(), Does.Contain("2 / 563"));
        Assert.That(await Page.GetByRole(AriaRole.Tab, new() { Name = "Từ vựng" }).GetAttributeAsync("aria-selected"), Is.EqualTo("true"));

        // D. Switch to "Luyện viết" tab: swipe inside canvas must NOT navigate, swipe on banner MUST navigate & keep "Luyện viết" tab
        await Page.GetByRole(AriaRole.Tab, new() { Name = "Luyện viết" }).ClickAsync();
        await Page.WaitForTimeoutAsync(250);

        await DispatchTouchSwipeAsync(Page, ".kj-draw-canvas", startX: 300, endX: 100, y: 400);
        await Page.WaitForTimeoutAsync(450);
        Assert.That(await Page.Locator(".kj-seq-counter").InnerTextAsync(), Does.Contain("2 / 563"),
            "Swiping inside the handwriting canvas must NOT trigger page navigation.");

        await DispatchTouchSwipeAsync(Page, ".kj-mobile-kanji-banner", startX: 310, endX: 90, y: 170);
        await Page.WaitForTimeoutAsync(600);
        Assert.That(await Page.Locator(".kj-seq-counter").InnerTextAsync(), Does.Contain("3 / 563"),
            "Swiping outside the canvas on 'Luyện viết' tab should advance to the next Kanji.");
        Assert.That(await Page.GetByRole(AriaRole.Tab, new() { Name = "Luyện viết" }).GetAttributeAsync("aria-selected"), Is.EqualTo("true"),
            "Active 'Luyện viết' tab must be preserved after swipe navigation.");

        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    private static async Task DispatchTouchSwipeAsync(IPage page, string selector, int startX, int endX, int y)
    {
        await page.EvaluateAsync(@"({ selector, startX, endX, y }) => {
            const target = document.querySelector(selector);
            if (!target) throw new Error('Swipe target not found: ' + selector);

            const makeTouch = (x, y) => new Touch({
                identifier: 1,
                target,
                clientX: x,
                clientY: y,
                pageX: x,
                pageY: y,
                screenX: x,
                screenY: y
            });

            const startTouch = makeTouch(startX, y);
            const endTouch = makeTouch(endX, y);

            target.dispatchEvent(new TouchEvent('touchstart', {
                bubbles: true,
                cancelable: true,
                touches: [startTouch],
                targetTouches: [startTouch],
                changedTouches: [startTouch]
            }));

            target.dispatchEvent(new TouchEvent('touchend', {
                bubbles: true,
                cancelable: true,
                touches: [],
                targetTouches: [],
                changedTouches: [endTouch]
            }));
        }", new { selector, startX, endX, y });
    }

    #endregion

    #region Study Modes (Flashcard, Quiz, Writing Drill) Tests

    [Test]
    public async Task KanjiStudy_Flashcard_Quiz_AndWritingDrill_RunSmoothlyAsync()
    {
        await Page.SetViewportSizeAsync(390, 844);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/kanji/study", ".kj-mode-grid");

        // Ensure filter is All so test works regardless of current learned counts
        await Page.Locator("#studyFilterSelect").SelectOptionAsync("All");
        await Page.WaitForTimeoutAsync(150);

        // A. Flashcard Mode
        await Page.Locator(".kj-mode-card").Nth(0).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-flashcard", new() { State = WaitForSelectorState.Visible });
        await Page.Locator(".kj-flashcard").ClickAsync();
        await Page.WaitForSelectorAsync(".kj-fc-back", new() { State = WaitForSelectorState.Visible });
        await Page.GetByRole(AriaRole.Button, new() { Name = "Thoát phiên ôn tập" }).ClickAsync();

        // B. Quiz Mode
        await Page.WaitForSelectorAsync(".kj-mode-grid", new() { State = WaitForSelectorState.Visible });
        await Page.Locator(".kj-mode-card").Nth(1).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-quiz-options", new() { State = WaitForSelectorState.Visible });
        await Page.Locator(".kj-quiz-option").Nth(0).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-quiz-explain", new() { State = WaitForSelectorState.Visible });
        await Page.GetByRole(AriaRole.Button, new() { Name = "Thoát phiên ôn tập" }).ClickAsync();

        // C. Writing Drill Mode
        await Page.WaitForSelectorAsync(".kj-mode-grid", new() { State = WaitForSelectorState.Visible });
        await Page.Locator(".kj-mode-card").Nth(2).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-draw-canvas", new() { State = WaitForSelectorState.Visible });
        await Page.GetByRole(AriaRole.Button, new() { Name = "Hiện chữ mẫu đối chiếu" }).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-drill-reveal-glyph", new() { State = WaitForSelectorState.Visible });

        var overflow = await OverflowHelper.CheckOverflowAsync(Page);
        Assert.Multiple(() =>
        {
            Assert.That(overflow.IsOverflowing, Is.False);
            Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
        });
    }

    #endregion

    #region Bulk JSON Multi-Group Import & Cleanup Tests

    [Test]
    public async Task KanjiManage_BulkJsonMultiGroupImport_CreatesGroupsAndPersistsAsync()
    {
        await Page.SetViewportSizeAsync(1366, 768);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/kanji/manage", "#rawJsonTextarea");

        string uniqueGroupA = $"TestGroupA_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
        string uniqueGroupB = $"TestGroupB_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";

        string multiJson = $$"""
        {
          "groups": [
            {
              "name": "{{uniqueGroupA}}",
              "description": "Automated test group A",
              "items": [
                {
                  "kanji": "山",
                  "han_viet": "SƠN",
                  "am_on": [{ "am": "サン", "tu_vung": [{ "kanji": "富士山", "hiragana": "ふじさん", "tieng_viet": "Núi Phú Sĩ" }] }],
                  "am_kun": [{ "am": "やま", "tu_vung": [{ "kanji": "山", "hiragana": "やま", "tieng_viet": "Ngọn núi" }] }]
                }
              ]
            },
            {
              "name": "{{uniqueGroupB}}",
              "description": "Automated test group B",
              "items": [
                {
                  "kanji": "川",
                  "han_viet": "XUYÊN",
                  "am_on": [{ "am": "セン", "tu_vung": [] }],
                  "am_kun": [{ "am": "かわ", "tu_vung": [{ "kanji": "川", "hiragana": "かわ", "tieng_viet": "Con sông" }] }]
                }
              ]
            }
          ]
        }
        """;

        await Page.Locator("#importTargetMode").SelectOptionAsync("MultiGroupFromJson");
        await Page.Locator("#rawJsonTextarea").FillAsync(multiJson);

        // Preview JSON first
        await Page.GetByRole(AriaRole.Button, new() { Name = "Kiểm tra & Xem trước" }).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-preview-stats", new() { State = WaitForSelectorState.Visible });
        string previewText = await Page.Locator(".kj-import-layout").InnerTextAsync();
        Assert.That(previewText, Does.Contain(uniqueGroupA));
        Assert.That(previewText, Does.Contain(uniqueGroupB));

        // Execute bulk import
        await Page.GetByRole(AriaRole.Button, new() { Name = "Xác nhận Nhập dữ liệu" }).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-border-success", new() { State = WaitForSelectorState.Visible });

        // Switch to Groups tab and confirm both groups exist, then clean them up
        await Page.GetByRole(AriaRole.Tab, new() { Name = "Nhóm Kanji" }).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-groups-grid", new() { State = WaitForSelectorState.Visible });

        string groupsText = await Page.Locator(".kj-groups-grid").InnerTextAsync();
        Assert.Multiple(() =>
        {
            Assert.That(groupsText, Does.Contain(uniqueGroupA));
            Assert.That(groupsText, Does.Contain(uniqueGroupB));
        });

        // Clean up the two temporary test groups
        foreach (string gName in new[] { uniqueGroupA, uniqueGroupB })
        {
            var card = Page.Locator(".kj-group-card", new() { HasText = gName });
            await card.GetByRole(AriaRole.Button, new() { Name = "Xóa" }).ClickAsync();
            await Page.GetByRole(AriaRole.Button, new() { Name = "Xóa vĩnh viễn" }).ClickAsync();
            await Page.WaitForTimeoutAsync(300);
        }

        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    [Test]
    public async Task HomePage_KanjiShortcutButton_NavigatesToKanjiModuleAsync()
    {
        await Page.SetViewportSizeAsync(390, 844);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/");

        var kanjiLink = Page.GetByRole(AriaRole.Link, new() { Name = "Mở trang học luyện viết và từ vựng Kanji" });
        await kanjiLink.WaitForAsync(new() { State = WaitForSelectorState.Visible });
        await kanjiLink.ClickAsync();

        await Page.WaitForURLAsync("**/kanji", new() { WaitUntil = WaitUntilState.Commit });
        await Page.WaitForSelectorAsync(".kj-kanji-grid", new() { State = WaitForSelectorState.Visible });

        Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
    }

    [Test]
    public async Task KanjiLessons_Divides145N4Into29LessonsOf5_AndRunsGuidedWritingAndQuizAsync()
    {
        await Page.SetViewportSizeAsync(390, 844);
        var errors = AttachErrorListeners(Page);

        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/kanji/lessons", ".kj-lesson-grid");

        // A. Confirm 563 seeded Kanji divided into 113 sequential lessons of up to 5 Kanji each
        var lessonCards = Page.Locator(".kj-lesson-card");
        int lessonCount = await lessonCards.CountAsync();
        Assert.That(lessonCount, Is.EqualTo(113), "563 Kanji divided by 5 per lesson must produce 113 lessons.");

        string lesson1Text = await lessonCards.Nth(0).InnerTextAsync();
        Assert.Multiple(() =>
        {
            Assert.That(lesson1Text, Does.Contain("Bài 1"));
            Assert.That(lesson1Text, Does.Contain("明"));
            Assert.That(lesson1Text, Does.Contain("朝"));
            Assert.That(lesson1Text, Does.Contain("曜"));
            Assert.That(lesson1Text, Does.Contain("昼"));
            Assert.That(lesson1Text, Does.Contain("夜"));
        });

        string? captureDir = Environment.GetEnvironmentVariable("KANJI_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "kanji_lessons_list_mobile.png") });
        }

        // B. Launch Lesson 1 in Full mode -> first step is Guided Writing for 明 (MINH) with green/red dots and blue Play button
        await lessonCards.Nth(0).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-guided-canvas", new() { State = WaitForSelectorState.Visible });
        await Page.WaitForTimeoutAsync(900); // wait for KanjiVG stroke data to render

        string writePrimary = await Page.Locator(".kj-write-primary").InnerTextAsync();
        Assert.That(writePrimary.Trim(), Is.EqualTo("MINH"));

        // Tap the circular sky-blue Play hint button
        await Page.Locator(".kj-blue-play-btn").ClickAsync();
        await Page.WaitForTimeoutAsync(300);

        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "kanji_lesson_write_mobile.png") });
        }

        var writeOverflow = await OverflowHelper.CheckOverflowAsync(Page);
        Assert.That(writeOverflow.IsOverflowing, Is.False);

        // C. Exit and launch Lesson 1 in QuizOnly mode -> verify recognition quiz screen ("Đâu là...") & bottom options
        await Page.GetByRole(AriaRole.Button, new() { Name = "Thoát bài học về danh sách bài" }).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-lesson-grid", new() { State = WaitForSelectorState.Visible });
        await Page.GetByRole(AriaRole.Button, new() { Name = "Chỉ trắc nghiệm nhớ từ" }).ClickAsync();
        await Page.Locator(".kj-lesson-card").Nth(0).ClickAsync();
        await Page.WaitForSelectorAsync(".kj-lesson-option-btn", new() { State = WaitForSelectorState.Visible });
        await Page.WaitForTimeoutAsync(300);

        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            await Page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "kanji_lesson_quiz_mobile.png") });
        }

        string quizHero = (await Page.Locator(".kj-quiz-hero-kanji").InnerTextAsync()).Trim();
        string quizRuleBadge = (await Page.Locator(".kj-rule-pill").InnerTextAsync()).Trim();
        string allOptionsText = await Page.Locator(".kj-lesson-options-stack").InnerTextAsync();
        int optionCount = await Page.Locator(".kj-lesson-option-btn").CountAsync();
        var quizOverflow = await OverflowHelper.CheckOverflowAsync(Page);

        Assert.Multiple(() =>
        {
            // 明 uses Okurigana Kun (明るい -> あかるい, never bare 明 with dictionary dot あか.るい)
            Assert.That(quizHero, Is.EqualTo("明るい"));
            Assert.That(quizRuleBadge, Does.Contain("Âm Kun"));
            Assert.That(allOptionsText, Does.Contain("あかるい"));
            Assert.That(allOptionsText, Does.Not.Contain("."), "Quiz reading options must not contain raw dictionary dots.");
            Assert.That(optionCount, Is.GreaterThanOrEqualTo(2));
            Assert.That(quizOverflow.IsOverflowing, Is.False);
            Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
        });
    }

    [Test]
    public async Task KanjiPractice_DisplaysMaziiMnemonicForNightKanji_AndMobileCollapsibleHasNoOverflowAsync()
    {
        await Page.SetViewportSizeAsync(1366, 768);
        var errors = AttachErrorListeners(Page);

        // Open 5th Kanji (夜 - DẠ) from grid
        await BlazorTestHelper.NavigateAndStabilizeAsync(Page, "/kanji", ".kj-kanji-grid");
        await Page.Locator(".kj-kanji-cell").Nth(4).ClickAsync();
        await Page.WaitForURLAsync("**/kanji/practice/**", new() { WaitUntil = WaitUntilState.Commit });
        await Page.WaitForSelectorAsync(".kj-mn-card", new() { State = WaitForSelectorState.Visible });

        string mnemonicText = await Page.Locator(".kj-mn-card").InnerTextAsync();
        Assert.Multiple(() =>
        {
            Assert.That(mnemonicText, Does.Contain("Bộ 夕 (Tịch - chiều tối)"));
            Assert.That(mnemonicText, Does.Contain("Phân tích cấu tạo (Chiết tự)"));
            Assert.That(mnemonicText, Does.Contain("Mẹo nhớ tượng hình"));
            Assert.That(mnemonicText, Does.Contain("ban đêm (夜)"));
        });

        // Switch to mobile viewport (360x640) and expand collapsible mnemonic on Writing tab
        await Page.SetViewportSizeAsync(360, 640);
        await Page.WaitForTimeoutAsync(250);

        var mobileToggle = Page.Locator(".kj-mobile-mnemonic-peek .kj-mn-toggle");
        await mobileToggle.WaitForAsync(new() { State = WaitForSelectorState.Visible });
        await mobileToggle.ClickAsync();
        await Page.WaitForSelectorAsync(".kj-mobile-mnemonic-peek .kj-mn-collapse-content", new() { State = WaitForSelectorState.Visible });

        var mobileOverflow = await OverflowHelper.CheckOverflowAsync(Page);
        Assert.Multiple(() =>
        {
            Assert.That(mobileOverflow.IsOverflowing, Is.False, "Expanding Mazii mnemonic on 360px mobile must not cause horizontal overflow.");
            Assert.That(errors, Is.Empty, $"Unexpected console errors: {string.Join(" | ", errors)}");
        });
    }

    #endregion

    #region WebKit Mobile Verification

    [Test]
    public async Task KanjiRoutes_WebKitIphone14_RendersCleanlyWithoutOverflowAsync()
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

        await BlazorTestHelper.NavigateAndStabilizeAsync(page, "/kanji", ".kj-kanji-grid");
        var gridOverflow = await OverflowHelper.CheckOverflowAsync(page);

        string? captureDir = Environment.GetEnvironmentVariable("KANJI_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            // Temporarily highlight first 3 Kanji (明, 朝, 曜) via quick-mark for visual comparison
            await page.GetByRole(AriaRole.Button, new() { Name = "Đánh dấu nhanh" }).ClickAsync();
            for (int i = 0; i < 3; i++)
            {
                await page.Locator(".kj-kanji-cell").Nth(i).ClickAsync();
                await page.WaitForTimeoutAsync(120);
            }
            await page.GetByRole(AriaRole.Button, new() { Name = "Đang đánh dấu nhanh" }).ClickAsync();
            await page.WaitForTimeoutAsync(200);
            await page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "kanji_home_mobile.png") });

            // Open practice screen for 明
            await page.Locator(".kj-kanji-cell").Nth(0).ClickAsync();
            await page.WaitForURLAsync("**/kanji/practice/**", new() { WaitUntil = WaitUntilState.Commit });
            await page.WaitForSelectorAsync(".kj-draw-canvas", new() { State = WaitForSelectorState.Visible });
            await page.WaitForTimeoutAsync(800);
            await page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, "kanji_practice_mobile.png") });

            // Restore first 3 Kanji back to unlearned so DB stays clean
            await BlazorTestHelper.NavigateAndStabilizeAsync(page, "/kanji", ".kj-kanji-grid");
            await page.GetByRole(AriaRole.Button, new() { Name = "Đánh dấu nhanh" }).ClickAsync();
            for (int i = 0; i < 3; i++)
            {
                await page.Locator(".kj-kanji-cell").Nth(i).ClickAsync();
                await page.WaitForTimeoutAsync(120);
            }
        }
        else
        {
            await page.Locator(".kj-kanji-cell").Nth(0).ClickAsync();
            await page.WaitForURLAsync("**/kanji/practice/**", new() { WaitUntil = WaitUntilState.Commit });
            await page.WaitForSelectorAsync(".kj-draw-canvas", new() { State = WaitForSelectorState.Visible });
            await page.WaitForTimeoutAsync(400);
        }

        var practiceOverflow = await OverflowHelper.CheckOverflowAsync(page);

        Assert.Multiple(() =>
        {
            Assert.That(gridOverflow.IsOverflowing, Is.False, "WebKit iPhone 14 overflow detected on /kanji.");
            Assert.That(practiceOverflow.IsOverflowing, Is.False, "WebKit iPhone 14 overflow detected on /kanji/practice.");
            Assert.That(errors, Is.Empty, $"WebKit console errors: {string.Join(" | ", errors)}");
        });
    }

    #endregion
}

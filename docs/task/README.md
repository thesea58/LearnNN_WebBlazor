# 📋 LearnNN – Task Management Overview
## Quản lý Tiến độ Công việc

> **Dự án**: LearnNN – Vocabulary Management App  
> **Tổng số Tasks**: 23  
> **Ngày tạo**: 2026-09-22

---

## Tổng quan Task

| # | Task | Mô tả | Ưu tiên | Phụ thuộc | Trạng thái |
|---|---|---|---|---|---|
| 01 | [Project Setup](01_project_setup/) | Tạo project Blazor, cài NuGet, cấu hình connection string, tạo thư mục | 🔴 Cao | — | ✅ Hoàn thành |
| 02 | [Database & Entities](02_database_entities/) | Entity classes, AppDbContext, Fluent API, Seed Data, Migration | 🔴 Cao | Task 01 | ✅ Hoàn thành |
| 03 | [Service Layer](03_service_layer/) | IVocabularyService, VocabularyService, Filter model, DI registration | 🔴 Cao | Task 02 | ✅ Hoàn thành |
| 04 | [Layout & Navigation](04_layout_navigation/) | MainLayout, NavMenu, Home dashboard, CSS customization | 🟡 TB | Task 01 | ✅ Hoàn thành |
| 05 | [Topic Management](05_topic_management/) | TopicManage.razor – CRUD chủ đề, validate trùng tên | 🟡 TB | Task 03, 04 | ✅ Hoàn thành |
| 06 | [Word List](06_word_list/) | WordList.razor – Bảng, tìm kiếm, lọc, phân trang, toggle trạng thái | 🔴 Cao | Task 03, 04, 05 | ✅ Hoàn thành |
| 07 | [Word Form Modal](07_word_form_modal/) | WordFormModal.razor – Form thêm/sửa từ, EditForm, validation | 🔴 Cao | Task 03, 06 | ✅ Hoàn thành |
| 08 | [Shared Components](08_shared_components/) | ConfirmDeleteModal, LoadingSpinner, AlertMessage | 🟡 TB | Task 01 | ✅ Hoàn thành |
| 09 | [Integration & Testing](09_integration_testing/) | Kiểm tra E2E, responsive, error handling, performance, cleanup | 🔴 Cao | Task 01→08 | ✅ Hoàn thành |
| 10 | Code Commenting Convention | Tạo rule comment code thống nhất (EN, 5W1H, XML Docs, #region phân vùng chức năng) và áp dụng toàn bộ codebase | 🟡 TB | Task 01→09 | ✅ Hoàn thành |
| 11 | Solution File Setup | Tạo file solution định dạng XML (`LearnNN_WebBlazor.slnx`) và add project `Source/LearnNN_WebBlazor.csproj` | 🟢 Thấp | Task 01 | ✅ Hoàn thành |
| 12 | [Import/Export Data](12_import_export_data/) | Thêm tính năng Import/Export danh sách từ vựng từ file CSV và Backup bằng JSON | 🔴 Cao | Task 06 | ✅ Hoàn thành |
| 13 | [Vocabulary Study Hub](13_vocabulary_study_hub/) | Trung tâm học từ vựng: Flashcard 3D, Game nối từ, Xếp chữ, Bài kiểm tra trắc nghiệm | 🔴 Cao | Task 03, 04 | ✅ Hoàn thành |
| 14 | GitHub Actions CI/CD Publish | Cấu hình script workflow build, test và publish artifact Blazor Web App trên GitHub Actions | 🟢 Thấp | Task 01 | ✅ Hoàn thành |
| 15 | [Feature Research Draft](../design/draft.md) | Nghiên cứu & phác thảo chức năng app học tiếng Anh cá nhân hóa (lấy gốc → TOEIC), AI Gemini, phỏng vấn /grill-me hoàn tất | 🔴 Cao | Task 13 | ✅ Hoàn thành |
| 16 | [Personalization Core & SRS](16_personalization_core_srs/) | Bảng phân loại kỹ năng (SkillTag), nhật ký học (AnswerLog), thuật toán lặp lại ngắt quãng SM-2 (WordProgress) | 🔴 Cao nhất | Task 02, 13 | ✅ Hoàn thành |
| 17 | [AI Infrastructure & Manual Bridge](17_ai_infrastructure_manual_bridge/) | Hạ tầng AI đa kênh: PromptBuilder, Manual AI Bridge Modal, AI Inbox, Parser khoan dung & bảo mật | 🔴 Cao | Task 16 | ✅ Hoàn thành |
| 18 | [AI Quiz Explainer & Trap Detector](18_ai_quiz_explainer_trap_detector/) | Tích hợp AI giải thích câu sai và phân tích bẫy trực tiếp trên Quiz (/study/quiz) qua Manual Bridge & API | 🔴 Cao | Task 16, 17 | ✅ Hoàn thành |
| 19 | Import Question Bank & Grammar | Chuẩn hóa định dạng CSV/JSON import đề thi chuẩn, cây bài học ngữ pháp nền tảng cho Part 5/6 | 🟡 TB | Task 16 | ⬜ Chưa bắt đầu |
| 20 | TOEIC Reading Practice (Part 5-7) | Luyện tập phân hóa theo Part 5, 6, 7; giải thích đáp án & bóc trần bẫy, chế độ làm bài bấm giờ | 🟡 TB | Task 17, 18, 19 | ⬜ Chưa bắt đầu |
| 21 | TOEIC Listening & Audio Practice | Luyện nghe Part 1-4, Luyện chép chính tả (Dictation) kèm chấm diff, nghe đa giọng (US/UK/AU) | 🟡 TB | Task 16, 20 | ⬜ Chưa bắt đầu |
| 22 | Mock Test & Score Prediction | Thi thử trắc nghiệm Full (200 câu)/Mini (100 câu), quy đổi điểm TOEIC, radar kỹ năng & dự đoán điểm | 🟢 Thấp | Task 20, 21 | ⬜ Chưa bắt đầu |
| 23 | [Multi-View Mode (Table & Card Grid)](23_multi_view_mode/) | Chế độ xem đa dạng (Kiểu dòng & Kiểu thẻ icon), tối ưu cảm ứng Android/iPhone, phát âm TTS trực tiếp trên thẻ, lưu tùy chọn localStorage | 🔴 Cao | Task 05, 06 | ✅ Hoàn thành |
| 24 | [Web Mobile (Responsive + PWA)](24_web_mobile/) | Tối ưu web cho điện thoại/tablet (<1024px): bottom-nav, Card view, modal, touch UX; PWA, resilience, Lighthouse. Khóa giao diện PC theo `mobile-desktop-lock.md`; chạy bằng Agy CLI ([prompt](24_web_mobile/AGENT_PROMPT.md)) trên nhánh `web_mobile` | 🔴 Cao | Task 13, 23, 25 (sau 24.01) | ✅ Hoàn thành |
| 25 | [Blazor Architecture Refactor](25_blazor_refactor/) | Refactor toàn codebase theo chuẩn Blazor (`@key`, Dispose, JS interop, ErrorBoundary...) không đổi giao diện/hành vi PC; chạy sau 24.01 (baseline) và trước 24.02 ([prompt](25_blazor_refactor/AGENT_PROMPT.md)) | 🔴 Cao | Task 24.01 | ✅ Hoàn thành |
| 26 | Standalone Kanji Writing & Vocabulary (`/kanji`) | Phân hệ học luyện viết & từ vựng Kanji độc lập (Layout riêng dark-slate như ảnh mẫu, SQLite tiến độ 2 trạng thái, seed sẵn 145 chữ N4 từ `kanji_n4.json`, Canvas luyện viết + thứ tự nét KanjiVG, Flashcard/Quiz/Writing Drill, quản lý nhóm & nhập/xuất hàng loạt JSON) | 🔴 Cao | — | ✅ Hoàn thành |
| 27 | Standalone JLPT Practice & Mock Exam (`/jlpt`) | Chuyển đổi `tong-on-200-cau-kanji-jlpt-n4.docx` sang JSON chuẩn hóa, thêm nút Luyện JLPT bên cạnh Học Kanji trên Trang chủ, xây dựng phân hệ luyện thi & thi thử bấm giờ JLPT N4 độc lập (200 câu Mondai 1 & 2, giải thích + mẹo Sensei Minchan, TTS `ja-JP`, ôn câu sai, gắn sao, tra cứu kho câu hỏi & nhập/xuất JSON) | 🔴 Cao | Task 26 | ✅ Hoàn thành |
| 28 | JLPT N4 Mondai 3 Vocabulary (`/jlpt/mondai3`) & `問題1+2` / `問題3` Buttons | Tạo 2 nút **問題1+2** và **問題3** trên Trang chủ `/` cùng thanh chuyển nhanh trên `/jlpt`; chuyển đổi 200 câu từ vựng Mondai 3 (`tong-on-200-cau-tu-vung-mondai3-jlpt-n4.docx`) sang JSON chuẩn hóa với toàn bộ 800 đáp án thuần Hiragana/Katakana (chỉ hiện Kanji khi giải thích/xem lại), Furigana toàn câu, điền khuyết chỗ trống `＿＿＿`, dịch câu & phân tích bẫy | 🔴 Cao | Task 27 | ✅ Hoàn thành |


---

## Biểu đồ Phụ thuộc (Dependency Graph)

```
Task 01 (Project Setup)
  ├──► Task 02 (Database & Entities)
  │      └──► Task 03 (Service Layer)
  │             ├──► Task 05 (Topic Management)
  │             ├──► Task 06 (Word List) ◄── Task 05
  │             ├──► Task 07 (Word Form Modal) ◄── Task 06
  │             └──► Task 13 (Vocabulary Study Hub) ◄── Task 04
  ├──► Task 04 (Layout & Navigation)
  │      ├──► Task 05
  │      ├──► Task 06
  │      └──► Task 13
  └──► Task 08 (Shared Components)
             └──► Task 05, 06, 07

  Task 01→08 ──► Task 09 (Integration & Testing)
```

---

## Thứ tự thực hiện đề xuất

```
Phase 1 – Nền tảng (Foundation)
  ► Task 01 → Task 02 → Task 03

Phase 2 – UI cơ bản (Basic UI)
  ► Task 04 + Task 08 (song song)

Phase 3 – Tính năng chính (Core Features)
  ► Task 05 → Task 06 → Task 07

Phase 4 – Hoàn thiện (Finalize)
  ► Task 09
```

---

## Ký hiệu Trạng thái

| Icon | Trạng thái |
|---|---|
| ⬜ | Chưa bắt đầu |
| 🔄 | Đang thực hiện |
| ✅ | Hoàn thành |
| ❌ | Đã hủy |
| ⏸️ | Tạm dừng |

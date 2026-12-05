# 🇯🇵 NihongoWeb — Web tĩnh Học Kanji & Luyện Thi JLPT N4

Phiên bản web tĩnh độc lập (**Blazor WebAssembly .NET 10**) được tách ra từ `LearnNN_WebBlazor` để deploy trực tiếp lên **Cloudflare Pages** (không cần server, không cần SQLite).

Toàn bộ dữ liệu bài học và tiến độ học tập (đã học, số lượt tập viết, bookmark, lịch sử thi thử) được lưu cục bộ trong **IndexedDB** của trình duyệt, kèm tính năng **Xuất/Khôi phục file sao lưu JSON** để đồng bộ giữa điện thoại và máy tính.

---

## 1. Tính năng đi kèm

- **Học Kanji (`/kanji`)**: Lưới 563 chữ Kanji N4, tìm kiếm không dấu, bài học tuần tự 5 chữ/bài (`/kanji/lessons`), tập viết nét theo chuẩn KanjiVG (`/kanji/practice/{id}`), cách nhớ Mazii, Flashcard / Trắc nghiệm / Viết từ trí nhớ (`/kanji/study`), quản lý nhóm & Import/Export JSON (`/kanji/manage`).
- **Luyện thi JLPT N4 (`/jlpt`, `/jlpt/mondai3`, `/jlpt/mondai4`, `/jlpt/mondai5`)**:
  - 200 câu Kanji JLPT N4 (120 Mondai 1 + 80 Mondai 2) chia 4 phần.
  - 200 câu Từ vựng Mondai 3 JLPT N4 (文脈規定) chuẩn đề thi thật.
  - 150 câu Đồng nghĩa Mondai 4 JLPT N4 (言い換え類義) chia 4 phần.
  - 150 câu Cách dùng từ Mondai 5 JLPT N4 (用法) chia 3 phần.
  - Có Furigana, dịch nghĩa câu, mẹo Sensei Minchan, chế độ Luyện tập tức thì & Thi thử bấm giờ, lưu bookmark và lịch sử phiên thi.
- **Kho dữ liệu JSON có sẵn (`data-json/`)**:
  - `data-json/kanji_n4.json` — 563 chữ Kanji N4 + 2.205 từ vựng ghép.
  - `data-json/jlpt_n4_kanji_200.json` — 200 câu Kanji JLPT N4.
  - `data-json/jlpt_n4_mondai3_200.json` — 200 câu Từ vựng Mondai 3 JLPT N4.
  - `data-json/jlpt_n4_mondai4_150.json` — 150 câu Đồng nghĩa Mondai 4 JLPT N4.
  - `data-json/jlpt_n4_mondai5_150.json` — 150 câu Cách dùng từ Mondai 5 JLPT N4.
  - Cả 5 bộ dữ liệu được **tự động nạp sẵn** ngay lần đầu mở web, đồng thời có nút **Tải JSON** và **Nạp lại** ngay trên trang chủ (`/`).

---

## 2. Chạy thử trên máy cá nhân (Local)

Yêu cầu: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
cd NihongoWeb
dotnet run
```

Mở trình duyệt tại địa chỉ hiển thị trên terminal (thường là `http://localhost:5xxx`).

---

## 3. Deploy lên Cloudflare Pages

### Cách 1: Build & Deploy trực tiếp bằng Cloudflare CLI (`cf`) (Khuyên dùng)

```powershell
# Cài Cloudflare CLI (1 lần duy nhất, cần Node.js >= 22)
npm install --global cf
cf auth login

# Build & deploy lên Cloudflare Workers Static Assets
cd NihongoWeb
.\deploy-cloudflare.ps1 -Deploy -WorkerName "nihongo-web"
```

Script sẽ build Blazor WebAssembly (Release) ra `NihongoWeb\publish\wwwroot`, đóng gói chuẩn Build Output Specification vào `.cloudflare\output\v0`, và đẩy toàn bộ static assets + SPA routing (`single-page-application`) lên Cloudflare.

- **Hoặc Upload thủ công lên Cloudflare Pages**: Chạy `.\deploy-cloudflare.ps1`, sau đó vào [Cloudflare Dashboard](https://dash.cloudflare.com/) → **Workers & Pages** → **Create** → **Pages** → **Upload assets** → kéo thả thư mục `NihongoWeb\publish\wwwroot`.

### Cách 2: Tự động Build & Deploy qua GitHub Actions (Nhanh nhất, khuyên dùng)

Workflow đã cấu hình sẵn tại `.github/workflows/deploy-nihongo-cloudflare.yml` (tự chạy mỗi khi push lên nhánh `learnN4` có thay đổi trong `NihongoWeb/`):
1. Tạo Cloudflare API Token tại [Cloudflare Profile → API Tokens](https://dash.cloudflare.com/profile/api-tokens) → dùng mẫu **Edit Cloudflare Workers**.
2. Lấy **Account ID** trên Cloudflare Dashboard (**Workers & Pages** → thanh bên phải).
3. Vào GitHub repo → **Settings → Secrets and variables → Actions → New repository secret**, thêm 2 secret:
   - `CLOUDFLARE_API_TOKEN`
   - `CLOUDFLARE_ACCOUNT_ID`
4. Trên Cloudflare Dashboard → Worker `nihongo-web` → **Settings → Builds** → bật **Disable builds** (hoặc Disconnect Git) để không chạy build trùng 2 nơi.

### Cách 3: Kết nối Git trực tiếp trên Cloudflare Workers Builds

Dự án có sẵn `NihongoWeb/wrangler.jsonc` và `NihongoWeb/build-cloudflare.sh`. Trên Cloudflare Dashboard → **Workers & Pages** → Worker `nihongo-web` → **Settings** → **Builds**:
- **Git repository**: `thesea58/LearnNN_WebBlazor`
- **Production branch**: `learnN4`
- **Root directory**: `/NihongoWeb` *(chú ý đúng chữ hoa/thường theo tên thư mục trong Git)*
- **Build command**: `bash ./build-cloudflare.sh`
- **Deploy command**: `npx wrangler deploy`
- **Build watch paths** → **Include paths**: `NihongoWeb/**`

### Cách 4: Kết nối Git trực tiếp trên Cloudflare Pages

Khi tạo Cloudflare Pages project từ Git repository:
- **Root directory**: `NihongoWeb`
- **Build command**: `bash ./build-cloudflare.sh`
- **Build output directory**: `publish/wwwroot`

---

## 4. Cài đặt về điện thoại như App (PWA) & Dùng ngoại tuyến

Web đã tích hợp sẵn **PWA (`manifest.webmanifest` + `service-worker.js` + bộ icon Android/iOS)**:
- **Android (Chrome / Edge)**: Mở web → bấm nút **Cài ứng dụng** trên thanh tiêu đề (hoặc menu `⋮` → **Cài đặt ứng dụng / Thêm vào màn hình chính**).
- **iPhone / iPad (Safari)**: Mở web bằng **Safari** → bấm nút **Chia sẻ (Share)** ở cạnh dưới → chọn **Thêm vào Màn hình chính (Add to Home Screen)** → **Thêm**.

## 5. Nhập thêm dữ liệu JSON & Sao lưu tiến độ

- **Thêm bộ Kanji mới (N5 / N3 / N2...)**: Vào `/kanji/manage` → tab **Nhập JSON** → chọn file `.json` hoặc dán trực tiếp (hỗ trợ cả định dạng mảng chuẩn như `kanji_n4.json` lẫn gói nhiều nhóm `{ "groups": [...] }`).
- **Thêm bộ đề JLPT mới**: Vào `/jlpt` → nút **Nhập JSON** → chọn file `.json` theo định dạng `jlpt_n4_kanji_200.json`.
- **Sao lưu / chuyển thiết bị**: Tại trang chủ `/`, bấm **Xuất file sao lưu tiến độ (.json)** rồi dùng **Khôi phục từ file sao lưu** trên thiết bị mới.

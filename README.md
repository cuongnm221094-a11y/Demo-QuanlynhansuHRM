# Demo Quản lý nhân sự — Phần mềm Quản lý Nhân sự (Windows)

**Demo Quản lý nhân sự** là phần mềm quản lý hồ sơ nhân sự trên Windows (`.NET 10 WPF`), thiết kế gọn nhẹ theo luồng nghiệp vụ quản trị nhân sự hiện đại (tham khảo MISA AMIS Thông tin nhân sự), không cần thuê máy chủ riêng, hỗ trợ linh hoạt **2 chế độ lưu trữ**:

| Chế độ | Nơi lưu dữ liệu | Phù hợp khi |
| :--- | :--- | :--- |
| **Ngoại tuyến (Offline)** | SQLite & thư mục tài liệu ngay trên máy Windows (`%LOCALAPPDATA%\DemoQuanLyNhanSu\Offline`) | Dùng ngay không cần cấu hình Google, chạy hoàn toàn khi không có Internet |
| **Trực tuyến (Google)** | Google Sheets & Google Drive trong tài khoản Google của chính công ty bạn | Nhiều máy cùng nhập liệu, đồng bộ tự động mỗi 15 giây, phân quyền theo Gmail |

> **Lưu ý về tài khoản mặc định:** Mã nguồn và bộ cài phát hành **hoàn toàn sạch — không cài sẵn bất kỳ tài khoản, mật khẩu, dữ liệu hay cấu hình Google cá nhân nào**. Người dùng tải về sẽ tự tạo tài khoản quản trị riêng ở lần mở đầu tiên.

---

## Tính năng chính (Phiên bản 4.0.0 — Kiến trúc Hồ sơ Nhân sự làm gốc)

Toàn bộ các phân hệ vệ tinh đều bám trực tiếp vào **Hồ sơ nhân sự (`employees`)** làm nguồn sự thật duy nhất (Single Source of Truth), đồng bộ đầy đủ giữa chế độ **Ngoại tuyến (SQLite)** và **Trực tuyến (Google Sheets & Drive)**:

- **Tổng quan điều hành & Cảnh báo thông minh (chuẩn AMIS HRM / 1Office)**:
  - **KPI biến động & Quỹ lương**: Hiển thị trực quan nhân sự *Đang làm*, *Thử việc*, *Tạm nghỉ*, *Tuyển mới trong tháng*, *Nghỉ việc trong tháng & tỷ lệ biến động (%)*, *Tổng quỹ lương hiện hành*, số *Ứng viên đang xử lý*, *Tài sản đang cấp phát* và *Đơn nghỉ phép chờ duyệt* (tự động ẩn dữ liệu nhạy cảm với tài khoản `viewer`).
  - **Báo cáo phân tích đa chiều**: Phân bổ theo phòng ban, cơ cấu thâm niên (`Dưới 3 tháng`, `3 – 12 tháng`, `1 – 3 năm`, `Trên 3 năm`), cơ cấu loại hợp đồng, cơ cấu giới tính và danh sách **sinh nhật trong tháng**.
  - **Cảnh báo thông minh tập trung**: Tự động nhắc việc hợp đồng sắp hết hạn/chồng lấn, nhân sự chưa có hợp đồng, sắp hết thử việc, **CCCD/CMND sắp hết hạn**, **người phụ thuộc sắp hết thời hạn giảm trừ**, **chứng chỉ hành nghề sắp hết hạn**, **hồ sơ BHXH cần báo tăng/báo giảm**, **tài sản chưa thu hồi của nhân sự đã nghỉ**, **đơn nghỉ phép chờ duyệt**, vụ việc kỷ luật chưa xử lý và công việc quá hạn.
- **Hồ sơ nhân sự trung tâm (360° Employee Core)**:
  - **Độ hoàn thiện hồ sơ (%)**: Tự động chấm điểm 16 tiêu chí quan trọng trên từng nhân sự và liệt kê rõ thông tin còn thiếu.
  - **Thâm niên & Quỹ phép năm tự động**: Tính thâm niên từ ngày vào làm và quỹ phép năm theo Bộ luật Lao động Việt Nam (12 ngày/năm + 1 ngày mỗi 5 năm thâm niên, tính tỷ lệ cho nhân sự mới trong năm), hiển thị ngay trên *Xem nhanh* và *Hồ sơ chi tiết*.
  - **Người thân & Người phụ thuộc thuế TNCN**: Lưu liên hệ khẩn cấp, mã số thuế người phụ thuộc và khoảng thời gian giảm trừ gia cảnh (tự động đồng bộ vào công thức thuế TNCN khi tính lương).
  - **Trộn mẫu văn bản chuẩn Việt Nam (HTML/PDF & Word `.docx` không cần cài Office)**: Xuất trực tiếp từ hồ sơ nhân sự gồm *Sơ yếu lý lịch*, *Giấy xác nhận công tác*, *Hợp đồng lao động*, *Quyết định điều chuyển/bổ nhiệm/nghỉ việc*, *Quyết định điều chỉnh lương* và *Quyết định khen thưởng/kỷ luật*.
- **Cơ cấu tổ chức & Sơ đồ tổ chức trực quan (Org Chart)**:
  - Quản lý cây Phòng ban (có thể gán *Trưởng phòng*), Chức danh, và **Sơ đồ tổ chức** 2 chế độ: *Theo phòng ban* và *Theo cấp báo cáo trực tiếp (`Quản lý trực tiếp`)* — nhấp đúp trực tiếp nhân viên trên cây để mở Hồ sơ chi tiết.
- **Tuyển dụng → Tiếp nhận thành nhân viên (Onboarding 1 chạm)**:
  - Quản lý ứng viên theo từng vòng (*Mới ứng tuyển → Sàng lọc → Phỏng vấn → Đề nghị nhận việc → Đã nhận việc*).
  - Bấm **✓ Tiếp nhận thành NV** để tự động tạo **Hồ sơ nhân viên** mới từ ứng viên và sinh ngay **4 đầu việc Onboarding** chuẩn.
- **Nghỉ phép & Quỹ phép năm (phê duyệt 2 lớp)**:
  - Gửi đề xuất nghỉ phép (*Phép năm*, *Nghỉ ốm*, *Thai sản*, *Nghỉ việc riêng hưởng lương*, *Nghỉ không lương*), tự động tính số ngày công (loại trừ Chủ nhật), tự kiểm tra vượt quỹ phép năm và đồng bộ thẳng vào **Bảng lương tháng**.
- **Bảo hiểm xã hội (BHXH / BHYT / BHTN)**:
  - Quản lý số sổ BHXH, nơi KCB ban đầu trên hồ sơ gốc và theo dõi nghiệp vụ *Báo tăng*, *Báo giảm*, *Điều chỉnh mức đóng*, *Giải quyết chế độ*. Khi nhân sự nghỉ việc chưa có hồ sơ báo giảm, hệ thống tự động đưa cảnh báo lên Tổng quan.
- **Tài sản cấp phát & Tự động đối chiếu thu hồi khi nghỉ việc**:
  - Cấp phát laptop, thiết bị, công cụ (có nút sinh mã tài sản `TS-YYYYMM-NNN`), theo dõi tình trạng và lịch sử bàn giao. Khi duyệt **Nghỉ việc**, hệ thống cảnh báo ngay tài sản chưa trả và tự động sinh thêm đầu việc **Thu hồi tài sản** trong checklist Offboarding.
- **Đào tạo & Chứng chỉ hành nghề**:
  - Theo dõi khóa học, chứng chỉ chuyên môn, ngày hết hạn, chi phí đào tạo và **cam kết làm việc sau đào tạo** (tự cảnh báo nếu nhân sự nghỉ việc trước hạn cam kết).
- **Đánh giá thử việc / Định kỳ & Ký hợp đồng chính thức 1 chạm**:
  - Lưu kết quả đánh giá thử việc, đánh giá tái ký, đánh giá định kỳ 6 tháng/cuối năm (điểm số, xếp loại, nhận xét); hỗ trợ nút **Ký HĐ chính thức từ đánh giá** mở thẳng luồng ký hợp đồng từ tab Đánh giá.
- **Bảng lương tháng, Thuế TNCN 7 bậc & Phiếu lương (Payroll)**:
  - Tự động tổng hợp bảng lương tháng từ **Hồ sơ nhân sự** (lương hiện hành, lương đóng BHXH trên hợp đồng, ngày công chuẩn trừ ngày nghỉ không lương, thưởng/khấu trừ từ Khen thưởng – Kỷ luật, số người phụ thuộc giảm trừ gia cảnh), hỗ trợ tải mẫu & nhập **Bảng chấm công Excel**.
  - Tự tính BHXH/BHYT/BHTN (10.5% NLĐ / 21.5% DN) và **Thuế TNCN lũy tiến 7 bậc** của Việt Nam; hỗ trợ chốt bảng lương (*Nháp → Đã chốt → Đã chi trả*), xuất **Bảng lương Excel**, xuất **File chuyển khoản ngân hàng (UNC)** và in **Phiếu lương cá nhân (HTML/PDF)**.
- **Nghiệp vụ cốt lõi, Phê duyệt 2 lớp & Nhập/Xuất Excel chuẩn hóa**:
  - Phân quyền 3 vai trò (`admin`, `hr`, `viewer`); chuyên viên nhân sự gửi đề xuất để quản trị viên duyệt nguyên tử và lưu đầy đủ nhật ký (`audit`).
  - Xuất **Báo cáo nhân sự tổng hợp 7 sheet Excel**, xuất hồ sơ chi tiết đa sheet cho từng nhân viên (gồm cả 6 phân hệ vệ tinh mới), nhập Excel kiểm tra lỗi trước và sao lưu/khôi phục `.zip` toàn bộ dữ liệu + tài liệu đính kèm.

---

## 1. Tải và cài đặt phần mềm trên Windows

### Cách A: Tải bản dựng sẵn (khuyên dùng — không cần cài công cụ lập trình)

1. Mở tab **Actions** trên kho GitHub này → chọn **Build Windows EXE** → bấm **Run workflow** (hoặc tải tệp `.zip` đính kèm trong mục **Releases** nếu chủ kho đã phát hành).
2. Khi lượt chạy hoàn tất, tải tệp **`Demo-QuanLyNhanSu-4.0.0-win-x64.zip`** trong mục **Artifacts**.
3. Giải nén toàn bộ tệp `.zip` ra một thư mục trên máy Windows.
4. Mở **`DemoQuanLyNhanSu.exe`** để chạy ngay, hoặc nhấp đúp **`Cai-Dat.cmd`** để cài vào máy và tự tạo lối tắt **Demo Quản lý nhân sự** trên Desktop & Start Menu.

### Cách B: Tự build tệp `.exe` từ mã nguồn

1. Tải mã nguồn (**Code → Download ZIP**) rồi giải nén toàn bộ.
2. Cài **.NET 10 SDK (x64)** từ [Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0) hoặc chạy lệnh PowerShell:
   ```powershell
   winget install --id Microsoft.DotNet.SDK.10 -e
   ```
3. Nhấp đúp **`Build-EXE.cmd`** (hoặc chạy `./Build-Windows.ps1` trong PowerShell). Lần đầu cần có Internet để tải thư viện NuGet.
4. Kết quả nằm trong thư mục `dist`:
   - Thư mục `dist/Demo-QuanLyNhanSu-4.0.0-win-x64/` chứa `DemoQuanLyNhanSu.exe` và các tệp hỗ trợ.
   - Tệp `dist/Demo-QuanLyNhanSu-4.0.0-win-x64.zip` dùng để chia sẻ cho máy khác (máy nhận không cần cài .NET).

---

## 2. Hướng dẫn bắt đầu sử dụng lần đầu

### Lựa chọn 1: Dùng Ngoại tuyến ngay trong 1 phút (không cần Google)

1. Mở **`DemoQuanLyNhanSu.exe`**.
2. Ở màn hình đăng nhập, bấm nút **Dùng ngoại tuyến** (hoặc vào **Cài đặt → Kho dữ liệu → Ngoại tuyến · Máy này**).
3. Vì máy chưa có dữ liệu, màn hình sẽ hiển thị nút **Tạo tài khoản quản trị & Bắt đầu**.
4. Nhập **Tên đăng nhập** (tối thiểu 3 ký tự, ví dụ `admin`) và **Mật khẩu** (tối thiểu 10 ký tự) do bạn tự chọn, rồi bấm **Tạo tài khoản quản trị & Bắt đầu**.
5. Phần mềm sẽ tự khởi tạo cơ sở dữ liệu riêng trên máy và đăng nhập ngay vào không gian làm việc.

### Lựa chọn 2: Dùng Trực tuyến với Google Sheets & Drive (nhiều người dùng chung)

Mỗi công ty/người dùng tự tạo kho Google riêng trong tài khoản Gmail của mình để toàn quyền kiểm soát dữ liệu:

1. Mở tệp **[THIET-LAP-GOOGLE.html](THIET-LAP-GOOGLE.html)** (đi kèm trong bộ cài và mã nguồn) để xem hướng dẫn chi tiết từng bước:
   - **Bước 1**: Tạo OAuth Client loại **Desktop app** trên Google Cloud Console, bật **Google Sheets API** và **Google Drive API**, tải tệp JSON OAuth về máy.
   - **Bước 2**: Tạo dự án trên Google Apps Script, dán mã gộp `Google/DemoQuanLyNhanSuGoogle.gs` và `Google/appsscript.json` (từ bộ cài `dist`), gắn Project number và thêm Script property `GOOGLE_CLIENT_ID`.
   - **Bước 3**: Chạy hàm `setupNewWorkspace` để tự tạo bảng tính & thư mục Drive riêng tư, rồi **Deploy → Web app** (`Execute as: Me`, `Who has access: Anyone`) để lấy đường dẫn kết thúc bằng `/exec`. *(Các kho Google cũ từ bản 3.x tự động tương thích ngược và tự tạo thêm trang tính mới khi có dữ liệu phát sinh.)*
   - **Bước 4**: Mở `DemoQuanLyNhanSu.exe` → dán URL `/exec` → bấm **Nhập file cấu hình đăng nhập Google…** chọn tệp JSON Desktop → bấm **Đăng nhập bằng Google**.
2. Sau khi quản trị viên đăng nhập thành công, vào mục **Quản trị → Tài khoản** để thêm địa chỉ Gmail và vai trò cho các thành viên khác.

---

## 3. Hướng dẫn sử dụng hàng ngày

### Phân quyền tài khoản

| Vai trò | Quyền hạn |
| :--- | :--- |
| **Quản trị viên (`admin`)** | Toàn quyền: quản lý tài khoản, cơ cấu tổ chức & sơ đồ tổ chức, quy tắc tính, duyệt/từ chối đề xuất, thực hiện trực tiếp mọi nghiệp vụ, tính & chốt bảng lương, tuyển dụng & tiếp nhận nhân viên, xuất báo cáo tổng hợp, xem nhật ký, sao lưu & khôi phục |
| **Chuyên viên nhân sự (`hr`)** | Xem/thêm/nhập/xuất hồ sơ nhân sự, tuyển dụng & tiếp nhận ứng viên, quản lý người thân/tài sản/BHXH/đào tạo/đánh giá, tạo bảng lương nháp, xuất báo cáo & văn bản; tạo **Đề xuất** (hợp đồng, điều chuyển, nghỉ phép, lương, khen thưởng/kỷ luật, nghỉ việc) gửi quản trị viên phê duyệt |
| **Chỉ xem (`viewer`)** | Xem danh sách nhân viên, sơ đồ tổ chức, hợp đồng và quá trình công tác cơ bản; **ẩn hoàn toàn** thông tin lương, bảng lương, quỹ lương, phép năm, độ hoàn thiện hồ sơ, tài khoản ngân hàng, CCCD, mã số thuế, sổ BHXH, người thân, tài sản, đào tạo, đánh giá, khen thưởng/kỷ luật và tài liệu nội bộ |

### Các thao tác chính

- **Tùy chỉnh tên công ty & logo**: Bấm **⚙ Cài đặt** (góc trên bên phải) để đổi tên phần mềm, tải logo PNG/JPG hoặc chuyển đổi giữa kho **Google** và **Ngoại tuyến**.
- **Xem báo cáo & Xuất báo cáo tổng hợp**: Tại màn hình **Tổng quan**, bấm **Báo cáo & Thống kê** để xem biểu đồ phân bổ phòng ban, cơ cấu thâm niên/hợp đồng, biến động tuyển mới/nghỉ việc và quỹ lương; bấm **↑ Báo cáo tổng hợp** để xuất file Excel 7 sheet.
- **Nhập danh sách nhân viên từ Excel**: Vào **Nhân viên → ↓ Nhập Excel → Tải mẫu Excel**, điền danh sách rồi chọn tệp để xem trước và nhập. Các dòng hợp lệ sẽ được nhập ngay; dòng lỗi sẽ được gom vào tệp `Ho-so-can-sua-*.xlsx` để chỉnh sửa nhanh.
- **Thực hiện nghiệp vụ & Xuất văn bản từ Hồ sơ 360°**: Mở hồ sơ một nhân viên (nhấp đúp hoặc nhấn `Enter`) → chọn các nút hành động (**Hợp đồng**, **Điều chuyển**, **Đơn nghỉ phép**, **Điều chỉnh lương**, **Khen thưởng / KL**, **Nghỉ việc**), quản lý 6 phân hệ vệ tinh ngay trên tab hồ sơ, hoặc bấm **Văn bản ▾** / **Xuất văn bản ▾** để xuất Sơ yếu lý lịch, Giấy xác nhận công tác, Hợp đồng và Quyết định (`.html`/PDF hoặc `.docx`).
- **Tính lương tháng & Xuất phiếu lương**: Vào **Nghiệp vụ → Bảng lương**, chọn kỳ lương (`yyyy-MM`), tùy chọn nhập file chấm công Excel, bấm **Tính lương tự động** → kiểm tra → **Chốt bảng lương** → xuất Excel bảng lương, file chuyển khoản ngân hàng hoặc in Phiếu lương từng nhân sự.
- **Sao lưu & Khôi phục**:
  - **Sao lưu**: Vào **Quản trị → Sao lưu dữ liệu** để tải tệp `.zip` chứa toàn bộ dữ liệu và tài liệu đính kèm.
  - **Khôi phục (Ngoại tuyến)**: Vào **Quản trị → Khôi phục sao lưu**, chọn tệp `.zip` đã sao lưu. Hệ thống tự động tạo bản dự phòng `before-restore-*.zip` trước khi khôi phục và yêu cầu đăng nhập lại.
  - **Khôi phục (Google)**: Thực hiện qua hàm `restoreGoogleSnapshot` trong trình chỉnh sửa Apps Script (xem chi tiết trong `Google/Setup.gs`).

### Phím tắt hữu ích

| Phím tắt | Chức năng |
| :--- | :--- |
| `Ctrl + K` | Nhảy nhanh vào ô tìm kiếm |
| `Ctrl + N` | Thêm mới bản ghi / hồ sơ ở màn hình hiện tại |
| `F5` hoặc `Ctrl + R` | Làm mới dữ liệu trang hiện tại |
| `Enter` | Mở hồ sơ / chi tiết dòng đang chọn |
| `Esc` | Đóng cửa sổ hồ sơ / biểu mẫu đang mở |

---

## 4. Đặt lại dữ liệu / Quên mật khẩu / Làm sạch như mới

Nếu máy của bạn đã từng cài đặt trước đó và còn lưu tài khoản/mật khẩu cũ hoặc cấu hình Google cũ, bạn có thể làm sạch theo một trong các cách sau:

1. **Làm sạch ngay trong phần mềm**:
   - **Với chế độ Ngoại tuyến**: Tại màn hình *Đăng nhập ngoại tuyến*, bấm **Đặt lại dữ liệu ngoại tuyến (làm mới từ đầu)**. Dữ liệu cũ sẽ được di chuyển sang thư mục dự phòng `Offline-cu-…` và phần mềm cho phép tạo tài khoản quản trị mới ngay.
   - **Với chế độ Google**: Tại màn hình *Đăng nhập trực tuyến*, bấm **Xóa cấu hình Google đã lưu** để xóa URL `/exec`, tệp OAuth và phiên đăng nhập đã lưu trên máy (không ảnh hưởng dữ liệu trên Google Sheets/Drive).
2. **Làm sạch toàn bộ chỉ với 1 lần nhấp đúp (Windows)**:
   - Đóng phần mềm, sau đó nhấp đúp **`Lam-Sach-Du-Lieu.cmd`** (có sẵn trong bộ cài và mã nguồn) và nhập `YES` để xóa sạch toàn bộ thư mục dữ liệu cục bộ (`%LOCALAPPDATA%\DemoQuanLyNhanSu`).
3. **Làm sạch thủ công**:
   - Đóng phần mềm → nhấn `Win + R` → nhập `%LOCALAPPDATA%\DemoQuanLyNhanSu` → xóa thư mục này rồi mở lại `DemoQuanLyNhanSu.exe`.

---

## 5. Dành cho nhà phát triển

### Cấu trúc mã nguồn

- `DemoQuanLyNhanSu.slnx` — Solution tổng hợp toàn bộ các dự án và bộ test.
- `Client/` — Ứng dụng giao diện Windows WPF (.NET 10), nhập/xuất Excel & trộn mẫu Word `.docx` (OpenXML thuần), xuất văn bản/phiếu lương HTML/PDF, bảng lương tháng, sơ đồ tổ chức, đồng bộ Google OAuth/Apps Script và host ngoại tuyến nhúng.
- `Server/` — Dịch vụ ASP.NET Core (.NET 10) chứa toàn bộ nghiệp vụ nhân sự (`Domain.cs`, `HrWorkspace.cs`, `HrOperations.cs`, `HrApprovals.cs`, `HrExtensions.cs`, `HrService.cs`) và lớp lưu trữ SQLite (WAL) / PostgreSQL.
- `Google/` — Các mô-đun Google Apps Script (`Forge.gs`, `Store.gs`, `Domain.gs`, `Workspace.gs`, `Operations.gs`, `Approvals.gs`, `Code.gs`, `Setup.gs`). Khi build, `Build-Windows.ps1` tự gộp thành một tệp `Google/DemoQuanLyNhanSuGoogle.gs`.
- `tests/` — Các bộ kiểm tra tự động (chạy trên CI ở `.github/workflows/ci.yml`):
  - `tests/ServerTests/` — Integration tests xUnit cho Server (chạy được trên Linux, macOS và Windows).
  - `tests/GoogleClient/` & `tests/GoogleSync/` — Kiểm tra giao diện WPF, đồng bộ Google mô phỏng và SQLite trên Windows.
  - `tests/google-*.mjs` — Bộ kiểm tra tự động cho toàn bộ mô-đun Apps Script chạy bằng Node.js (không gọi Google thật).

### Lệnh kiểm tra nhanh

```bash
# 1. Chạy integration tests của Server (Linux / macOS / Windows)
dotnet test tests/ServerTests/ServerTests.csproj

# 2. Chạy toàn bộ kiểm tra Google Apps Script (cần Node.js 20+)
node tests/google-setup.mjs
node tests/google-core.mjs
node tests/google-domain.mjs
node tests/google-operations.mjs

# 3. Chạy kiểm tra WPF Client & GoogleSync (chỉ trên Windows)
dotnet run --project tests/GoogleClient/GoogleClient.csproj
dotnet run --project tests/GoogleSync/GoogleSync.csproj
```

---

## Giấy phép & Bảo mật

- Giữ bí mật tệp JSON OAuth, phiên đăng nhập (`*.session`), cơ sở dữ liệu (`hr.db`), bản sao lưu (`.zip`) và tài liệu nhân sự — không đưa các tệp này lên kho GitHub công khai (đã được cấu hình chặn sẵn trong `.gitignore`).
- Giấy phép thư viện mã hóa Forge đi kèm tại [Google/FORGE-LICENSE.txt](Google/FORGE-LICENSE.txt).

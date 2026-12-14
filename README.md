# Bảo Lai HR — Phần mềm Quản lý Nhân sự (Windows)

**Bảo Lai HR** là phần mềm quản lý hồ sơ nhân sự trên Windows (`.NET 10 WPF`), thiết kế gọn nhẹ, không cần thuê máy chủ riêng, hỗ trợ linh hoạt **2 chế độ lưu trữ**:

| Chế độ | Nơi lưu dữ liệu | Phù hợp khi |
| :--- | :--- | :--- |
| **Ngoại tuyến (Offline)** | SQLite & thư mục tài liệu ngay trên máy Windows (`%LOCALAPPDATA%\BaoLaiHR\Offline`) | Dùng ngay không cần cấu hình Google, chạy hoàn toàn khi không có Internet |
| **Trực tuyến (Google)** | Google Sheets & Google Drive trong tài khoản Google của chính công ty bạn | Nhiều máy cùng nhập liệu, đồng bộ tự động mỗi 15 giây, phân quyền theo Gmail |

> **Lưu ý về tài khoản mặc định:** Mã nguồn và bộ cài phát hành **hoàn toàn sạch — không cài sẵn bất kỳ tài khoản, mật khẩu, dữ liệu hay cấu hình Google cá nhân nào**. Người dùng tải về sẽ tự tạo tài khoản quản trị riêng ở lần mở đầu tiên.

---

## Tính năng chính

- **Tổng quan & Nhắc việc thông minh**: Tự động cảnh báo hợp đồng sắp hết hạn, hợp đồng chồng lấn, nhân sự chưa có hợp đồng hiệu lực, nhân sự sắp kết thúc thử việc, vụ việc kỷ luật chưa xử lý, đề xuất chờ duyệt, công việc quá hạn và **danh sách sinh nhật trong tháng**.
- **Hồ sơ nhân sự tập trung**: Danh sách kết hợp chế độ **Xem nhanh** (split view), lọc theo phòng ban/trạng thái, tìm kiếm tiếng Việt không dấu (gồm cả chữ `đ`), xem toàn bộ dòng thời gian nghiệp vụ của từng nhân sự.
- **Nghiệp vụ liên kết đồng bộ**:
  - **Hợp đồng lao động**: Ký mới, tái ký, phụ lục; tùy chọn tự động đồng bộ Quá trình công tác và Lịch sử lương.
  - **Công tác & Trạng thái**: Điều chuyển, bổ nhiệm, miễn nhiệm, tiếp nhận chính thức, tạm nghỉ, nghỉ việc (tự động chốt hợp đồng còn hiệu lực khi nghỉ việc).
  - **Lương & Phụ cấp**: Lưu lịch sử theo ngày hiệu lực, có nút gợi ý tự tính KPI và phụ cấp theo quy tắc công ty.
  - **Kỷ luật lao động & Tài liệu đính kèm**: Đính kèm PDF, JPG, PNG, DOCX, XLSX (tối đa 20 MB/tệp), liên kết trực tiếp tới từng hợp đồng/quyết định.
- **Cơ cấu tổ chức & Checklist công việc**: Quản lý danh mục Phòng ban, Chức danh theo cây phân cấp; tự tạo checklist Tiếp nhận (Onboarding) và Bàn giao nghỉ việc (Offboarding).
- **Quy trình Đề xuất & Phê duyệt 2 lớp**: Phân quyền 3 vai trò (`admin`, `hr`, `viewer`). Chuyên viên nhân sự (`hr`) gửi đề xuất nghiệp vụ để Quản trị viên (`admin`) duyệt; mọi bản ghi liên kết được ghi nguyên tử (atomic) và lưu đầy đủ nhật ký thao tác (audit log).
- **Nhập / Xuất Excel chuẩn hóa**: Tải mẫu Excel, kiểm tra lỗi trước khi nhập, tự động xuất tệp `Ho-so-can-sua-*.xlsx` tô màu các ô sai để sửa và nhập lại; xuất hồ sơ chi tiết nhiều sheet cho từng nhân viên.
- **Tùy biến thương hiệu & Sao lưu / Khôi phục**: Đổi tên phần mềm và logo công ty trong **Cài đặt**; sao lưu toàn bộ dữ liệu + tài liệu thành 1 tệp `.zip` và khôi phục an toàn ngay trong ứng dụng (chế độ Ngoại tuyến).

---

## 1. Tải và cài đặt phần mềm trên Windows

### Cách A: Tải bản dựng sẵn (khuyên dùng — không cần cài công cụ lập trình)

1. Mở tab **Actions** trên kho GitHub này → chọn **Build Windows EXE** → bấm **Run workflow** (hoặc tải tệp `.zip` đính kèm trong mục **Releases** nếu chủ kho đã phát hành).
2. Khi lượt chạy hoàn tất, tải tệp **`BaoLai-HR-3.5.0-win-x64.zip`** trong mục **Artifacts**.
3. Giải nén toàn bộ tệp `.zip` ra một thư mục trên máy Windows.
4. Mở **`BaoLai.HR.exe`** để chạy ngay, hoặc nhấp đúp **`Cai-Bao-Lai-HR.cmd`** để cài vào máy và tự tạo lối tắt trên Desktop & Start Menu.

### Cách B: Tự build tệp `.exe` từ mã nguồn

1. Tải mã nguồn (**Code → Download ZIP**) rồi giải nén toàn bộ.
2. Cài **.NET 10 SDK (x64)** từ [Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0) hoặc chạy lệnh PowerShell:
   ```powershell
   winget install --id Microsoft.DotNet.SDK.10 -e
   ```
3. Nhấp đúp **`Build-EXE.cmd`** (hoặc chạy `./Build-Windows.ps1` trong PowerShell). Lần đầu cần có Internet để tải thư viện NuGet.
4. Kết quả nằm trong thư mục `dist`:
   - Thư mục `dist/BaoLai-HR-3.5.0-win-x64/` chứa `BaoLai.HR.exe` và các tệp hỗ trợ.
   - Tệp `dist/BaoLai-HR-3.5.0-win-x64.zip` dùng để chia sẻ cho máy khác (máy nhận không cần cài .NET).

---

## 2. Hướng dẫn bắt đầu sử dụng lần đầu

### Lựa chọn 1: Dùng Ngoại tuyến ngay trong 1 phút (không cần Google)

1. Mở **`BaoLai.HR.exe`**.
2. Ở màn hình đăng nhập, bấm nút **Dùng ngoại tuyến** (hoặc vào **Cài đặt → Kho dữ liệu → Ngoại tuyến · Máy này**).
3. Vì máy chưa có dữ liệu, màn hình sẽ hiển thị nút **Tạo tài khoản quản trị & Bắt đầu**.
4. Nhập **Tên đăng nhập** (tối thiểu 3 ký tự, ví dụ `admin`) và **Mật khẩu** (tối thiểu 10 ký tự) do bạn tự chọn, rồi bấm **Tạo tài khoản quản trị & Bắt đầu**.
5. Phần mềm sẽ tự khởi tạo cơ sở dữ liệu riêng trên máy và đăng nhập ngay vào không gian làm việc.

### Lựa chọn 2: Dùng Trực tuyến với Google Sheets & Drive (nhiều người dùng chung)

Mỗi công ty/người dùng tự tạo kho Google riêng trong tài khoản Gmail của mình để toàn quyền kiểm soát dữ liệu:

1. Mở tệp **[THIET-LAP-GOOGLE.html](THIET-LAP-GOOGLE.html)** (đi kèm trong bộ cài và mã nguồn) để xem hướng dẫn chi tiết từng bước:
   - **Bước 1**: Tạo OAuth Client loại **Desktop app** trên Google Cloud Console, bật **Google Sheets API** và **Google Drive API**, tải tệp JSON OAuth về máy.
   - **Bước 2**: Tạo dự án trên Google Apps Script, dán mã gộp `Google/BaoLaiGoogle.gs` và `Google/appsscript.json` (từ bộ cài `dist`), gắn Project number và thêm Script property `GOOGLE_CLIENT_ID`.
   - **Bước 3**: Chạy hàm `setupNewWorkspace` để tự tạo bảng tính & thư mục Drive riêng tư, rồi **Deploy → Web app** (`Execute as: Me`, `Who has access: Anyone`) để lấy đường dẫn kết thúc bằng `/exec`.
   - **Bước 4**: Mở `BaoLai.HR.exe` → dán URL `/exec` → bấm **Nhập file cấu hình đăng nhập Google…** chọn tệp JSON Desktop → bấm **Đăng nhập bằng Google**.
2. Sau khi quản trị viên đăng nhập thành công, vào mục **Quản trị → Tài khoản** để thêm địa chỉ Gmail và vai trò cho các thành viên khác.

---

## 3. Hướng dẫn sử dụng hàng ngày

### Phân quyền tài khoản

| Vai trò | Quyền hạn |
| :--- | :--- |
| **Quản trị viên (`admin`)** | Toàn quyền: quản lý tài khoản, cơ cấu tổ chức, quy tắc tính, duyệt/từ chối đề xuất, thực hiện trực tiếp mọi nghiệp vụ, xem nhật ký, sao lưu & khôi phục |
| **Chuyên viên nhân sự (`hr`)** | Xem/thêm/nhập/xuất hồ sơ nhân sự, tải tài liệu, quản lý công việc tiếp nhận/bàn giao; tạo **Đề xuất** (hợp đồng, điều chuyển, lương, kỷ luật, nghỉ việc) gửi quản trị viên phê duyệt |
| **Chỉ xem (`viewer`)** | Xem danh sách nhân viên, hợp đồng và quá trình công tác cơ bản; **ẩn hoàn toàn** thông tin lương, tài khoản ngân hàng, CCCD, mã số thuế, kỷ luật và tài liệu nội bộ |

### Các thao tác chính

- **Tùy chỉnh tên công ty & logo**: Bấm **⚙ Cài đặt** (góc trên bên phải) để đổi tên phần mềm, tải logo PNG/JPG hoặc chuyển đổi giữa kho **Google** và **Ngoại tuyến**.
- **Nhập danh sách nhân viên từ Excel**: Vào **Nhân viên → ↓ Nhập Excel → Tải mẫu Excel**, điền danh sách rồi chọn tệp để xem trước và nhập. Các dòng hợp lệ sẽ được nhập ngay; dòng lỗi sẽ được gom vào tệp `Ho-so-can-sua-*.xlsx` để chỉnh sửa nhanh.
- **Thực hiện nghiệp vụ cho nhân viên**: Mở hồ sơ một nhân viên (nhấp đúp hoặc nhấn `Enter`) → chọn các nút hành động phía trên (**Ký / tái ký hợp đồng**, **Điều chuyển / bổ nhiệm**, **Điều chỉnh lương**, **Ghi nhận kỷ luật**, **Nghỉ việc**) để mọi thay đổi được liên kết và lưu lịch sử đầy đủ.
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
   - Đóng phần mềm, sau đó nhấp đúp **`Lam-Sach-Du-Lieu.cmd`** (có sẵn trong bộ cài và mã nguồn) và nhập `YES` để xóa sạch toàn bộ thư mục `%LOCALAPPDATA%\BaoLaiHR`.
3. **Làm sạch thủ công**:
   - Đóng phần mềm → nhấn `Win + R` → nhập `%LOCALAPPDATA%\BaoLaiHR` → xóa thư mục này rồi mở lại `BaoLai.HR.exe`.

---

## 5. Dành cho nhà phát triển

### Cấu trúc mã nguồn

- `BaoLaiHR.slnx` — Solution tổng hợp toàn bộ các dự án và bộ test.
- `Client/` — Ứng dụng giao diện Windows WPF (.NET 10), nhập/xuất Excel (OpenXML thuần), đồng bộ Google OAuth/Apps Script và host ngoại tuyến nhúng.
- `Server/` — Dịch vụ ASP.NET Core (.NET 10) chứa toàn bộ nghiệp vụ nhân sự và lớp lưu trữ SQLite (WAL) / PostgreSQL.
- `Google/` — Các mô-đun Google Apps Script (`Forge.gs`, `Store.gs`, `Domain.gs`, `Workspace.gs`, `Operations.gs`, `Approvals.gs`, `Code.gs`, `Setup.gs`). Khi build, `Build-Windows.ps1` tự gộp thành một tệp `Google/BaoLaiGoogle.gs`.
- `tests/` — Các bộ kiểm tra tự động (chạy trên CI ở `.github/workflows/ci.yml`):
  - `tests/ServerTests/` — Integration tests xUnit cho Server (chạy được trên Linux, macOS và Windows).
  - `tests/GoogleClient/` & `tests/GoogleSync/` — Kiểm tra giao diện WPF, đồng bộ Google mô phỏng và SQLite trên Windows.
  - `tests/google-*.mjs` — 461 kiểm tra tự động cho toàn bộ mô-đun Apps Script chạy bằng Node.js (không gọi Google thật).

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

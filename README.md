# Demo Quản lý nhân sự — Phần mềm Quản lý Nhân sự (Windows)

**Demo Quản lý nhân sự** là phần mềm quản lý nhân sự, chấm công và tính lương trên Windows (`.NET 10 WPF`), thiết kế gọn nhẹ theo chuẩn nghiệp vụ HRM Việt Nam (tham khảo **MISA AMIS HRM**, **EasyHRM** và **FastHRM 3.0**), không cần thuê máy chủ riêng, hỗ trợ linh hoạt **2 chế độ lưu trữ**:

| Chế độ | Nơi lưu dữ liệu | Phù hợp khi |
| :--- | :--- | :--- |
| **Ngoại tuyến (Offline)** | SQLite & thư mục tài liệu ngay trên máy Windows (`%LOCALAPPDATA%\DemoQuanLyNhanSu\Offline`) | Dùng ngay không cần cấu hình Google, chạy hoàn toàn khi không có Internet |
| **Trực tuyến (Google)** | Google Sheets & Google Drive trong tài khoản Google của chính công ty bạn | Nhiều máy cùng nhập liệu, đồng bộ tự động mỗi 15 giây, phân quyền theo Gmail |

> **Lưu ý về tài khoản mặc định:** Mã nguồn và bộ cài phát hành **hoàn toàn sạch — không cài sẵn bất kỳ tài khoản, mật khẩu, dữ liệu hay cấu hình Google cá nhân nào**. Người dùng tải về sẽ tự tạo tài khoản quản trị riêng ở lần mở đầu tiên.

---

## Có gì mới ở phiên bản 6.0.0

- **Dashboard Tổng quan điều hành chuyên nghiệp (Executive Command Center)**: Tách biệt hoàn toàn khỏi giao diện bảng *Hồ sơ nhân sự* với 4 thẻ KPI tổng quan, **Trung tâm nghiệp vụ nhanh** (mở thẳng *Chấm công, Bảng lương, Phê duyệt, Tuyển dụng, Sơ đồ tổ chức, Trợ lý AI, Tiếp nhận NV*), **Biểu đồ Phân bổ Phòng ban** có nút chuyển tức thì giữa **Nhân sự ↔ Quỹ lương** (bấm trực tiếp từng phòng ban để lọc), **Biểu đồ Donut Vector 4 góc nhìn** (*Trạng thái / Thâm niên / Hợp đồng / Giới tính*), **Phễu Tuyển dụng & Biến động tháng**, **Sức khỏe Hồ sơ & danh sách cần bổ sung gấp**, **Sự kiện Sinh nhật / Nhân sự mới gia nhập** và cụm chip lọc nhanh nhắc việc.
- **Trung tâm Thông báo & Nhắc việc tương tác (`🔔 99+`)**: Bấm trực tiếp biểu tượng chuông ở góc trên bên phải từ bất kỳ màn hình nào để mở hộp danh sách nhắc việc (hiển thị tổng số chính xác, chip lọc theo loại việc, nút làm mới và bấm từng dòng để mở thẳng hồ sơ nhân sự / mục cần phê duyệt).
- **Xuất Hồ sơ nhân sự cá nhân dạng PDF chuẩn A4**: Bấm nút **`Xuất PDF`** ngay trên *Hồ sơ 360°* hoặc khung *Xem nhanh* để tạo trực tiếp tệp `.pdf` chuẩn A4 trình bày đẹp mắt, logic (tên phần mềm & logo theo cài đặt động, thẻ định danh, 4 thẻ KPI, 4 khối thông tin 2 cột, các bảng quá trình liên kết tự phân trang & khung ký xác nhận 3 cột; tự động ẩn dữ liệu nhạy cảm với vai trò `viewer`).
- **Trợ lý Chatbot AI đa nền tảng (`Ctrl + I`)**: Tích hợp 5 nguồn API — **Groq (Miễn phí · Siêu nhanh 1–2s)**, **Google Gemini (Miễn phí · `gemini-3.5-flash-lite` + chế độ `⚡ Trả lời nhanh`)**, **ChatGPT (OpenAI)**, **Claude (Anthropic)** và **Ollama cục bộ 0đ** — hiển thị chữ chạy trực tiếp (*SSE Streaming*), định dạng văn bản Markdown sắc nét, mã hóa API Key bằng Windows DPAPI và tự động ẩn toàn bộ CCCD, số tài khoản, MST, BHXH, SĐT & Email.
- **Giao diện WPF hiện đại, thương hiệu động & biểu tượng ứng dụng mới**: Tùy biến tên phần mềm và logo doanh nghiệp trong **Cài đặt** để đồng bộ ngay trên toàn bộ giao diện, Trợ lý AI và file PDF xuất ra; đi kèm biểu tượng ứng dụng mới và bộ cài sạch không chứa sẵn tài khoản/dữ liệu cá nhân.
- **Tinh gọn nghiệp vụ thực tế**: Loại bỏ các biểu mẫu kê khai cơ quan nhà nước không đẩy CSDL trực tiếp (BHXH D02-LT, quyết toán thuế TNCN năm 05/QTT, giảm trừ người phụ thuộc), giữ trọn vẹn luồng **Hồ sơ nhân sự gốc (`employees`) → Chấm công → Nghỉ phép / Tăng ca (OT) / Tạm ứng / Đánh giá KPI → Bảng lương tháng & Phân bổ Kế toán (TT200/TT133)**.

---

## Tính năng & Giao diện (Phiên bản 6.0.0)

Toàn bộ giao diện WPF được xây dựng hiện đại (tông trắng sáng + xanh dương `#2563EB`, thanh điều hướng trên cùng theo phân hệ, menu trái nền trắng có biểu tượng màu, 4 thẻ KPI nổi & biểu đồ đa màu, chuông thông báo tương tác, ngăn xem nhanh có thanh hoàn thiện hồ sơ + nút xuất PDF và đồng bộ toàn bộ cửa sổ nghiệp vụ + biểu mẫu in), bám trực tiếp vào **Hồ sơ nhân sự (`employees`)** làm nguồn sự thật duy nhất (*Single Source of Truth*), đồng bộ 1-1 giữa chế độ **Ngoại tuyến (SQLite)** và **Trực tuyến (Google Sheets & Drive)**:

- **Tổng quan điều hành & Cảnh báo thông minh (chuẩn AMIS HRM / FastHRM)**:
  - **KPI biến động, Hoàn thiện hồ sơ & Tổng chi phí nhân sự DN**: Hiển thị trực quan nhân sự *Đang làm*, *Thử việc*, *Tạm nghỉ*, *Tuyển mới / Nghỉ việc trong tháng & tỷ lệ biến động (%)*, *Độ hoàn thiện hồ sơ trung bình (%)*, *Quỹ lương hiện hành*, *Tổng chi phí nhân sự doanh nghiệp (gồm 21.5% BHXH DN)*, *Ứng viên*, *Tài sản đang giao*, *Nghỉ phép / Tăng ca (OT) / Tạm ứng chờ duyệt* (tự động ẩn toàn bộ dữ liệu nhạy cảm với vai trò `viewer`).
  - **Báo cáo phân tích đa chiều**: Phân bổ theo phòng ban, cơ cấu thâm niên (`Dưới 3 tháng`, `3 – 12 tháng`, `1 – 3 năm`, `Trên 3 năm`), cơ cấu loại hợp đồng, phân bổ quỹ lương theo phòng ban, phễu tuyển dụng và danh sách **sinh nhật trong tháng**.
  - **Cảnh báo thông minh & Chuông thông báo tương tác**: Tự động nhắc việc hợp đồng sắp hết hạn/chồng lấn, nhân sự chưa có hợp đồng, sắp hết thử việc, **CCCD/CMND sắp hết hạn**, **chứng chỉ hành nghề sắp hết hạn**, **tài sản chưa thu hồi của nhân sự đã nghỉ**, **đơn nghỉ phép / tăng ca (OT) / tạm ứng chờ duyệt**, **rủi ro hiệu suất / nghỉ việc**, vụ việc kỷ luật chưa xử lý và công việc quá hạn. Bấm biểu tượng **chuông thông báo** trên thanh trên cùng để mở nhanh *Trung tâm Thông báo & Nhắc việc*, lọc theo loại việc và bấm trực tiếp để mở đúng hồ sơ.
- **Hồ sơ nhân sự trung tâm (360° Employee Core)**:
  - **Thông tin pháp lý tra cứu cơ bản**: Lưu trữ *CCCD/CMND*, *Mã số thuế cá nhân*, *Mã số BHXH* và *Nơi ĐK KCB BHYT* ngay trên hồ sơ nhân sự để tra cứu nhanh (ẩn hoàn toàn với vai trò `viewer`).
  - **Độ hoàn thiện hồ sơ (%)**: Tự động chấm điểm 16 tiêu chí quan trọng trên từng nhân sự và liệt kê rõ thông tin còn thiếu.
  - **Thâm niên, Quỹ phép năm, OT tháng & Tạm ứng chờ trừ**: Tự động tính thâm niên và quỹ phép năm theo Bộ luật Lao động (12 ngày/năm + 1 ngày mỗi 5 năm thâm niên), tổng giờ OT đã duyệt trong tháng, tổng tạm ứng chưa khấu trừ và xếp loại đánh giá gần nhất — hiển thị ngay trên *Xem nhanh* và *Hồ sơ chi tiết*.
  - **Người thân & Liên hệ khẩn cấp**: Lưu danh sách người thân, số điện thoại và đánh dấu người liên hệ khẩn cấp cho từng nhân sự.
  - **Xuất Hồ sơ cá nhân dạng PDF chuẩn A4 & Trộn mẫu văn bản (Word `.docx` / HTML)**: Nút **Xuất PDF** ngay trên *Hồ sơ 360°* và ngăn *Xem nhanh* tạo trực tiếp tệp `.pdf` trình bày đẹp mắt theo cấu trúc thẻ KPI, 4 nhóm thông tin logic, bảng lịch sử liên kết và khung chữ ký xác nhận (tự động ẩn dữ liệu nhạy cảm với `viewer`); hỗ trợ xuất *Giấy xác nhận công tác*, *Thư mời nhận việc (Offer Letter)*, *Hợp đồng lao động*, *Quyết định điều chuyển/bổ nhiệm/nghỉ việc*, *Quyết định điều chỉnh lương* và *Quyết định khen thưởng/kỷ luật*.
- **Cơ cấu tổ chức & Sơ đồ tổ chức trực quan (Org Chart)**:
  - Quản lý cây Phòng ban (có thể gán *Trưởng phòng*), Chức danh, và **Sơ đồ tổ chức** 2 chế độ: *Theo phòng ban* và *Theo cấp báo cáo trực tiếp (`Quản lý trực tiếp`)* — nhấp đúp trực tiếp nhân viên trên cây để mở Hồ sơ chi tiết.
- **Tuyển dụng → Offer Letter → Tiếp nhận thành nhân viên (Onboarding 1 chạm)**:
  - Quản lý ứng viên theo từng vòng (*Mới ứng tuyển → Sàng lọc → Phỏng vấn → Đề nghị nhận việc → Đã nhận việc*), bổ sung *Điểm phỏng vấn*, *Mức lương Offer* và *Ngày dự kiến nhận việc*.
  - Xuất **Thư mời nhận việc (Offer Letter)** dạng HTML/PDF hoặc Word `.docx` ngay trên danh sách ứng viên.
  - Bấm **✓ Tiếp nhận thành NV** để tự động tạo **Hồ sơ nhân viên** mới, tạo ngay **mức lương khởi điểm** (nếu có Lương Offer) và sinh **4 đầu việc Onboarding** chuẩn.
- **Chấm công tháng & Tăng ca (OT) chuẩn EasyHRM / AMIS**:
  - **Bảng công tháng (`Chấm công`)**: Tự tổng hợp công chuẩn, ngày nghỉ hưởng lương/không lương từ đơn Nghỉ phép đã duyệt và giờ tăng ca từ đơn Tăng ca đã duyệt; hỗ trợ ca làm việc, đi muộn/số phút muộn, nhập/xuất **Excel Chấm công mở rộng**, sửa trực tiếp từng dòng và **Chốt công tháng** (khóa chỉnh sửa trước khi tính lương, chỉ `admin` được chốt).
  - **Đăng ký & Phê duyệt Tăng ca (OT) 2 lớp**: Hỗ trợ hệ số chuẩn luật lao động (*Ngày thường 150%*, *Ngày nghỉ tuần 200%*, *Ngày Lễ / Tết 300%*), tự kiểm soát **trần 60 giờ/tháng** theo Bộ luật Lao động (Điều 107 & NQ 17/2022) và tự tính phần **thu nhập tăng ca miễn thuế TNCN** khi tính lương tháng.
- **Nghỉ phép & Quỹ phép năm (phê duyệt 2 lớp)**:
  - Gửi đề xuất nghỉ phép (*Phép năm*, *Nghỉ ốm*, *Thai sản*, *Nghỉ việc riêng hưởng lương*, *Nghỉ không lương*), tự tính số ngày công (loại trừ Chủ nhật), kiểm tra vượt quỹ phép năm và đồng bộ thẳng sang **Chấm công & Bảng lương**.
- **Tạm ứng lương giữa kỳ (phê duyệt 2 lớp)**:
  - Cho phép đề nghị tạm ứng lương theo kỳ khấu trừ (`yyyy-MM`), tự kiểm soát trần không vượt mức lương tháng hiện hành, tự cảnh báo khi duyệt nghỉ việc nếu còn khoản tạm ứng chưa tất toán, tự khấu trừ khi tính lương và tự chuyển trạng thái sang **Đã khấu trừ** khi chốt bảng lương.
- **Đánh giá thử việc / 360° & KPI liên thông Bảng lương**:
  - Hỗ trợ điểm *Tự đánh giá*, *Quản lý đánh giá* (có nút gợi ý điểm tổng hợp `30% Tự ĐG + 70% Quản lý`), *% hoàn thành KPI* và *Kỳ lương áp dụng (`yyyy-MM`)* để tự động điều chỉnh khoản lương KPI thực nhận trong kỳ lương; hỗ trợ nút **Ký HĐ chính thức từ đánh giá** ngay trên Hồ sơ.
- **Bảng lương tháng & Phân bổ chi phí Kế toán (TT200/TT133)**:
  - **Tab 1 — Bảng lương tháng & Phiếu lương**: Tự động liên thông dữ liệu từ *Hồ sơ nhân sự*, *Bảng công tháng*, *Nghỉ phép*, *Tăng ca (OT)*, *Đánh giá KPI*, *Khen thưởng – Kỷ luật* và *Tạm ứng lương*. Tự động tính khấu trừ BHXH bắt buộc (8%/1,5%/1% NLĐ + 21,5% DN theo trần `insuranceCap`, mặc định 46.800.000 VNĐ) và thuế TNCN tạm tính hàng tháng (biểu thuế 2026 5 bậc — giảm trừ bản thân 15,5 triệu hoặc biểu thuế 2020 7 bậc — 11 triệu) để tính ra **Thực lĩnh (Net)**. Hỗ trợ xuất **Excel Bảng lương**, **File chuyển khoản ngân hàng (UNC)**, **Phiếu lương cá nhân** và **In hàng loạt toàn bộ phiếu lương kỳ (1 tệp A4 phân trang)**.
  - **Tab 2 — Phân bổ chi phí & Hạch toán Kế toán (TT200/TT133)**: Tự động gom chi phí lương, OT, BHXH NLĐ/DN, thuế TNCN, tạm ứng theo từng phòng ban kèm gợi ý tài khoản hạch toán (`642` / `641` / `622`, `334`, `338`, `3335`, `141`) và xuất Excel cho bộ phận Kế toán.
- **Tài sản cấp phát, Đào tạo & Chứng chỉ hành nghề**:
  - Cấp phát tài sản (tự sinh mã `TS-YYYYMM-NNN`), tự cảnh báo & sinh đầu việc **Thu hồi tài sản** khi duyệt nghỉ việc; quản lý đào tạo, chứng chỉ hành nghề, ngày hết hạn và **cam kết làm việc sau đào tạo**.
- **Trợ lý Chatbot AI đa nền tảng (Gemini Miễn phí · Groq Siêu nhanh 1–2s · ChatGPT · Claude · Ollama cục bộ)**:
  - Mở nhanh ngay trên thanh công cụ trên cùng (**Trợ lý AI** hoặc phím tắt `Ctrl + I`), hiển thị **chữ chạy trực tiếp theo thời gian thực (Streaming SSE)** và **định dạng văn bản đẹp** (tiêu đề, in đậm, gạch đầu dòng rõ ràng, sao chép sạch không dính ký tự Markdown).
  - Hỗ trợ 5 nguồn API theo mô hình tự nhập khóa (*BYOK*): **Google Gemini (Miễn phí, mặc định `gemini-3.5-flash-lite` + chế độ `⚡ Trả lời nhanh` tối ưu `thinkingConfig`)**, **Groq (Miễn phí · Siêu nhanh 1–2 giây trên chip LPU với `openai/gpt-oss-20b`, `qwen/qwen3.8-27b`)**, **OpenAI (ChatGPT API)**, **Anthropic (Claude API)** và **Tùy chỉnh chuẩn OpenAI** (**Ollama cục bộ 100% miễn phí trên máy Windows**, **OpenRouter Free**).
  - Hỗ trợ tự tải danh sách model khả dụng (`↻ Tải DS`), nút kiểm tra kết nối, gợi ý câu hỏi nhanh theo vai trò và sao chép câu trả lời 1 chạm.
  - **Bảo mật dữ liệu nhân sự**: API Key được mã hóa bằng **Windows DPAPI** trên riêng tài khoản Windows (không lưu vào SQLite hay Google Sheets); công tắc **Đọc dữ liệu tổng hợp HRM** cho phép bật/tắt gửi ngữ cảnh bất cứ lúc nào, tuân thủ chặt phân quyền (`viewer` không đọc được lương/cảnh báo nội bộ) và **tự động ẩn toàn bộ CCCD, số tài khoản ngân hàng, mã số thuế, mã số BHXH, SĐT & Email**.
- **Nghiệp vụ cốt lõi, Phê duyệt 2 lớp & Báo cáo tổng hợp 10 sheet Excel**:
  - Phân quyền 3 vai trò (`admin`, `hr`, `viewer`); mọi phê duyệt chạy nguyên tử và ghi đầy đủ nhật ký (`audit`).
  - Xuất **Báo cáo nhân sự tổng hợp 10 sheet Excel** (thêm *Phân bổ quỹ lương*, *Phễu tuyển dụng*, *Phép năm & Hoàn thiện HS*), xuất hồ sơ chi tiết đa sheet cho từng nhân viên, nhập Excel kiểm tra lỗi trước và sao lưu/khôi phục `.zip` toàn bộ dữ liệu + tài liệu đính kèm.

---

## 1. Tải và cài đặt phần mềm trên Windows

### Cách A: Tải bản dựng sẵn (khuyên dùng — không cần cài công cụ lập trình)

1. Mở mục **[Releases](https://github.com/cuongnm221094-a11y/Demo-QuanlynhansuHRM/releases/latest)** trên kho GitHub này và tải trực tiếp tệp **`Demo-QuanLyNhanSu-6.0.0-win-x64.zip`** *(hoặc vào tab **Actions → Build Windows EXE → Run workflow** để build bản mới nhất theo mã nguồn hiện hành)*.
2. Giải nén toàn bộ tệp `.zip` ra một thư mục trên máy Windows.
3. Mở **`DemoQuanLyNhanSu.exe`** để chạy ngay, hoặc nhấp đúp **`Cai-Dat.cmd`** để cài vào máy và tự tạo lối tắt **Demo Quản lý nhân sự** trên Desktop & Start Menu.

### Cách B: Tự build tệp `.exe` từ mã nguồn

1. Tải mã nguồn (**Code → Download ZIP**) rồi giải nén toàn bộ.
2. Cài **.NET 10 SDK (x64)** từ [Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0) hoặc chạy lệnh PowerShell:
   ```powershell
   winget install --id Microsoft.DotNet.SDK.10 -e
   ```
3. Nhấp đúp **`Build-EXE.cmd`** (hoặc chạy `./Build-Windows.ps1` trong PowerShell). Lần đầu cần có Internet để tải thư viện NuGet.
4. Kết quả nằm trong thư mục `dist`:
   - Thư mục `dist/Demo-QuanLyNhanSu-6.0.0-win-x64/` chứa `DemoQuanLyNhanSu.exe` và các tệp hỗ trợ.
   - Tệp `dist/Demo-QuanLyNhanSu-6.0.0-win-x64.zip` dùng để chia sẻ cho máy khác (máy nhận không cần cài .NET).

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
   - **Bước 3**: Chạy hàm `setupNewWorkspace` để tự tạo bảng tính & thư mục Drive riêng tư, rồi **Deploy → Web app** (`Execute as: Me`, `Who has access: Anyone`) để lấy đường dẫn kết thúc bằng `/exec`. *(Các kho Google cũ từ bản 3.x / 4.x tự động tương thích ngược và tự tạo thêm trang tính mới như `ChamCong`, `TangCa`, `TamUng` khi có dữ liệu phát sinh.)*
   - **Bước 4**: Mở `DemoQuanLyNhanSu.exe` → dán URL `/exec` → bấm **Nhập file cấu hình đăng nhập Google…** chọn tệp JSON Desktop → bấm **Đăng nhập bằng Google**.
2. Sau khi quản trị viên đăng nhập thành công, vào mục **Quản trị → Tài khoản** để thêm địa chỉ Gmail và vai trò cho các thành viên khác.

---

## 3. Hướng dẫn sử dụng hàng ngày

### Phân quyền tài khoản

| Vai trò | Quyền hạn |
| :--- | :--- |
| **Quản trị viên (`admin`)** | Toàn quyền: quản lý tài khoản, cơ cấu tổ chức & sơ đồ tổ chức, quy tắc tính (gồm biểu thuế TNCN tháng 2026/2020, ngày công chuẩn, trần đóng BHXH), duyệt/từ chối đề xuất, thực hiện trực tiếp mọi nghiệp vụ, chốt công & chốt bảng lương, xem phân bổ chi phí kế toán, tuyển dụng & tiếp nhận nhân viên, xuất báo cáo tổng hợp, dùng Trợ lý AI, xem nhật ký, sao lưu & khôi phục |
| **Chuyên viên nhân sự (`hr`)** | Xem/thêm/nhập/xuất hồ sơ nhân sự, tuyển dụng, xuất Offer Letter & tiếp nhận ứng viên, tổng hợp & nhập bảng chấm công nháp, quản lý người thân (liên hệ khẩn cấp)/tài sản/đào tạo/đánh giá KPI, lập bảng lương nháp, xem phân bổ chi phí kế toán, xuất báo cáo & văn bản, dùng Trợ lý AI; tạo **Đề xuất** (hợp đồng, điều chuyển, nghỉ phép, tăng ca OT, tạm ứng lương, lương, khen thưởng/kỷ luật, nghỉ việc) gửi quản trị viên phê duyệt |
| **Chỉ xem (`viewer`)** | Xem danh sách nhân viên, sơ đồ tổ chức, hợp đồng, quá trình công tác cơ bản và hỏi đáp Trợ lý AI ở phạm vi danh mục công khai; **ẩn hoàn toàn** chấm công, tăng ca, tạm ứng, thông tin lương, bảng lương, quỹ lương, chi phí DN, phép năm, độ hoàn thiện hồ sơ, tài khoản ngân hàng, CCCD, mã số thuế, sổ BHXH, người thân, tài sản, đào tạo, đánh giá, khen thưởng/kỷ luật và tài liệu nội bộ |

### Các thao tác chính

- **Tùy chỉnh tên công ty, logo & Quy tắc tính thuế/lương**: Bấm **⚙ Cài đặt** (góc trên bên phải) để đổi tên phần mềm, tải logo PNG/JPG hoặc chuyển đổi kho **Google / Ngoại tuyến**; vào **Quản trị → Quy tắc tính** để cấu hình *Biểu thuế TNCN tháng (2026 — 5 bậc hoặc 2020 — 7 bậc)*, *Ngày công chuẩn*, *Giờ làm/ngày*, *Trần lương đóng BHXH* và *Phụ cấp ăn trưa miễn thuế*.
- **Thiết lập & dùng Trợ lý Chatbot AI (`Ctrl + I`)**:
  1. Bấm nút **Trợ lý AI** ở góc trên bên phải → mở khung **⚙ Cấu hình API**.
  2. **Miễn phí · Siêu nhanh 1–2s (Groq)**: Chọn **Groq (Miễn phí · Siêu nhanh 1–2s)** → bấm **Lấy Groq Key miễn phí ↗** (không cần thẻ) → dán khóa → giữ `openai/gpt-oss-20b` hoặc `qwen/qwen3.8-27b` → **Lưu cấu hình**.
  3. **Miễn phí · Google Gemini**: Chọn **Google Gemini (Miễn phí · Khuyên dùng)** → bấm **Lấy Gemini Key miễn phí ↗** → giữ model **`gemini-3.5-flash-lite`** và bật **⚡ Trả lời nhanh** → **Lưu cấu hình** (chữ chạy trực tiếp chỉ sau ~1–2 giây).
  4. **OpenAI (ChatGPT) / Anthropic (Claude)**: Chọn nhà cung cấp tương ứng và dán API Key *(lưu ý: API trả phí tách biệt với bản web miễn phí)*.
  5. **AI cục bộ 100% miễn phí & bảo mật tuyệt đối**: Chọn **Tùy chỉnh** → bấm preset **Ollama cục bộ (0đ)** (`http://localhost:11434/v1`, không cần API key) hoặc **OpenRouter (Free)**.
- **Xem báo cáo & Xuất báo cáo tổng hợp**: Tại màn hình **Tổng quan**, bấm **Báo cáo & Thống kê** để xem biểu đồ phân bổ phòng ban, cơ cấu thâm niên/hợp đồng, biến động nhân sự, độ hoàn thiện hồ sơ trung bình, quỹ lương và tổng chi phí nhân sự DN; bấm **↑ Báo cáo tổng hợp** để xuất file Excel **10 trang tính**.
- **Nhập danh sách nhân viên từ Excel**: Vào **Nhân viên → ↓ Nhập Excel → Tải mẫu Excel**, điền danh sách rồi chọn tệp để xem trước và nhập. Các dòng hợp lệ sẽ được nhập ngay; dòng lỗi sẽ được gom vào tệp `Ho-so-can-sua-*.xlsx` để chỉnh sửa nhanh.
- **Xem & xử lý nhanh trên Trung tâm Thông báo (`🔔 99+`)**: Bấm biểu tượng chuông ở góc trên bên phải từ bất kỳ màn hình nào để mở hộp *Thông báo & Nhắc việc*, lọc nhanh theo loại việc (hợp đồng sắp hết hạn, CCCD sắp hết hạn, đơn chờ duyệt, tài sản chưa thu hồi…) và bấm trực tiếp từng dòng để mở ngay hồ sơ nhân sự hoặc mục phê duyệt liên quan.
- **Thực hiện nghiệp vụ, Xuất PDF hồ sơ cá nhân & Trộn văn bản từ Hồ sơ 360°**: Mở hồ sơ một nhân viên (nhấp đúp hoặc nhấn `Enter`) → bấm nút **`Xuất PDF`** trên thanh tiêu đề (hoặc ngay trên ngăn **Xem nhanh** ở danh sách nhân sự) để tạo trực tiếp tệp **Hồ sơ nhân sự cá nhân (.pdf chuẩn A4)** mang tên phần mềm & logo doanh nghiệp; thực hiện nhanh các nghiệp vụ (**Hợp đồng**, **Điều chuyển**, **Đơn nghỉ phép**, **Tăng ca (OT)**, **Tạm ứng lương**, **Điều chỉnh lương**, **Khen thưởng / KL**, **Nghỉ việc**), hoặc bấm **Văn bản ▾** để xuất Giấy xác nhận công tác, Hợp đồng và Quyết định (`.html`/PDF hoặc `.docx`).
- **Chấm công → Tính lương tháng → Phân bổ chi phí Kế toán**:
  1. Vào **Nghiệp vụ → Chấm công**, chọn kỳ (`yyyy-MM`), bấm **Tổng hợp công tự động** (kéo từ Nghỉ phép & Tăng ca đã duyệt) hoặc nhập từ file Excel chấm công mở rộng → kiểm tra/sửa → **Chốt công tháng** → bấm **Chuyển sang Bảng lương**.
  2. Trong **Bảng lương**, chọn kỳ lương và biểu thuế tháng (`2026` hoặc `2020`), bấm **Tính lương tự động** → kiểm tra OT miễn thuế, KPI%, khấu trừ BHXH & thuế TNCN tạm tính, tạm ứng khấu trừ → **Chốt bảng lương** → xuất Excel bảng lương, file chuyển khoản ngân hàng (UNC), in Phiếu lương cá nhân hoặc **In toàn bộ phiếu lương (A4)**.
  3. Chuyển sang **Tab 2 — Phân bổ chi phí & Hạch toán Kế toán** để xuất bảng phân bổ phòng ban kèm bút toán TT200/TT133 cho bộ phận Kế toán.
- **Sao lưu & Khôi phục**:
  - **Sao lưu**: Vào **Quản trị → Sao lưu dữ liệu** để tải tệp `.zip` chứa toàn bộ dữ liệu và tài liệu đính kèm.
  - **Khôi phục (Ngoại tuyến)**: Vào **Quản trị → Khôi phục sao lưu**, chọn tệp `.zip` đã sao lưu. Hệ thống tự động tạo bản dự phòng `before-restore-*.zip` trước khi khôi phục và yêu cầu đăng nhập lại.
  - **Khôi phục (Google)**: Thực hiện qua hàm `restoreGoogleSnapshot` trong trình chỉnh sửa Apps Script (xem chi tiết trong `Google/Setup.gs`).

### Phím tắt hữu ích

| Phím tắt | Chức năng |
| :--- | :--- |
| `Ctrl + K` | Nhảy nhanh vào ô tìm kiếm |
| `Ctrl + N` | Thêm mới bản ghi / hồ sơ ở màn hình hiện tại |
| `Ctrl + I` | Mở Trợ lý Chatbot AI |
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
   - Đóng phần mềm, sau đó nhấp đúp **`Lam-Sach-Du-Lieu.cmd`** (có sẵn trong bộ cài và mã nguồn) và nhập `YES` để xóa sạch toàn bộ thư mục dữ liệu cục bộ (`%LOCALAPPDATA%\DemoQuanLyNhanSu`, bao gồm cả API Key AI đã mã hóa).
3. **Làm sạch thủ công**:
   - Đóng phần mềm → nhấn `Win + R` → nhập `%LOCALAPPDATA%\DemoQuanLyNhanSu` → xóa thư mục này rồi mở lại `DemoQuanLyNhanSu.exe`.

---

## 5. Dành cho nhà phát triển

### Cấu trúc mã nguồn

- `DemoQuanLyNhanSu.slnx` — Solution tổng hợp toàn bộ các dự án và bộ test.
- `Client/` — Ứng dụng giao diện Windows WPF (.NET 10), nhập/xuất Excel & trộn mẫu Word `.docx` (OpenXML thuần), xuất Hồ sơ nhân sự cá nhân PDF chuẩn A4 bằng QuestPDF (`EmployeeProfilePdf.cs`), Trung tâm Thông báo tương tác (`MainWindow.Workspace.cs`), xuất văn bản/Offer Letter/phiếu lương đơn & hàng loạt HTML/PDF, chấm công tháng (`AttendanceWindow.cs`), bảng lương 2 tab — hạch toán chi phí kế toán (`PayrollWindow.cs`), Trợ lý Chatbot AI đa nền tảng (`AiAssistantService.cs`, `AiSettingsStore.cs`, `AiChatWindow.cs`), sơ đồ tổ chức, đồng bộ Google OAuth/Apps Script và host ngoại tuyến nhúng.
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

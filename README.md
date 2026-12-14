# Bảo Lai HR

Phần mềm quản lý nhân sự trên Windows với hai chế độ lưu trữ. **Trực tuyến** dùng Google Sheets và Drive của người dùng. **Ngoại tuyến** dùng SQLite và thư mục tài liệu trên máy. Tên và logo được tùy chỉnh trong **Cài đặt**.

## Tự build EXE trên Windows

1. Tải mã nguồn bằng **Code → Download ZIP** rồi giải nén toàn bộ.
2. Cài **.NET 10 SDK x64**. Bạn có thể dùng [bộ cài của Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0) hoặc chạy lệnh bên dưới.
3. Nhấp đúp **Build-EXE.cmd**. Lần đầu cần Internet để lấy các thư viện từ NuGet.
4. Mở thư mục `dist`. Trong `BaoLai-HR-3.5.0-win-x64`, chạy `BaoLai.HR.exe` hoặc nhấp đúp `Cai-Bao-Lai-HR.cmd` để cài cho tài khoản Windows hiện tại. Tệp `BaoLai-HR-3.5.0-win-x64.zip` là bộ cài để chia sẻ. Máy chỉ chạy EXE đã build có thể mở ứng dụng ngay.

```powershell
winget install --id Microsoft.DotNet.SDK.10 -e
```

Nếu đã mở PowerShell tại thư mục chứa mã nguồn, bạn cũng có thể chạy `./Build-Windows.ps1`. Khi cần dùng nguồn NuGet nội bộ, truyền thêm `-NuGetSource` với địa chỉ nguồn tương ứng.

## Build ngay trên GitHub

1. Trên kho của bạn hoặc bản fork, mở **Actions → Build Windows EXE → Run workflow**. Workflow phải nằm trên nhánh mặc định để hiện nút này. Với kho mới hoặc bản fork, bật Actions nếu GitHub yêu cầu.
2. Mở lượt chạy đã hoàn tất, tìm **Artifacts** và tải `BaoLai-HR-3.5.0-win-x64.zip`.
3. Giải nén và chạy bộ cài theo hướng dẫn ở trên. Để người dùng tải bản đã build từ trang Releases, chủ kho có thể đính kèm ZIP khi tạo Release. [Hướng dẫn chạy workflow của GitHub](https://docs.github.com/actions/managing-workflow-runs/manually-running-a-workflow)

## Kết nối dữ liệu của bạn

- **Google.** Mở [hướng dẫn tự kết nối](THIET-LAP-GOOGLE.html) từ bộ cài đã giải nén hoặc từ thư mục mã nguồn. Dùng bản Apps Script gộp `Google/BaoLaiGoogle.gs` và manifest `Google/appsscript.json` trong bộ cài phát hành. Sau khi tạo kho, kết nối qua URL `/exec` và nhập JSON OAuth loại Desktop. Nếu có danh sách ở Google Sheets, dùng quy trình xuất Excel và nhập hồ sơ trong hướng dẫn.
- **Ngoại tuyến.** Chọn **Dùng ngoại tuyến** hoặc đổi chế độ trong **Cài đặt**. Lần đầu đặt tài khoản cục bộ. Kho trên máy nằm tại `%LOCALAPPDATA%\BaoLaiHR\Offline`. Quản trị viên có thể sao lưu và khôi phục bản sao `.zip` trực tiếp trong mục **Quản trị**.

## Đưa mã nguồn lên GitHub

Giải nén gói mã nguồn và đưa **nội dung bên trong thư mục** lên thư mục gốc của kho GitHub, để `README.md`, `BaoLaiHR.slnx`, `Client`, `Server`, `Google` và `.github` cùng cấp. Đưa cả tệp ẩn `.gitignore` và thư mục `.github` vào lần commit đầu. Tệp ZIP cài đặt dùng cho mục **Releases**.

Mỗi nơi sử dụng tự tạo thông tin kết nối của mình. Giữ JSON OAuth, phiên đăng nhập, tệp cơ sở dữ liệu, bản sao lưu và tài liệu nhân sự riêng trên hệ thống được phép lưu trữ.

## Mã nguồn và kiểm tra

- `BaoLaiHR.slnx` gom toàn bộ dự án `Server`, `Client` và các bộ kiểm tra.
- `Client` chứa giao diện Windows, nhập Excel và kết nối Google.
- `Server` chứa nghiệp vụ và kho SQLite chạy trong ứng dụng khi dùng ngoại tuyến.
- `Google` chứa các mô-đun Apps Script. Lệnh build gộp chúng thành một tệp dùng để triển khai.
- `tests` có các bài kiểm tra với dữ liệu mẫu (chạy tự động qua GitHub Actions CI ở `.github/workflows/ci.yml`):

```powershell
dotnet test tests/ServerTests/ServerTests.csproj
dotnet run --project tests/GoogleSync/GoogleSync.csproj
dotnet run --project tests/GoogleClient/GoogleClient.csproj
node tests/google-setup.mjs
node tests/google-core.mjs
node tests/google-domain.mjs
node tests/google-operations.mjs
```

`ServerTests` chạy được trên cả Linux, macOS và Windows. Các lệnh `GoogleSync`/`GoogleClient` chạy trên Windows; 4 lệnh `node` kiểm tra Apps Script không cần kết nối Google thật.

Giấy phép của thư viện Forge đi kèm tại [Google/FORGE-LICENSE.txt](Google/FORGE-LICENSE.txt).

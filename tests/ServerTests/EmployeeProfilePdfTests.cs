using System.Text;
using System.Text.Json.Nodes;
using BaoLai.Client;
using Xunit;

namespace ServerTests;

public class EmployeeProfilePdfTests
{
    static JsonObject BuildRichDossier() => new()
    {
        ["employee"] = new JsonObject
        {
            ["id"] = "emp-pdf-1",
            ["code"] = "NVCT71185",
            ["name"] = "Bùi Thị Bích Liên",
            ["department"] = "Phòng Hành chính Nhân sự",
            ["position"] = "Trưởng phòng Nhân sự",
            ["managerName"] = "Nguyễn Minh Cường",
            ["level"] = "Quản lý cấp trung",
            ["jobType"] = "Toàn thời gian",
            ["source"] = "Giới thiệu nội bộ",
            ["joinDate"] = "2023-03-15",
            ["tenure"] = "3 năm 9 tháng",
            ["status"] = "Đang làm",
            ["gender"] = "Nữ",
            ["birthDate"] = "1994-08-22",
            ["age"] = "32",
            ["maritalStatus"] = "Đã kết hôn",
            ["children"] = "1",
            ["ethnicity"] = "Kinh",
            ["religion"] = "Không",
            ["nationality"] = "Việt Nam",
            ["idNumber"] = "001194012345",
            ["idDate"] = "2021-05-10",
            ["idExpiryDate"] = "2034-08-22",
            ["taxCode"] = "8098765432",
            ["socialInsuranceNo"] = "0123456789",
            ["healthInsurancePlace"] = "Bệnh viện Đa khoa Xanh Pôn - Hà Nội",
            ["education"] = "Đại học",
            ["school"] = "Đại học Kinh tế Quốc dân",
            ["major"] = "Quản trị Nhân lực",
            ["graduationYear"] = "2016",
            ["classification"] = "Giỏi",
            ["workEmail"] = "lien.btb@pbm.vn",
            ["personalEmail"] = "bichlien94@gmail.com",
            ["phone"] = "0988123456",
            ["address"] = "Số 45 Phố Huế, Quận Hai Bà Trưng, Hà Nội",
            ["bankAccount"] = "19034567890011",
            ["bank"] = "Techcombank - CN Hà Nội",
            ["probationStart"] = "2023-03-15",
            ["probationEnd"] = "2023-05-14",
            ["notes"] = "Nhân sự nòng cốt phụ trách chuẩn hóa quy trình nhân sự & chấm công.",
            ["currentContractNumber"] = "HDLD-2024/015",
            ["contractType"] = "Không xác định thời hạn",
            ["contractEndDate"] = "",
            ["currentSalary"] = "32000000",
            ["salaryEffectiveDate"] = "2026-01-01",
            ["annualLeaveRemaining"] = "9",
            ["annualLeaveQuota"] = "12",
            ["monthOvertimeHours"] = "4",
            ["unreturnedAssetsCount"] = "1",
            ["profileCompleteness"] = "94",
            ["latestReviewRating"] = "Xuất sắc"
        },
        ["contracts"] = new JsonArray
        {
            new JsonObject { ["number"] = "HDLD-2024/015", ["type"] = "Không xác định thời hạn", ["startDate"] = "2024-05-15", ["endDate"] = "", ["baseSalary"] = "22000000", ["state"] = "Đang hiệu lực" },
            new JsonObject { ["number"] = "HDLD-2023/042", ["type"] = "Xác định thời hạn", ["startDate"] = "2023-05-15", ["endDate"] = "2024-05-14", ["baseSalary"] = "18000000", ["state"] = "Đã chấm dứt" }
        },
        ["statuses"] = new JsonArray
        {
            new JsonObject { ["effectiveDate"] = "2025-01-01", ["eventType"] = "Bổ nhiệm", ["status"] = "Đang làm", ["department"] = "Phòng Hành chính Nhân sự", ["position"] = "Trưởng phòng Nhân sự", ["reason"] = "Bổ nhiệm theo QĐ 01/2025" }
        },
        ["salary"] = new JsonArray
        {
            new JsonObject { ["effectiveDate"] = "2026-01-01", ["currentSalary"] = "32000000", ["baseSalary"] = "22000000", ["kpi"] = "7000000", ["allowance"] = "3000000", ["notes"] = "Điều chỉnh định kỳ 2026" }
        },
        ["dependents"] = new JsonArray
        {
            new JsonObject { ["fullName"] = "Nguyễn Minh Anh", ["relationship"] = "Con", ["birthDate"] = "2021-06-10", ["phone"] = "0912000111", ["isEmergencyContact"] = "Có", ["notes"] = "Liên hệ chồng khi khẩn cấp" }
        },
        ["assets"] = new JsonArray
        {
            new JsonObject { ["assetCode"] = "TS-2025-008", ["assetName"] = "Laptop Dell Latitude 7440", ["assignedDate"] = "2025-02-01", ["returnedDate"] = "", ["value"] = "28500000", ["status"] = "Đang sử dụng" }
        },
        ["training"] = new JsonArray
        {
            new JsonObject { ["courseName"] = "Chứng chỉ Quản trị Nhân sự Chuyên nghiệp (SHRM)", ["recordType"] = "Chứng chỉ hành nghề", ["startDate"] = "2025-06-01", ["expiryDate"] = "2028-06-01", ["result"] = "Đạt" }
        },
        ["reviews"] = new JsonArray
        {
            new JsonObject { ["reviewDate"] = "2026-06-30", ["reviewType"] = "Đánh giá định kỳ 6 tháng", ["period"] = "H1/2026", ["score"] = "94", ["kpiCompletion"] = "115", ["rating"] = "Xuất sắc", ["recommendation"] = "Thưởng hiệu suất" }
        },
        ["discipline"] = new JsonArray
        {
            new JsonObject { ["eventDate"] = "2025-12-20", ["recordType"] = "Khen thưởng", ["title"] = "Nhân viên xuất sắc năm 2025", ["measure"] = "Bằng khen & thưởng tiền", ["rewardAmount"] = "5000000", ["number"] = "QD-KT-2025/12" }
        }
    };

    [Fact]
    public void BuildSafeFileName_NormalizesVietnameseNameAndCode()
    {
        var name = EmployeeProfilePdf.BuildSafeFileName(new JsonObject
        {
            ["code"] = "NVCT71185",
            ["name"] = "Bùi Thị Bích Liên (Đà Nẵng)"
        });
        Assert.Equal("Ho-so-NVCT71185-Bui-Thi-Bich-Lien-Da-Nang.pdf", name);
    }

    [Fact]
    public void GeneratePdf_FullPrivilegedAndMinimalAndViewer_ProduceValidPdfs()
    {
        var rich = BuildRichDossier();

        var adminBytes = EmployeeProfilePdf.GenerateBytes(rich, "TEST PBM HRM FREE", privileged: true);
        Assert.True(adminBytes.Length > 5_000, "Admin PDF should have substantial valid content");
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(adminBytes, 0, 5));

        var viewerBytes = EmployeeProfilePdf.GenerateBytes(rich, "TEST PBM HRM FREE", privileged: false);
        Assert.True(viewerBytes.Length > 3_000);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(viewerBytes, 0, 5));
        // Viewer PDF omits salary/legal/satellite sections so it should be noticeably smaller than full admin dossier
        Assert.True(viewerBytes.Length < adminBytes.Length);

        // Minimal employee with zero contracts/history (like newly imported employees) renders cleanly without throwing
        var minimal = new JsonObject
        {
            ["employee"] = new JsonObject
            {
                ["code"] = "NV0001",
                ["name"] = "Đỗ Mỹ Duyên",
                ["department"] = "Kinh doanh",
                ["status"] = "Đang làm"
            }
        };
        var minimalBytes = EmployeeProfilePdf.GenerateBytes(minimal, "TEST PBM HRM FREE", privileged: true);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(minimalBytes, 0, 5));

        // Optional visual preview dump when requested by developer inspection
        if (Environment.GetEnvironmentVariable("QLNS_PDF_PREVIEW_DIR") is { Length: > 0 } previewDir)
        {
            Directory.CreateDirectory(previewDir);
            File.WriteAllBytes(Path.Combine(previewDir, "sample-admin.pdf"), adminBytes);
            var idx = 1;
            foreach (var png in EmployeeProfilePdf.RenderPreviewImages(rich, "TEST PBM HRM FREE", privileged: true))
                File.WriteAllBytes(Path.Combine(previewDir, $"page-{idx++}.png"), png);
        }
    }
}

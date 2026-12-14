using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BaoLai;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace BaoLai.ServerTests;

public sealed class ServerFixture : IAsyncDisposable
{
    public string Root { get; }
    public string LocalKey { get; }
    public WebApplication App { get; }
    public string Address => App.Urls.Single();

    public ServerFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "BaoLai-ServerTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        LocalKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        App = HrService.CreateLocal(Root, LocalKey);
        App.StartAsync().GetAwaiter().GetResult();
    }

    public HttpClient CreateClient(string? bearerToken = null, bool includeLocalKey = true)
    {
        var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(Address)
        };
        if (includeLocalKey) client.DefaultRequestHeaders.Add(HrService.LocalHeader, LocalKey);
        if (!string.IsNullOrEmpty(bearerToken))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        try { await App.StopAsync(); } catch { }
        await App.DisposeAsync();
        try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { }
    }
}

public sealed class ServerIntegrationTests
{
    static async Task<(HttpClient Admin, string Token)> SetupAndLoginAdmin(ServerFixture fx, string user = "admin", string pass = "AdminPass-2026!")
    {
        using var anon = fx.CreateClient();
        var setup = await anon.PostAsJsonAsync("/api/setup", new { username = user, password = pass });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        var login = await anon.PostAsJsonAsync("/api/login", new { username = user, password = pass });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = JsonNode.Parse(await login.Content.ReadAsStringAsync())!.AsObject();
        var token = payload["token"]!.ToString();
        return (fx.CreateClient(token), token);
    }

    [Fact]
    public async Task LocalHeader_Health_Setup_Login_And_RateLimiting_Work()
    {
        await using var fx = new ServerFixture();

        // Missing X-BaoLai-Local header must be rejected with 403
        using var untrusted = fx.CreateClient(includeLocalKey: false);
        var forbidden = await untrusted.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var anon = fx.CreateClient();
        var healthBefore = JsonNode.Parse(await (await anon.GetAsync("/api/health")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal("Demo Quản lý nhân sự", healthBefore["service"]!.ToString());
        Assert.Equal(HrService.ServerVersion, healthBefore["version"]!.ToString());
        Assert.True(healthBefore["needsSetup"]!.GetValue<bool>());

        var (admin, _) = await SetupAndLoginAdmin(fx);
        using (admin)
        {
            var healthAfter = JsonNode.Parse(await (await anon.GetAsync("/api/health")).Content.ReadAsStringAsync())!.AsObject();
            Assert.False(healthAfter["needsSetup"]!.GetValue<bool>());

            // Create a second user to verify rate limit is per username+IP, not global IP lockout
            var createUser = await admin.PostAsJsonAsync("/api/users", new
            {
                username = "hruser",
                password = "HrPassword-2026!",
                role = "hr",
                active = "1"
            });
            Assert.Equal(HttpStatusCode.OK, createUser.StatusCode);

            for (var i = 0; i < 10; i++)
            {
                var bad = await anon.PostAsJsonAsync("/api/login", new { username = "admin", password = "WrongPassword123" });
                Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
            }

            var throttled = await anon.PostAsJsonAsync("/api/login", new { username = "admin", password = "AdminPass-2026!" });
            Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);

            // Other account can still log in cleanly
            var otherLogin = await anon.PostAsJsonAsync("/api/login", new { username = "hruser", password = "HrPassword-2026!" });
            Assert.Equal(HttpStatusCode.OK, otherLogin.StatusCode);
        }
    }

    [Fact]
    public async Task BulkImport_500_Employees_IsFast_Idempotent_And_Atomic()
    {
        await using var fx = new ServerFixture();
        var (admin, _) = await SetupAndLoginAdmin(fx);
        using var _ = admin;

        // Seed organization catalog to exercise ValidateAssignment catalog lookup
        var deptRes = await admin.PostAsJsonAsync("/api/organization/departments", new { code = "OPS", name = "Vận hành", active = true });
        Assert.Equal(HttpStatusCode.OK, deptRes.StatusCode);
        var dept = JsonNode.Parse(await deptRes.Content.ReadAsStringAsync())!.AsObject();

        var posRes = await admin.PostAsJsonAsync("/api/organization/positions", new { code = "SPEC", name = "Chuyên viên", departmentId = dept["id"]!.ToString(), active = true });
        Assert.Equal(HttpStatusCode.OK, posRes.StatusCode);

        var batchId = Guid.NewGuid().ToString();
        var rows = new JsonArray();
        for (var i = 1; i <= 500; i++)
        {
            rows.Add(new JsonObject
            {
                ["code"] = $"NV-{i:0000}",
                ["name"] = $"Nhân viên mẫu {i}",
                ["status"] = i % 5 == 0 ? "Thử việc" : "Đang làm",
                ["department"] = "Vận hành",
                ["position"] = "Chuyên viên"
            });
        }

        var sw = Stopwatch.StartNew();
        var importRes = await admin.PostAsJsonAsync("/api/import", new JsonObject { ["batchId"] = batchId, ["rows"] = rows });
        sw.Stop();
        Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
        var imported = JsonNode.Parse(await importRes.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(500, imported["count"]!.GetValue<int>());
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"500-row import took too long: {sw.Elapsed}");

        // Replay with same batchId returns cached result without duplicating records
        var replayRes = await admin.PostAsJsonAsync("/api/import", new JsonObject { ["batchId"] = batchId, ["rows"] = rows.DeepClone() });
        Assert.Equal(HttpStatusCode.OK, replayRes.StatusCode);

        var allEmployees = JsonNode.Parse(await (await admin.GetAsync("/api/records/employees")).Content.ReadAsStringAsync())!.AsArray();
        Assert.Equal(500, allEmployees.Count);

        // Atomic failure: batch with a duplicate code imports zero rows
        var badBatch = new JsonObject
        {
            ["batchId"] = Guid.NewGuid().ToString(),
            ["rows"] = new JsonArray(
                new JsonObject { ["code"] = "NV-NEW-1", ["name"] = "Hợp lệ", ["status"] = "Đang làm", ["department"] = "Vận hành" },
                new JsonObject { ["code"] = "NV-0001", ["name"] = "Bị trùng", ["status"] = "Đang làm", ["department"] = "Vận hành" })
        };
        var failedImport = await admin.PostAsJsonAsync("/api/import", badBatch);
        Assert.Equal(HttpStatusCode.BadRequest, failedImport.StatusCode);

        var afterFailed = JsonNode.Parse(await (await admin.GetAsync("/api/records/employees")).Content.ReadAsStringAsync())!.AsArray();
        Assert.Equal(500, afterFailed.Count);
    }

    [Fact]
    public async Task Parity_DirectAssignmentIdEdit_IsBlocked_And_WorkflowApproval_Works()
    {
        await using var fx = new ServerFixture();
        var (admin, _) = await SetupAndLoginAdmin(fx);
        using var _ = admin;

        // Create HR & viewer users
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/users", new { username = "hr1", password = "HrPassword-2026!", role = "hr", active = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/users", new { username = "view1", password = "ViewerPass-2026!", role = "viewer", active = "1" })).StatusCode);

        using var anon = fx.CreateClient();
        var hrToken = JsonNode.Parse(await (await anon.PostAsJsonAsync("/api/login", new { username = "hr1", password = "HrPassword-2026!" })).Content.ReadAsStringAsync())!["token"]!.ToString();
        var viewerToken = JsonNode.Parse(await (await anon.PostAsJsonAsync("/api/login", new { username = "view1", password = "ViewerPass-2026!" })).Content.ReadAsStringAsync())!["token"]!.ToString();
        using var hr = fx.CreateClient(hrToken);
        using var viewer = fx.CreateClient(viewerToken);

        // Create employee
        var today = Domain.Today;
        var birthThisMonth = new DateOnly(1995, today.Month, Math.Min(15, DateTime.DaysInMonth(1995, today.Month))).ToString("yyyy-MM-dd");
        var empRes = await admin.PostAsJsonAsync("/api/records/employees", new JsonObject
        {
            ["code"] = "EMP-01",
            ["name"] = "Nguyễn Văn A",
            ["status"] = "Đang làm",
            ["department"] = "Kỹ thuật",
            ["position"] = "Kỹ sư",
            ["birthDate"] = birthThisMonth,
            ["idNumber"] = "012345678901",
            ["bankAccount"] = "9999888877"
        });
        Assert.Equal(HttpStatusCode.OK, empRes.StatusCode);
        var emp = JsonNode.Parse(await empRes.Content.ReadAsStringAsync())!.AsObject();
        var empId = emp["id"]!.ToString();

        // Parity check: attempting to tamper with departmentId directly on employee must be rejected
        var tamper = (JsonObject)emp.DeepClone();
        tamper["departmentId"] = Guid.NewGuid().ToString();
        var tamperRes = await admin.PostAsJsonAsync("/api/records/employees", tamper);
        Assert.Equal(HttpStatusCode.BadRequest, tamperRes.StatusCode);

        // HR cannot directly save salary; must submit approval
        var directSalary = await hr.PostAsJsonAsync("/api/records/salary", new JsonObject
        {
            ["employeeId"] = empId,
            ["effectiveDate"] = today.ToString("yyyy-MM-dd"),
            ["currentSalary"] = "15000000"
        });
        Assert.Equal(HttpStatusCode.Forbidden, directSalary.StatusCode);

        // HR submits a contract + synced salary proposal
        var requestId = Guid.NewGuid().ToString();
        var submitRes = await hr.PostAsJsonAsync("/api/approvals", new JsonObject
        {
            ["operation"] = "contract",
            ["requestId"] = requestId,
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = emp["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["number"] = "HD-2026-01",
                ["type"] = "Xác định thời hạn",
                ["signed"] = "Đã ký",
                ["signedDate"] = today.ToString("yyyy-MM-dd"),
                ["startDate"] = today.ToString("yyyy-MM-dd"),
                ["endDate"] = today.AddDays(30).ToString("yyyy-MM-dd"),
                ["department"] = "Kỹ thuật",
                ["position"] = "Kỹ sư",
                ["syncWork"] = "Có",
                ["syncSalary"] = "Có",
                ["currentSalary"] = "20000000",
                ["baseSalary"] = "14000000",
                ["kpi"] = "4000000",
                ["allowance"] = "2000000"
            }
        });
        Assert.Equal(HttpStatusCode.OK, submitRes.StatusCode);
        var proposal = JsonNode.Parse(await submitRes.Content.ReadAsStringAsync())!.AsObject();

        // Admin approves -> atomically writes contract, status, salary, onboarding tasks
        var approveRes = await admin.PostAsJsonAsync($"/api/approvals/{proposal["id"]}/decision", new JsonObject
        {
            ["version"] = proposal["version"]!.DeepClone(),
            ["decision"] = "approve",
            ["comment"] = "Đồng ý"
        });
        Assert.Equal(HttpStatusCode.OK, approveRes.StatusCode);

        // Verify viewer sees employee without sensitive salary/bank/ID fields
        var viewerEmployees = JsonNode.Parse(await (await viewer.GetAsync("/api/records/employees")).Content.ReadAsStringAsync())!.AsArray();
        var viewerEmp = viewerEmployees.Single()!.AsObject();
        Assert.Null(viewerEmp["currentSalary"]);
        Assert.Null(viewerEmp["bankAccount"]);
        Assert.Null(viewerEmp["idNumber"]);

        // Verify workspace dashboard includes monthly birthdays, expiry warning, and onboarding tasks
        var workspace = JsonNode.Parse(await (await admin.GetAsync("/api/workspace")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(1, workspace["active"]!.GetValue<int>());
        var birthdays = workspace["birthdays"]!.AsArray();
        Assert.Single(birthdays);
        Assert.Equal("EMP-01", birthdays[0]!["code"]!.ToString());
        Assert.Contains(workspace["tasks"]!.AsArray(), t => t!["category"]!.ToString() == "Sắp hết hạn");
        Assert.Equal(4, workspace["openTaskCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Files_MissingDisk404_StreamingBackup_And_OfflineRestore_Work()
    {
        await using var fx = new ServerFixture();
        var (admin, _) = await SetupAndLoginAdmin(fx);
        using var _ = admin;

        var emp = JsonNode.Parse(await (await admin.PostAsJsonAsync("/api/records/employees", new JsonObject
        {
            ["code"] = "FILE-01",
            ["name"] = "Trần Thị B",
            ["status"] = "Đang làm"
        })).Content.ReadAsStringAsync())!.AsObject();
        var empId = emp["id"]!.ToString();

        // Upload attachment
        var pdfBytes = Encoding.UTF8.GetBytes("%PDF-1.4\nBaoLaiHR\n%%EOF");
        using var uploadForm = new MultipartFormDataContent();
        uploadForm.Add(new StringContent(empId), "employeeId");
        uploadForm.Add(new StringContent(""), "recordId");
        uploadForm.Add(new ByteArrayContent(pdfBytes), "file", "hoso.pdf");
        var uploadRes = await admin.PostAsync("/api/files", uploadForm);
        Assert.Equal(HttpStatusCode.OK, uploadRes.StatusCode);
        var uploaded = JsonNode.Parse(await uploadRes.Content.ReadAsStringAsync())!.AsObject();
        var fileId = uploaded["id"]!.ToString();

        // Download attachment matches bytes
        var downloaded = await admin.GetByteArrayAsync($"/api/files/{fileId}");
        Assert.Equal(pdfBytes, downloaded);

        // Take backup zip
        var backupBytes = await admin.GetByteArrayAsync("/api/backup");
        using (var zip = new ZipArchive(new MemoryStream(backupBytes)))
        {
            Assert.NotNull(zip.GetEntry("snapshot.json"));
            Assert.NotNull(zip.GetEntry("files/" + uploaded["stored"]!.ToString()));
        }

        // Simulate a missing file on disk -> GET /api/files/{id} returns 404 (not 500)
        File.Delete(Path.Combine(fx.Root, "files", uploaded["stored"]!.ToString()));
        var missingRes = await admin.GetAsync($"/api/files/{fileId}");
        Assert.Equal(HttpStatusCode.NotFound, missingRes.StatusCode);

        // Add another employee after backup so we can verify restore reverts state
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/records/employees", new JsonObject
        {
            ["code"] = "FILE-02",
            ["name"] = "Phạm Văn C",
            ["status"] = "Đang làm"
        })).StatusCode);

        // Reject corrupt/invalid backup zip cleanly
        using var badRestore = new MultipartFormDataContent();
        using var badZipMs = new MemoryStream();
        using (var z = new ZipArchive(badZipMs, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(z.CreateEntry("snapshot.json").Open()))
            w.Write("{\"format\":999}");
        badRestore.Add(new ByteArrayContent(badZipMs.ToArray()), "file", "bad.zip");
        var badRes = await admin.PostAsync("/api/restore", badRestore);
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);

        // Restore valid backup via /api/restore
        using var goodRestore = new MultipartFormDataContent();
        goodRestore.Add(new ByteArrayContent(backupBytes), "file", "valid-backup.zip");
        var restoreRes = await admin.PostAsync("/api/restore", goodRestore);
        Assert.Equal(HttpStatusCode.OK, restoreRes.StatusCode);
        var restoreInfo = JsonNode.Parse(await restoreRes.Content.ReadAsStringAsync())!.AsObject();
        Assert.True(restoreInfo["ok"]!.GetValue<bool>());
        Assert.True(File.Exists(Path.Combine(fx.Root, restoreInfo["recovery"]!.ToString())));

        // Sessions were cleared on restore; re-login and confirm FILE-02 is gone & hoso.pdf is restored
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/records/employees")).StatusCode);
        using var anon = fx.CreateClient();
        var reLogin = JsonNode.Parse(await (await anon.PostAsJsonAsync("/api/login", new { username = "admin", password = "AdminPass-2026!" })).Content.ReadAsStringAsync())!.AsObject();
        using var admin2 = fx.CreateClient(reLogin["token"]!.ToString());

        var restoredEmployees = JsonNode.Parse(await (await admin2.GetAsync("/api/records/employees")).Content.ReadAsStringAsync())!.AsArray();
        Assert.Single(restoredEmployees);
        Assert.Equal("FILE-01", restoredEmployees[0]!["code"]!.ToString());

        var restoredFile = await admin2.GetByteArrayAsync($"/api/files/{fileId}");
        Assert.Equal(pdfBytes, restoredFile);
    }

    [Fact]
    public async Task AmisHrm_Tenure_Analytics_PayrollPrivacy_And_Rewards_Work()
    {
        await using var fx = new ServerFixture();
        var (admin, _) = await SetupAndLoginAdmin(fx);
        using var _ = admin;

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/users", new { username = "view2", password = "ViewerPass-2026!", role = "viewer", active = "1" })).StatusCode);
        using var anon = fx.CreateClient();
        var viewerToken = JsonNode.Parse(await (await anon.PostAsJsonAsync("/api/login", new { username = "view2", password = "ViewerPass-2026!" })).Content.ReadAsStringAsync())!["token"]!.ToString();
        using var viewer = fx.CreateClient(viewerToken);

        var today = Domain.Today;
        var joinTwoYearsAgo = today.AddYears(-2).AddMonths(-1).ToString("yyyy-MM-dd");
        var empRes = await admin.PostAsJsonAsync("/api/records/employees", new JsonObject
        {
            ["code"] = "AMIS-01",
            ["name"] = "Lê Thị Lan",
            ["gender"] = "Nữ",
            ["status"] = "Đang làm",
            ["department"] = "Nhân sự",
            ["position"] = "Chuyên viên",
            ["joinDate"] = joinTwoYearsAgo
        });
        Assert.Equal(HttpStatusCode.OK, empRes.StatusCode);
        var emp = JsonNode.Parse(await empRes.Content.ReadAsStringAsync())!.AsObject();
        var empId = emp["id"]!.ToString();

        // Tenure is computed on read
        Assert.False(string.IsNullOrWhiteSpace(emp["tenure"]?.ToString()));
        Assert.Contains("năm", emp["tenure"]!.ToString());
        Assert.True(emp["tenureDays"]!.GetValue<int>() >= 700);

        // Add contract + salary via workflow
        var contractRes = await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "contract",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = emp["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["number"] = "HDLD-2026-AMIS01",
                ["type"] = "Không xác định thời hạn",
                ["signed"] = "Đã ký",
                ["signedDate"] = joinTwoYearsAgo,
                ["startDate"] = joinTwoYearsAgo,
                ["department"] = "Nhân sự",
                ["position"] = "Chuyên viên",
                ["syncWork"] = "Có",
                ["syncSalary"] = "Có",
                ["currentSalary"] = "25000000"
            }
        });
        Assert.Equal(HttpStatusCode.OK, contractRes.StatusCode);

        // Add a Khen thưởng record (with Chờ quyết định status) -> must NOT raise a discipline reminder
        var freshEmp = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        var rewardRes = await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "discipline",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = freshEmp["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["recordType"] = "Khen thưởng",
                ["eventDate"] = today.ToString("yyyy-MM-dd"),
                ["title"] = "Nhân viên xuất sắc quý",
                ["number"] = "QDKT-2026-AMIS01",
                ["rewardAmount"] = "3000000",
                ["caseStatus"] = "Chờ quyết định"
            }
        });
        Assert.Equal(HttpStatusCode.OK, rewardRes.StatusCode);

        // Add a new hire joined this month
        var newHireRes = await admin.PostAsJsonAsync("/api/records/employees", new JsonObject
        {
            ["code"] = "AMIS-02",
            ["name"] = "Ngô Văn Mới",
            ["gender"] = "Nam",
            ["status"] = "Thử việc",
            ["department"] = "Kỹ thuật",
            ["joinDate"] = new DateOnly(today.Year, today.Month, 1).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.OK, newHireRes.StatusCode);

        // Verify AMIS Executive Dashboard for admin
        var adminDash = JsonNode.Parse(await (await admin.GetAsync("/api/workspace")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(1, adminDash["newHiresThisMonth"]!.GetValue<int>());
        Assert.Equal(25000000m, adminDash["totalPayroll"]!.GetValue<decimal>());
        Assert.NotEmpty(adminDash["tenureGroups"]!.AsArray());
        Assert.NotEmpty(adminDash["contractTypes"]!.AsArray());
        Assert.NotEmpty(adminDash["genderBreakdown"]!.AsArray());
        Assert.DoesNotContain(adminDash["tasks"]!.AsArray(), t => t!["category"]!.ToString() == "Kỷ luật cần xử lý");

        // Verify viewer dashboard hides totalPayroll
        var viewerDash = JsonNode.Parse(await (await viewer.GetAsync("/api/workspace")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Null(viewerDash["totalPayroll"]);
    }
}

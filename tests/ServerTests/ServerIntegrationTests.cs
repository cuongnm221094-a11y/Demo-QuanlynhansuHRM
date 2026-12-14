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

    [Fact]
    public async Task EmployeeCoreV4_AllSatelliteModules_Payroll_CandidateConvert_OrgChart_And_ViewerPrivacy_Work()
    {
        await using var fx = new ServerFixture();
        var (admin, _) = await SetupAndLoginAdmin(fx);
        using var _ = admin;

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/users", new { username = "hr4", password = "HrPassword-2026!", role = "hr", active = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/users", new { username = "view4", password = "ViewerPass-2026!", role = "viewer", active = "1" })).StatusCode);

        using var anon = fx.CreateClient();
        var hrToken = JsonNode.Parse(await (await anon.PostAsJsonAsync("/api/login", new { username = "hr4", password = "HrPassword-2026!" })).Content.ReadAsStringAsync())!["token"]!.ToString();
        var viewerToken = JsonNode.Parse(await (await anon.PostAsJsonAsync("/api/login", new { username = "view4", password = "ViewerPass-2026!" })).Content.ReadAsStringAsync())!["token"]!.ToString();
        using var hr = fx.CreateClient(hrToken);
        using var viewer = fx.CreateClient(viewerToken);

        var today = Domain.Today;
        var period = today.ToString("yyyy-MM");
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        // 1. Manager & Department Org Chart
        var mgrRes = await admin.PostAsJsonAsync("/api/records/employees", new JsonObject
        {
            ["code"] = "V4-MGR",
            ["name"] = "Trần Quản Lý",
            ["status"] = "Đang làm",
            ["department"] = "Kỹ thuật",
            ["position"] = "Trưởng phòng",
            ["joinDate"] = today.AddYears(-6).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.OK, mgrRes.StatusCode);
        var mgr = JsonNode.Parse(await mgrRes.Content.ReadAsStringAsync())!.AsObject();
        var mgrId = mgr["id"]!.ToString();

        // Self-manager must be rejected
        var selfMgr = (JsonObject)mgr.DeepClone();
        selfMgr["managerId"] = mgrId;
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/records/employees", selfMgr)).StatusCode);

        // Create department with managerId
        var deptRes = await admin.PostAsJsonAsync("/api/organization/departments", new JsonObject
        {
            ["code"] = "TECH",
            ["name"] = "Kỹ thuật",
            ["managerId"] = mgrId,
            ["active"] = true
        });
        Assert.Equal(HttpStatusCode.OK, deptRes.StatusCode);

        // 2. Core employee with managerId, CCCD expiring soon, BHXH number
        var empRes = await admin.PostAsJsonAsync("/api/records/employees", new JsonObject
        {
            ["code"] = "V4-001",
            ["name"] = "Nguyễn Nhân Viên",
            ["gender"] = "Nam",
            ["birthDate"] = "1994-05-10",
            ["status"] = "Đang làm",
            ["department"] = "Kỹ thuật",
            ["position"] = "Kỹ sư chính",
            ["managerId"] = mgrId,
            ["joinDate"] = today.AddYears(-6).ToString("yyyy-MM-dd"),
            ["idNumber"] = "001094012345",
            ["idExpiryDate"] = today.AddDays(20).ToString("yyyy-MM-dd"),
            ["socialInsuranceNo"] = "7912345678",
            ["healthInsurancePlace"] = "BV Chợ Rẫy",
            ["phone"] = "0901234567",
            ["workEmail"] = "nv@example.test",
            ["bankAccount"] = "1234567890",
            ["bank"] = "Vietcombank"
        });
        Assert.Equal(HttpStatusCode.OK, empRes.StatusCode);
        var emp = JsonNode.Parse(await empRes.Content.ReadAsStringAsync())!.AsObject();
        var empId = emp["id"]!.ToString();
        Assert.Equal("V4-MGR — Trần Quản Lý", emp["managerName"]!.ToString());
        Assert.Equal(69, emp["profileCompleteness"]!.GetValue<int>()); // 11/16 checkpoints filled before contract/docs
        // 6 years seniority -> 12 + 1 = 13 annual leave days
        Assert.Equal(13m, emp["annualLeaveQuota"]!.GetValue<decimal>());

        // Verify Org Chart endpoint returns managerName and employees
        var org = JsonNode.Parse(await (await viewer.GetAsync("/api/organization")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Contains(org["departments"]!.AsArray(), d => d!["code"]!.ToString() == "TECH" && d["managerName"]!.ToString().Contains("Trần Quản Lý"));
        Assert.Contains(org["employees"]!.AsArray(), e => e!["id"]!.ToString() == empId && e["managerId"]!.ToString() == mgrId);

        // Sign active contract with insuranceSalary = 20M and currentSalary = 30M
        var ctRes = await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "contract",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = emp["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["number"] = "HDLD-V4-001",
                ["type"] = "Không xác định thời hạn",
                ["signed"] = "Đã ký",
                ["signedDate"] = today.AddYears(-1).ToString("yyyy-MM-dd"),
                ["startDate"] = today.AddYears(-1).ToString("yyyy-MM-dd"),
                ["department"] = "Kỹ thuật",
                ["position"] = "Kỹ sư chính",
                ["insuranceSalary"] = "20000000",
                ["syncWork"] = "Có",
                ["syncSalary"] = "Có",
                ["currentSalary"] = "30000000",
                ["baseSalary"] = "20000000",
                ["kpi"] = "6000000",
                ["allowance"] = "4000000"
            }
        });
        Assert.Equal(HttpStatusCode.OK, ctRes.StatusCode);

        // 3. Tax dependent (expiring in 20 days -> triggers alert & reduces PIT)
        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsJsonAsync("/api/records/dependents", new JsonObject
        {
            ["employeeId"] = empId,
            ["fullName"] = "Nguyễn Bé Con",
            ["relationship"] = "Con",
            ["isTaxDependent"] = "Có",
            ["deductionStart"] = today.AddYears(-1).ToString("yyyy-MM-dd"),
            ["deductionEnd"] = today.AddDays(20).ToString("yyyy-MM-dd")
        })).StatusCode);

        // 4. Leave workflow (HR blocked from direct write -> submits approval -> Admin approves; over-quota rejected)
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/records/leaves", new JsonObject
        {
            ["employeeId"] = empId,
            ["leaveType"] = "Phép năm",
            ["startDate"] = monthStart.ToString("yyyy-MM-dd"),
            ["endDate"] = monthStart.AddDays(1).ToString("yyyy-MM-dd"),
            ["days"] = "2"
        })).StatusCode);

        var empBeforeLeave = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        var leaveProposalRes = await hr.PostAsJsonAsync("/api/approvals", new JsonObject
        {
            ["operation"] = "leaveRequest",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empBeforeLeave["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["leaveType"] = "Phép năm",
                ["startDate"] = monthStart.ToString("yyyy-MM-dd"),
                ["endDate"] = monthStart.AddDays(1).ToString("yyyy-MM-dd"),
                ["days"] = "2",
                ["paid"] = "Có",
                ["reason"] = "Việc gia đình"
            }
        });
        Assert.Equal(HttpStatusCode.OK, leaveProposalRes.StatusCode);
        var leaveProposal = JsonNode.Parse(await leaveProposalRes.Content.ReadAsStringAsync())!.AsObject();

        // Approve paid leave
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/approvals/{leaveProposal["id"]}/decision", new JsonObject
        {
            ["version"] = leaveProposal["version"]!.DeepClone(),
            ["decision"] = "approve",
            ["comment"] = "Duyệt phép"
        })).StatusCode);

        // Over-quota annual leave (> remaining 11 days) must fail
        var empAfterLeave = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        Assert.Equal(2m, empAfterLeave["annualLeaveUsed"]!.GetValue<decimal>());
        Assert.Equal(11m, empAfterLeave["annualLeaveRemaining"]!.GetValue<decimal>());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "leaveRequest",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empAfterLeave["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["leaveType"] = "Phép năm",
                ["startDate"] = monthStart.AddDays(10).ToString("yyyy-MM-dd"),
                ["endDate"] = monthStart.AddDays(25).ToString("yyyy-MM-dd"),
                ["days"] = "15",
                ["paid"] = "Có"
            }
        })).StatusCode);

        // Add 2 unpaid leave days + 2,000,000 reward in the current month for Payroll verification
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "leaveRequest",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empAfterLeave["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["leaveType"] = "Nghỉ không lương",
                ["startDate"] = monthStart.AddDays(5).ToString("yyyy-MM-dd"),
                ["endDate"] = monthStart.AddDays(6).ToString("yyyy-MM-dd"),
                ["days"] = "2",
                ["paid"] = "Không",
                ["reason"] = "Việc cá nhân"
            }
        })).StatusCode);

        var empBeforeReward = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "discipline",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empBeforeReward["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["recordType"] = "Khen thưởng",
                ["eventDate"] = monthStart.AddDays(3).ToString("yyyy-MM-dd"),
                ["title"] = "Thưởng sáng kiến",
                ["rewardAmount"] = "2000000",
                ["caseStatus"] = "Đã hoàn tất"
            }
        })).StatusCode);

        // 5. Insurance (pending), Training (expiring certificate), Review, Asset
        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsJsonAsync("/api/records/insurance", new JsonObject
        {
            ["employeeId"] = empId,
            ["eventType"] = "Báo tăng",
            ["effectiveDate"] = monthStart.ToString("yyyy-MM-dd"),
            ["insuranceSalary"] = "20000000",
            ["status"] = "Chờ thực hiện"
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsJsonAsync("/api/records/training", new JsonObject
        {
            ["employeeId"] = empId,
            ["courseName"] = "Chứng chỉ An toàn lao động",
            ["recordType"] = "Chứng chỉ hành nghề",
            ["startDate"] = today.AddYears(-1).ToString("yyyy-MM-dd"),
            ["expiryDate"] = today.AddDays(15).ToString("yyyy-MM-dd"),
            ["result"] = "Đạt"
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsJsonAsync("/api/records/reviews", new JsonObject
        {
            ["employeeId"] = empId,
            ["reviewType"] = "Đánh giá định kỳ 6 tháng",
            ["period"] = $"H2/{today.Year}",
            ["reviewDate"] = today.ToString("yyyy-MM-dd"),
            ["score"] = "92",
            ["rating"] = "Xuất sắc"
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsJsonAsync("/api/records/assets", new JsonObject
        {
            ["employeeId"] = empId,
            ["assetCode"] = "TS-2026-001",
            ["assetName"] = "Laptop ThinkPad X1",
            ["assignedDate"] = today.AddMonths(-6).ToString("yyyy-MM-dd"),
            ["status"] = "Đang sử dụng",
            ["value"] = "35000000"
        })).StatusCode);

        // 6. Candidate creation + 1-click conversion into Employee + 4 Onboarding tasks
        var candRes = await hr.PostAsJsonAsync("/api/records/candidates", new JsonObject
        {
            ["fullName"] = "Phạm Ứng Viên",
            ["gender"] = "Nữ",
            ["phone"] = "0988777666",
            ["email"] = "uv@example.test",
            ["department"] = "Kỹ thuật",
            ["position"] = "Kỹ sư kiểm thử",
            ["appliedDate"] = today.ToString("yyyy-MM-dd"),
            ["stage"] = "Đề nghị nhận việc"
        });
        Assert.Equal(HttpStatusCode.OK, candRes.StatusCode);
        var cand = JsonNode.Parse(await candRes.Content.ReadAsStringAsync())!.AsObject();
        var candId = cand["id"]!.ToString();

        var convRes = await hr.PostAsJsonAsync($"/api/candidates/{candId}/convert", new JsonObject
        {
            ["code"] = "V4-NEW",
            ["joinDate"] = today.ToString("yyyy-MM-dd"),
            ["status"] = "Thử việc"
        });
        Assert.Equal(HttpStatusCode.OK, convRes.StatusCode);
        var conv = JsonNode.Parse(await convRes.Content.ReadAsStringAsync())!.AsObject();
        var newEmpId = conv["employee"]!["id"]!.ToString();
        Assert.Equal("Đã nhận việc", conv["candidate"]!["stage"]!.ToString());
        Assert.Equal(newEmpId, conv["candidate"]!["convertedEmployeeId"]!.ToString());
        var newEmpDossier = JsonNode.Parse(await (await hr.GetAsync($"/api/employees/{newEmpId}/dossier")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(4, newEmpDossier["tasks"]!.AsArray().Count);

        // Duplicate conversion must return 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await hr.PostAsJsonAsync($"/api/candidates/{candId}/convert", new JsonObject { ["code"] = "V4-DUP" })).StatusCode);

        // 7. Payroll generation -> verify VN insurance (10.5% / 21.5%) + 7-bracket PIT + dependents + leave + reward
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/payroll?period={period}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/payroll/generate", new JsonObject { ["period"] = period })).StatusCode);

        var genRes = await admin.PostAsJsonAsync("/api/payroll/generate", new JsonObject
        {
            ["period"] = period,
            ["standardDays"] = 26
        });
        Assert.Equal(HttpStatusCode.OK, genRes.StatusCode);
        var gen = JsonNode.Parse(await genRes.Content.ReadAsStringAsync())!.AsObject();
        var empPay = gen["rows"]!.AsArray().OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == empId);
        Assert.Equal("22", empPay["workedDays"]!.ToString());
        Assert.Equal("2", empPay["paidLeaveDays"]!.ToString());
        Assert.Equal("2", empPay["unpaidLeaveDays"]!.ToString());
        var expectedGross = Math.Round(30_000_000m * (24m / 26m) + 2_000_000m, 0, MidpointRounding.AwayFromZero);
        Assert.Equal(expectedGross.ToString(), empPay["grossSalary"]!.ToString());
        Assert.Equal("1600000", empPay["bhxhEmployee"]!.ToString());
        Assert.Equal("300000", empPay["bhytEmployee"]!.ToString());
        Assert.Equal("200000", empPay["bhtnEmployee"]!.ToString());
        Assert.Equal("4300000", empPay["insuranceEmployer"]!.ToString());
        Assert.Equal(1, empPay["dependentCount"]!.GetValue<int>());
        var expectedTaxable = Math.Max(0m, expectedGross - 2_100_000m - (15_500_000m + 6_200_000m));
        var expectedPit = Domain.CalculateVietnamesePitTax(expectedTaxable, "2026");
        Assert.Equal("2026", empPay["taxRegime"]!.ToString());
        Assert.Equal(expectedPit.ToString(), empPay["pitTax"]!.ToString());
        Assert.Equal((expectedGross - 2_100_000m - expectedPit).ToString(), empPay["netSalary"]!.ToString());
        Assert.Equal((expectedGross + 4_300_000m).ToString(), empPay["employerTotalCost"]!.ToString());

        // Probation employee is exempt from social insurance
        var probPay = gen["rows"]!.AsArray().OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == newEmpId);
        Assert.Equal("0", probPay["bhxhEmployee"]!.ToString());

        // Attendance override works on draft payroll
        var attRes = await admin.PostAsJsonAsync("/api/payroll/generate", new JsonObject
        {
            ["period"] = period,
            ["standardDays"] = 26,
            ["attendance"] = new JsonObject
            {
                ["V4-001"] = new JsonObject { ["workedDays"] = 24, ["bonus"] = 500000 }
            }
        });
        Assert.Equal(HttpStatusCode.OK, attRes.StatusCode);
        var empPay2 = JsonNode.Parse(await attRes.Content.ReadAsStringAsync())!["rows"]!.AsArray().OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == empId);
        Assert.Equal("24", empPay2["workedDays"]!.ToString());
        Assert.Equal("2500000", empPay2["bonus"]!.ToString());

        // Lock payroll -> prevents regeneration and direct edits
        var lockRes = await admin.PostAsJsonAsync("/api/payroll/lock", new JsonObject { ["period"] = period, ["status"] = "Đã chốt" });
        Assert.Equal(HttpStatusCode.OK, lockRes.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/payroll/generate", new JsonObject { ["period"] = period })).StatusCode);

        var lockedRows = JsonNode.Parse(await (await admin.GetAsync($"/api/payroll?period={period}")).Content.ReadAsStringAsync())!.AsArray();
        var lockedOne = (JsonObject)lockedRows.OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == empId).DeepClone();
        lockedOne["bonus"] = "9999999";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/records/payroll", lockedOne)).StatusCode);

        // Active-employee smart alerts (before resignation)
        var activeDash = JsonNode.Parse(await (await admin.GetAsync("/api/workspace")).Content.ReadAsStringAsync())!.AsObject();
        var activeAlerts = activeDash["tasks"]!.AsArray().Select(t => t!["category"]!.ToString()).ToHashSet();
        Assert.Contains("CCCD sắp hết hạn", activeAlerts);
        Assert.Contains("BHXH cần xử lý", activeAlerts);
        Assert.Contains("Phụ thuộc sắp hết hạn", activeAlerts);
        Assert.Contains("Chứng chỉ sắp hết hạn", activeAlerts);

        // 8. Resignation with unreturned asset & no BHXH Báo giảm -> creates asset recovery task + offboarding alerts
        var empBeforeQuit = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "leave",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empBeforeQuit["version"]!.DeepClone(),
            ["data"] = new JsonObject { ["effectiveDate"] = today.ToString("yyyy-MM-dd"), ["reason"] = "Nghỉ theo nguyện vọng", ["closeContracts"] = "Có" }
        })).StatusCode);

        var quitDossier = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!.AsObject();
        var offTasks = quitDossier["tasks"]!.AsArray().OfType<JsonObject>().Where(t => t["type"]!.ToString() == "offboarding").ToList();
        Assert.Equal(5, offTasks.Count); // 4 standard + 1 asset recovery task
        Assert.Contains(offTasks, t => t["title"]!.ToString().Contains("Thu hồi tài sản") && t["title"]!.ToString().Contains("TS-2026-001"));
        Assert.Single(quitDossier["dependents"]!.AsArray());
        Assert.Equal(2, quitDossier["leaves"]!.AsArray().Count);
        Assert.Single(quitDossier["assets"]!.AsArray());
        Assert.Single(quitDossier["insurance"]!.AsArray());
        Assert.Single(quitDossier["training"]!.AsArray());
        Assert.Single(quitDossier["reviews"]!.AsArray());

        var dash = JsonNode.Parse(await (await admin.GetAsync("/api/workspace")).Content.ReadAsStringAsync())!.AsObject();
        var alertCategories = dash["tasks"]!.AsArray().Select(t => t!["category"]!.ToString()).ToHashSet();
        Assert.Contains("Tài sản chưa thu hồi", alertCategories);
        Assert.Contains("Cần báo giảm BHXH", alertCategories);

        // 9. Strict viewer privacy across all new fields, dossier sections, and satellite endpoints
        foreach (var restrictedKind in new[] { "dependents", "leaves", "attendance", "overtime", "advances", "assets", "insurance", "training", "reviews", "payroll", "candidates" })
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/records/{restrictedKind}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/attendance?period={period}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/payroll/annual-tax?year={today.Year}")).StatusCode);

        var viewerEmp = JsonNode.Parse(await (await viewer.GetAsync("/api/records/employees")).Content.ReadAsStringAsync())!
            .AsArray().OfType<JsonObject>().Single(e => e["id"]!.ToString() == empId);
        Assert.Null(viewerEmp["profileCompleteness"]);
        Assert.Null(viewerEmp["annualLeaveQuota"]);
        Assert.Null(viewerEmp["dependentCount"]);
        Assert.Null(viewerEmp["unreturnedAssetsCount"]);
        Assert.Null(viewerEmp["monthOvertimeHours"]);
        Assert.Null(viewerEmp["pendingAdvanceAmount"]);
        Assert.Null(viewerEmp["latestReviewRating"]);
        Assert.Null(viewerEmp["socialInsuranceNo"]);
        Assert.Null(viewerEmp["idExpiryDate"]);

        var viewerDossier = JsonNode.Parse(await (await viewer.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Null(viewerDossier["dependents"]);
        Assert.Null(viewerDossier["leaves"]);
        Assert.Null(viewerDossier["attendance"]);
        Assert.Null(viewerDossier["overtime"]);
        Assert.Null(viewerDossier["advances"]);
        Assert.Null(viewerDossier["assets"]);
        Assert.Null(viewerDossier["insurance"]);
        Assert.Null(viewerDossier["training"]);
        Assert.Null(viewerDossier["reviews"]);
    }

    [Fact]
    public async Task V5Modules_Attendance_Overtime_Advances_KpiPayroll_Tax2026_AnnualSettlement_WorkEndToEnd()
    {
        await using var fx = new ServerFixture();
        var (admin, _) = await SetupAndLoginAdmin(fx);
        using var _ = admin;

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/users", new { username = "v5hr", password = "StrongHrPass123!", role = "hr", active = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/users", new { username = "v5viewer", password = "StrongViewerPass123!", role = "viewer", active = "1" })).StatusCode);

        using var anon = fx.CreateClient();
        var hrToken = JsonNode.Parse(await (await anon.PostAsJsonAsync("/api/login", new { username = "v5hr", password = "StrongHrPass123!" })).Content.ReadAsStringAsync())!["token"]!.ToString();
        var viewerToken = JsonNode.Parse(await (await anon.PostAsJsonAsync("/api/login", new { username = "v5viewer", password = "StrongViewerPass123!" })).Content.ReadAsStringAsync())!["token"]!.ToString();
        using var hr = fx.CreateClient(hrToken);
        using var viewer = fx.CreateClient(viewerToken);

        var today = Domain.Today;
        var period = today.ToString("yyyy-MM");
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        // 1. Configure 2026 tax & payroll rules (5-bracket 15.5M/6.2M, insurance cap 46.8M, lunch exempt 730k)
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/rules", new JsonObject
        {
            ["warningDays"] = 60,
            ["probationDays"] = 60,
            ["kpiRate"] = 0.3,
            ["termMode"] = "fixed",
            ["taxRegime"] = "2026",
            ["standardWorkDays"] = 26,
            ["workHoursPerDay"] = 8,
            ["insuranceCap"] = 46_800_000,
            ["lunchAllowanceExempt"] = 730_000
        })).StatusCode);

        // 2. Candidate with offerSalary -> 1-click conversion creates Employee + initial Salary + 4 Onboarding tasks
        var candRes = await hr.PostAsJsonAsync("/api/records/candidates", new JsonObject
        {
            ["fullName"] = "Nguyễn Offer Khởi Điểm",
            ["department"] = "Kinh doanh",
            ["position"] = "Chuyên viên KD",
            ["appliedDate"] = monthStart.ToString("yyyy-MM-dd"),
            ["stage"] = "Đề nghị nhận việc",
            ["interviewScore"] = "88",
            ["offerSalary"] = "20000000",
            ["expectedJoinDate"] = monthStart.ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.OK, candRes.StatusCode);
        var candId = JsonNode.Parse(await candRes.Content.ReadAsStringAsync())!["id"]!.ToString();

        var convRes = await hr.PostAsJsonAsync($"/api/candidates/{candId}/convert", new JsonObject
        {
            ["code"] = "V5-OFFER",
            ["joinDate"] = monthStart.ToString("yyyy-MM-dd"),
            ["status"] = "Thử việc"
        });
        Assert.Equal(HttpStatusCode.OK, convRes.StatusCode);
        var offerEmpId = JsonNode.Parse(await convRes.Content.ReadAsStringAsync())!["employee"]!["id"]!.ToString();
        var offerDossier = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{offerEmpId}/dossier")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Single(offerDossier["salary"]!.AsArray());
        Assert.Equal("20000000", offerDossier["salary"]![0]!["currentSalary"]!.ToString());

        // Add low-rating review to offerEmp to verify performance/attrition risk alert
        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsJsonAsync("/api/records/reviews", new JsonObject
        {
            ["employeeId"] = offerEmpId,
            ["reviewType"] = "Đánh giá thử việc",
            ["period"] = period,
            ["reviewDate"] = today.ToString("yyyy-MM-dd"),
            ["selfScore"] = "60",
            ["managerScore"] = "50",
            ["score"] = "53",
            ["kpiCompletion"] = "70",
            ["rating"] = "Cần cải thiện"
        })).StatusCode);

        // 3. Senior employee earning 60M (base 50M > 46.8M insurance cap, kpi 8M, allowance 2M) + 1 tax dependent
        var emp = JsonNode.Parse(await (await admin.PostAsJsonAsync("/api/records/employees", new JsonObject
        {
            ["code"] = "V5-001",
            ["name"] = "Trần Minh Lương",
            ["department"] = "Kỹ thuật",
            ["position"] = "Trưởng phòng Kỹ thuật",
            ["status"] = "Đang làm",
            ["joinDate"] = "2021-01-01",
            ["taxCode"] = "8012345678",
            ["idNumber"] = "001090001234",
            ["bankAccount"] = "9988776655",
            ["bank"] = "Vietcombank"
        })).Content.ReadAsStringAsync())!.AsObject();
        var empId = emp["id"]!.ToString();

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "contract",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = emp["version"]!.DeepClone(),
            ["data"] = new JsonObject
            {
                ["number"] = "V5-HD01",
                ["type"] = "Không xác định thời hạn",
                ["signed"] = "Đã ký",
                ["signedDate"] = "2024-01-01",
                ["startDate"] = "2024-01-01",
                ["department"] = "Kỹ thuật",
                ["position"] = "Trưởng phòng Kỹ thuật",
                ["insuranceSalary"] = "50000000",
                ["syncWork"] = "Có",
                ["syncSalary"] = "Có",
                ["currentSalary"] = "60000000",
                ["baseSalary"] = "50000000",
                ["kpi"] = "8000000",
                ["allowance"] = "2000000"
            }
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsJsonAsync("/api/records/dependents", new JsonObject
        {
            ["employeeId"] = empId,
            ["fullName"] = "Trần Gia Bảo",
            ["relationship"] = "Con",
            ["isTaxDependent"] = "Có",
            ["deductionStart"] = "2024-01-01"
        })).StatusCode);

        // 4. Overtime 2-layer approval + 60h/month statutory cap
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/records/overtime", new JsonObject
        {
            ["employeeId"] = empId, ["workDate"] = monthStart.ToString("yyyy-MM-dd"), ["otType"] = "Ngày thường (150%)", ["hours"] = "4"
        })).StatusCode);

        var empNow = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        var otProp1 = JsonNode.Parse(await (await hr.PostAsJsonAsync("/api/approvals", new JsonObject
        {
            ["operation"] = "overtimeRequest",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empNow["version"]!.DeepClone(),
            ["data"] = new JsonObject { ["workDate"] = monthStart.ToString("yyyy-MM-dd"), ["otType"] = "Ngày thường (150%)", ["hours"] = "4", ["reason"] = "Triển khai phát hành" }
        })).Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/approvals/{otProp1["id"]}/decision", new JsonObject
        {
            ["version"] = otProp1["version"]!.DeepClone(), ["decision"] = "approve", ["comment"] = "Duyệt OT 150%"
        })).StatusCode);

        empNow = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "overtimeRequest",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empNow["version"]!.DeepClone(),
            ["data"] = new JsonObject { ["workDate"] = monthStart.AddDays(1).ToString("yyyy-MM-dd"), ["otType"] = "Ngày nghỉ tuần (200%)", ["hours"] = "2", ["reason"] = "Bảo trì cuối tuần" }
        })).StatusCode);

        // Over 60h/month cap (already 6h -> +55h = 61h) must be rejected with 400
        empNow = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "overtimeRequest",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empNow["version"]!.DeepClone(),
            ["data"] = new JsonObject { ["workDate"] = monthStart.AddDays(2).ToString("yyyy-MM-dd"), ["otType"] = "Ngày thường (150%)", ["hours"] = "55", ["reason"] = "Vượt trần 60h" }
        })).StatusCode);

        // 5. Salary Advance 2-layer approval + monthly salary ceiling guard
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/records/advances", new JsonObject
        {
            ["employeeId"] = empId, ["requestDate"] = monthStart.ToString("yyyy-MM-dd"), ["deductPeriod"] = period, ["amount"] = "5000000"
        })).StatusCode);

        // Exceeding 60M salary must fail
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["operation"] = "advanceRequest",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empNow["version"]!.DeepClone(),
            ["data"] = new JsonObject { ["requestDate"] = monthStart.ToString("yyyy-MM-dd"), ["deductPeriod"] = period, ["amount"] = "65000000", ["reason"] = "Vượt trần lương" }
        })).StatusCode);

        var advProp = JsonNode.Parse(await (await hr.PostAsJsonAsync("/api/approvals", new JsonObject
        {
            ["operation"] = "advanceRequest",
            ["requestId"] = Guid.NewGuid().ToString(),
            ["employeeId"] = empId,
            ["expectedEmployeeVersion"] = empNow["version"]!.DeepClone(),
            ["data"] = new JsonObject { ["requestDate"] = monthStart.ToString("yyyy-MM-dd"), ["deductPeriod"] = period, ["amount"] = "5000000", ["reason"] = "Tạm ứng công tác" }
        })).Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/approvals/{advProp["id"]}/decision", new JsonObject
        {
            ["version"] = advProp["version"]!.DeepClone(), ["decision"] = "approve", ["comment"] = "Duyệt tạm ứng"
        })).StatusCode);

        // 6. Performance Review with 120% KPI completion linked to this payroll period
        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsJsonAsync("/api/records/reviews", new JsonObject
        {
            ["employeeId"] = empId,
            ["reviewType"] = "Đánh giá định kỳ 6 tháng",
            ["period"] = period,
            ["payrollPeriod"] = period,
            ["reviewDate"] = today.ToString("yyyy-MM-dd"),
            ["selfScore"] = "90",
            ["managerScore"] = "95",
            ["score"] = "93.5",
            ["kpiCompletion"] = "120",
            ["rating"] = "Xuất sắc"
        })).StatusCode);

        // Verify employee derived metrics & dashboard analytics
        var empSnapshot = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        Assert.Equal("6", empSnapshot["monthOvertimeHours"]!.ToString());
        Assert.Equal("5000000", empSnapshot["pendingAdvanceAmount"]!.ToString());
        Assert.Equal("Xuất sắc", empSnapshot["latestReviewRating"]!.ToString());

        var dash = JsonNode.Parse(await (await admin.GetAsync("/api/workspace")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Contains(dash["tasks"]!.AsArray(), t => t!["category"]!.ToString() == "Rủi ro hiệu suất / nghỉ việc");
        Assert.True(dash["totalEmployerCost"]!.GetValue<decimal>() > 0m);
        Assert.True(dash["averageProfileCompleteness"]!.GetValue<int>() > 0);
        Assert.NotEmpty(dash["payrollByDepartment"]!.AsArray());
        Assert.NotEmpty(dash["candidateFunnel"]!.AsArray());

        // 7. Attendance generation (HR allowed) + Lock guard (HR forbidden, Admin locks)
        var attGenRes = await hr.PostAsJsonAsync("/api/attendance/generate", new JsonObject { ["period"] = period, ["standardDays"] = 26 });
        Assert.Equal(HttpStatusCode.OK, attGenRes.StatusCode);
        var attRow = JsonNode.Parse(await attGenRes.Content.ReadAsStringAsync())!["rows"]!.AsArray().OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == empId);
        Assert.Equal("26", attRow["workedDays"]!.ToString());
        Assert.Equal("4", attRow["otWeekdayHours"]!.ToString());
        Assert.Equal("2", attRow["otWeekendHours"]!.ToString());

        // HR cannot lock attendance directly or via endpoint
        var hrLockHack = (JsonObject)attRow.DeepClone();
        hrLockHack["status"] = "Đã chốt";
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/records/attendance", hrLockHack)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/attendance/lock", new JsonObject { ["period"] = period })).StatusCode);

        // Admin locks attendance -> blocks re-generation (409) & direct edit (400)
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/attendance/lock", new JsonObject { ["period"] = period })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/attendance/generate", new JsonObject { ["period"] = period })).StatusCode);
        var lockedAtt = JsonNode.Parse(await (await admin.GetAsync($"/api/attendance?period={period}")).Content.ReadAsStringAsync())!.AsArray().OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == empId);
        lockedAtt["workedDays"] = "10";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/records/attendance", lockedAtt)).StatusCode);

        // 8. Payroll generation: compare 2020 7-bracket compatibility vs 2026 5-bracket default
        var pay2020Res = await admin.PostAsJsonAsync("/api/payroll/generate", new JsonObject { ["period"] = period, ["taxRegime"] = "2020" });
        Assert.Equal(HttpStatusCode.OK, pay2020Res.StatusCode);
        var pay2020 = JsonNode.Parse(await pay2020Res.Content.ReadAsStringAsync())!["rows"]!.AsArray().OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == empId);
        Assert.Equal("2020", pay2020["taxRegime"]!.ToString());

        var pay2026Res = await admin.PostAsJsonAsync("/api/payroll/generate", new JsonObject { ["period"] = period, ["taxRegime"] = "2026" });
        Assert.Equal(HttpStatusCode.OK, pay2026Res.StatusCode);
        var pay2026 = JsonNode.Parse(await pay2026Res.Content.ReadAsStringAsync())!["rows"]!.AsArray().OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == empId);

        // Verify exact v5.0 math:
        // Base 50M, KPI 8M * 120% = 9.6M, Allowance 2M -> Effective monthly = 61.6M
        // Hourly rate = 50M / (26 * 8) = 240,384.6153846...
        // OT = 4h * 1.5 + 2h * 2.0 = 10h -> otPay = round(hourly * 10); otTaxExempt = round(hourly * (4*0.5 + 2*1.0 = 4))
        var hourly = 50_000_000m / (26m * 8m);
        var expectedOtPay = Math.Round(hourly * 10m, 0, MidpointRounding.AwayFromZero);
        var expectedOtExempt = Math.Round(hourly * 4m, 0, MidpointRounding.AwayFromZero);
        var expectedGross = 61_600_000m + expectedOtPay;
        var expectedExemptTotal = expectedOtExempt + 730_000m;
        // Insurance capped at 46,800,000: 8% = 3,744,000; 1.5% = 702,000; 1% = 468,000; total = 4,914,000; employer 21.5% = 10,062,000
        var expectedTaxable2026 = Math.Max(0m, expectedGross - expectedExemptTotal - 4_914_000m - (15_500_000m + 6_200_000m));
        var expectedPit2026 = Domain.CalculateVietnamesePitTax(expectedTaxable2026, "2026");
        var expectedTaxable2020 = Math.Max(0m, expectedGross - expectedExemptTotal - 4_914_000m - (11_000_000m + 4_400_000m));
        var expectedPit2020 = Domain.CalculateVietnamesePitTax(expectedTaxable2020, "2020");

        Assert.Equal("120", pay2026["kpiPercent"]!.ToString());
        Assert.Equal("9600000", pay2026["actualKpi"]!.ToString());
        Assert.Equal(expectedOtPay.ToString(), pay2026["otPay"]!.ToString());
        Assert.Equal(expectedOtExempt.ToString(), pay2026["otTaxExempt"]!.ToString());
        Assert.Equal(expectedExemptTotal.ToString(), pay2026["taxExemptIncome"]!.ToString());
        Assert.Equal("46800000", pay2026["insuranceSalary"]!.ToString());
        Assert.Equal("3744000", pay2026["bhxhEmployee"]!.ToString());
        Assert.Equal("702000", pay2026["bhytEmployee"]!.ToString());
        Assert.Equal("468000", pay2026["bhtnEmployee"]!.ToString());
        Assert.Equal("10062000", pay2026["insuranceEmployer"]!.ToString());
        Assert.Equal("5000000", pay2026["advanceDeduction"]!.ToString());
        Assert.Equal(expectedPit2026.ToString(), pay2026["pitTax"]!.ToString());
        Assert.Equal(expectedPit2020.ToString(), pay2020["pitTax"]!.ToString());
        Assert.True(expectedPit2026 < expectedPit2020, "2026 5-bracket PIT with higher 15.5M/6.2M deductions lowers tax vs 2020 law");
        Assert.Equal((expectedGross - 4_914_000m - expectedPit2026 - 5_000_000m).ToString(), pay2026["netSalary"]!.ToString());
        Assert.Equal((expectedGross + 10_062_000m).ToString(), pay2026["employerTotalCost"]!.ToString());

        // Lock payroll -> approved salary advance automatically transitions to "Đã khấu trừ"
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/payroll/lock", new JsonObject { ["period"] = period, ["status"] = "Đã chốt" })).StatusCode);
        var settledAdvances = JsonNode.Parse(await (await admin.GetAsync("/api/records/advances")).Content.ReadAsStringAsync())!.AsArray();
        Assert.Single(settledAdvances);
        Assert.Equal("Đã khấu trừ", settledAdvances[0]!["status"]!.ToString());
        var empAfterLock = JsonNode.Parse(await (await admin.GetAsync($"/api/employees/{empId}/dossier")).Content.ReadAsStringAsync())!["employee"]!.AsObject();
        Assert.Equal("0", empAfterLock["pendingAdvanceAmount"]!.ToString());

        // 9. Annual PIT Settlement 05-1/BK-QTT-TNCN
        var annualRes = await admin.GetAsync($"/api/payroll/annual-tax?year={today.Year}&taxRegime=2026");
        Assert.Equal(HttpStatusCode.OK, annualRes.StatusCode);
        var annual = JsonNode.Parse(await annualRes.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal("2026", annual["taxRegime"]!.ToString());
        var empAnnual = annual["rows"]!.AsArray().OfType<JsonObject>().Single(r => r["employeeId"]!.ToString() == empId);
        Assert.Equal(1, empAnnual["monthsCount"]!.GetValue<int>());
        Assert.Equal(expectedGross.ToString(), empAnnual["totalGross"]!.ToString());
        Assert.Equal(expectedPit2026.ToString(), empAnnual["totalTaxWithheld"]!.ToString());
        // With only 1 month of income vs full 12-month personal deduction (186M + 6.2M), annual tax due is 0 -> refund!
        Assert.Equal("0", empAnnual["annualTaxDue"]!.ToString());
        Assert.Equal("Được hoàn / bù trừ", empAnnual["settlementStatus"]!.ToString());

        // 10. Viewer privacy on v5.0 dashboard & endpoints
        var viewerDash = JsonNode.Parse(await (await viewer.GetAsync("/api/workspace")).Content.ReadAsStringAsync())!.AsObject();
        Assert.Null(viewerDash["totalEmployerCost"]);
        Assert.Null(viewerDash["averageProfileCompleteness"]);
        Assert.Null(viewerDash["pendingOvertimeCount"]);
        Assert.Null(viewerDash["pendingAdvanceCount"]);
        Assert.Null(viewerDash["payrollByDepartment"]);
        Assert.Null(viewerDash["candidateFunnel"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/attendance?period={period}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/payroll/annual-tax?year={today.Year}")).StatusCode);
    }
}

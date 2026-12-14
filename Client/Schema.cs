namespace BaoLai.Client;
public record Field(string Key,string Label,string Type="text",string[]? Options=null);
public static class Schema {
    public static string[] Statuses=["Thử việc","Đang làm","Tạm nghỉ","Đã nghỉ"];
    public static string[] LeaveTypes=["Phép năm","Nghỉ ốm","Thai sản","Việc riêng hưởng lương","Nghỉ không lương","Công tác"];
    public static string[] ShiftNames=["Hành chính (8h)","Ca sáng","Ca chiều","Ca đêm","Linh hoạt"];
    public static string[] OvertimeTypes=["Ngày thường (150%)","Ngày nghỉ hàng tuần (200%)","Ngày lễ / Tết (300%)"];
    public static string[] AdvanceStatuses=["Chờ duyệt","Đã duyệt","Đã khấu trừ","Từ chối","Đã hủy"];
    public static string[] AssetCategories=["Laptop / Máy tính","Điện thoại / SIM","Thẻ từ / Chìa khóa","Đồng phục","Công cụ dụng cụ","Khác"];
    public static string[] AssetStatuses=["Đang sử dụng","Đã thu hồi","Báo mất / Hư hỏng"];
    public static string[] InsuranceEvents=["Báo tăng","Báo giảm","Điều chỉnh mức đóng","Nghỉ ốm / Thai sản","Cấp lại sổ / thẻ"];
    public static string[] InsuranceStatuses=["Chờ thực hiện","Đã nộp cơ quan BH","Hoàn tất"];
    public static string[] TrainingTypes=["Chứng chỉ hành nghề","An toàn lao động","Đào tạo nội bộ","Đào tạo bên ngoài","Ngoại ngữ / Tin học"];
    public static string[] ReviewTypes=["Đánh giá thử việc","Đánh giá tái ký HĐ","Đánh giá KPI tháng","Đánh giá định kỳ 6 tháng","Đánh giá cuối năm"];
    public static string[] ReviewRatings=["Xuất sắc (A)","Tốt (B)","Đạt yêu cầu (C)","Cần cải thiện (D)","Đạt thử việc","Gia hạn thử việc","Không đạt thử việc"];
    public static string[] CandidateStages=["Mới ứng tuyển","Sàng lọc hồ sơ","Phỏng vấn vòng 1","Phỏng vấn vòng 2","Đề nghị nhận việc (Offer)","Đã nhận việc","Không đạt","Ứng viên từ chối"];
    public static Dictionary<string,string> Names=new(){
        ["dashboard"]="Tổng quan & nhắc việc",
        ["employees"]="Hồ sơ nhân sự",
        ["candidates"]="Tuyển dụng",
        ["contracts"]="Hợp đồng lao động",
        ["statuses"]="Tình trạng & công tác",
        ["attendance"]="Bảng chấm công",
        ["leaves"]="Nghỉ phép & phép năm",
        ["overtime"]="Tăng ca (OT)",
        ["advances"]="Tạm ứng lương",
        ["discipline"]="Khen thưởng & Kỷ luật",
        ["salary"]="Lịch sử lương",
        ["dependents"]="Người thân & phụ thuộc",
        ["insurance"]="Bảo hiểm xã hội",
        ["assets"]="Tài sản cấp phát",
        ["training"]="Đào tạo & chứng chỉ",
        ["reviews"]="Đánh giá & KPI",
        ["payroll"]="Bảng lương & Thuế TNCN",
        ["files"]="Tài liệu",
        ["approvals"]="Đề xuất & phê duyệt",
        ["tasks"]="Tiếp nhận & bàn giao",
        ["organization"]="Cơ cấu tổ chức",
        ["users"]="Tài khoản",
        ["audit"]="Nhật ký thao tác"
    };
    public static Field[] Employee=[
        new("code","Mã nhân viên *"),
        new("name","Họ và tên *"),
        new("department","Phòng ban"),
        new("position","Vị trí công việc"),
        new("managerId","Quản lý trực tiếp","employeeOptional"),
        new("level","Cấp bậc"),
        new("jobType","Loại công việc"),
        new("source","Nguồn tuyển dụng"),
        new("joinDate","Ngày bắt đầu","date"),
        new("status","Trạng thái ban đầu","select",Statuses),
        new("gender","Giới tính","select",["Nam","Nữ","Khác"]),
        new("birthDate","Ngày sinh","date"),
        new("maritalStatus","Hôn nhân"),
        new("children","Số con"),
        new("ethnicity","Dân tộc"),
        new("religion","Tôn giáo"),
        new("nationality","Quốc tịch"),
        new("idNumber","Số CCCD"),
        new("idDate","Ngày cấp CCCD","date"),
        new("idExpiryDate","Ngày hết hạn CCCD","date"),
        new("taxCode","Mã số thuế"),
        new("socialInsuranceNo","Mã số BHXH"),
        new("healthInsurancePlace","Nơi ĐK KCB ban đầu"),
        new("education","Trình độ học vấn"),
        new("school","Nơi đào tạo"),
        new("major","Chuyên ngành"),
        new("graduationYear","Năm tốt nghiệp"),
        new("classification","Xếp loại"),
        new("workEmail","Email công việc"),
        new("personalEmail","Email cá nhân"),
        new("phone","Số điện thoại"),
        new("address","Địa chỉ"),
        new("bankAccount","Số tài khoản"),
        new("bank","Ngân hàng"),
        new("probationStart","Bắt đầu thử việc","date"),
        new("probationEnd","Kết thúc thử việc","date"),
        new("notes","Ghi chú","memo")
    ];
    public static Field[] Get(string kind)=>kind switch{
        "employees"=>Employee,
        "personal"=>Employee.Where(f=>f.Key is not("department" or "position" or "status")).ToArray(),
        "contractFlow"=>[..Get("contracts").Where(f=>f.Key is not("employeeId" or "terminated")),new("department","Phòng ban theo hợp đồng"),new("position","Vị trí theo hợp đồng"),new("syncWork","Đồng bộ quá trình công tác","select",["Không","Có"]),new("syncSalary","Đồng bộ lịch sử lương","select",["Không","Có"]),new("currentSalary","Tổng lương theo hợp đồng","money"),new("kpi","KPI","money"),new("allowance","Phụ cấp","money")],
        "transferFlow"=>[new("eventType","Nghiệp vụ","select",["Điều chuyển","Bổ nhiệm","Miễn nhiệm","Tiếp nhận chính thức","Tạm nghỉ","Đi làm trở lại"]),new("effectiveDate","Ngày hiệu lực *","date"),new("number","Số quyết định"),new("status","Trạng thái sau thay đổi","select",Statuses),new("department","Phòng ban mới"),new("position","Vị trí mới"),new("reason","Lý do / căn cứ quyết định *","memo"),new("syncSalary","Đồng thời điều chỉnh lương","select",["Không","Có"]),new("currentSalary","Tổng lương mới","money"),new("baseSalary","Lương cơ bản","money"),new("kpi","KPI","money"),new("allowance","Phụ cấp","money"),new("notes","Ghi chú lương","memo")],
        "leaveFlow"=>[new("effectiveDate","Ngày hiệu lực nghỉ việc *","date"),new("number","Số quyết định"),new("reason","Lý do / căn cứ *","memo"),new("closeContracts","Chấm dứt các HĐ còn thời hạn từ ngày này","select",["Không","Có"])],
        "leaveRequestFlow"=>[new("leaveType","Loại nghỉ phép *","select",LeaveTypes),new("startDate","Từ ngày *","date"),new("endDate","Đến ngày *","date"),new("days","Số ngày nghỉ *"),new("paid","Hưởng lương","select",["Có","Không"]),new("reason","Lý do nghỉ *","memo"),new("notes","Ghi chú","memo")],
        "overtimeRequestFlow"=>[new("workDate","Ngày làm thêm *","date"),new("otType","Loại tăng ca *","select",OvertimeTypes),new("hours","Số giờ làm thêm (tối đa 12h) *"),new("reason","Nội dung công việc làm thêm *","memo"),new("notes","Ghi chú","memo")],
        "advanceRequestFlow"=>[new("requestDate","Ngày đề nghị *","date"),new("deductPeriod","Kỳ lương khấu trừ (yyyy-MM) *"),new("amount","Số tiền tạm ứng (VNĐ) *","money"),new("reason","Lý do tạm ứng *","memo"),new("notes","Ghi chú","memo")],
        "salaryFlow"=>Get("salary").Where(f=>f.Key!="employeeId").ToArray(),
        "disciplineFlow"=>[..Get("discipline").Where(f=>f.Key!="employeeId"),new("caseStatus","Tiến độ xử lý","select",["Đang xác minh","Chờ quyết định","Đã có quyết định","Đã hoàn tất"])],
        "contracts"=>[new("employeeId","Nhân viên *","employee"),new("number","Số hợp đồng *"),new("unit","Đơn vị ký"),new("type","Loại hợp đồng *","select",["Thử việc","Xác định thời hạn","Không xác định thời hạn","Phụ lục"]),new("parentNumber","Số hợp đồng gốc (nếu phụ lục)"),new("signed","Trạng thái ký","select",["Chưa ký","Đã ký"]),new("signedDate","Ngày ký","date"),new("startDate","Ngày hiệu lực *","date"),new("endDate","Ngày hết hạn","date"),new("terminated","Đã chấm dứt","select",["Không","Có"]),new("baseSalary","Lương cơ bản","money"),new("insuranceSalary","Lương đóng bảo hiểm","money"),new("notes","Nội dung / ghi chú","memo")],
        "statuses"=>[new("employeeId","Nhân viên *","employee"),new("effectiveDate","Ngày hiệu lực *","date"),new("status","Trạng thái *","select",Statuses),new("department","Phòng ban mới (nếu đổi)"),new("position","Vị trí mới (nếu đổi)"),new("reason","Lý do / quyết định","memo")],
        "attendance"=>[new("employeeId","Nhân viên *","employee"),new("period","Kỳ chấm công (yyyy-MM) *"),new("shiftName","Ca làm việc","select",ShiftNames),new("standardDays","Công chuẩn"),new("workedDays","Ngày công thực tế"),new("paidLeaveDays","Nghỉ hưởng lương"),new("unpaidLeaveDays","Nghỉ không lương"),new("lateCount","Số lần đi muộn / về sớm"),new("lateMinutes","Tổng phút đi muộn"),new("otWeekdayHours","Giờ OT ngày thường (150%)"),new("otWeekendHours","Giờ OT cuối tuần (200%)"),new("otHolidayHours","Giờ OT lễ / Tết (300%)"),new("status","Trạng thái","select",["Nháp","Đã chốt"]),new("notes","Ghi chú","memo")],
        "overtime"=>[new("employeeId","Nhân viên *","employee"),new("workDate","Ngày làm thêm *","date"),new("otType","Loại tăng ca *","select",OvertimeTypes),new("hours","Số giờ làm thêm *"),new("multiplier","Hệ số"),new("status","Trạng thái","select",["Chờ duyệt","Đã duyệt","Từ chối","Đã hủy"]),new("reason","Nội dung làm thêm *","memo"),new("notes","Ghi chú","memo")],
        "advances"=>[new("employeeId","Nhân viên *","employee"),new("requestDate","Ngày đề nghị *","date"),new("deductPeriod","Kỳ khấu trừ (yyyy-MM) *"),new("amount","Số tiền tạm ứng (VNĐ) *","money"),new("status","Trạng thái","select",AdvanceStatuses),new("reason","Lý do tạm ứng *","memo"),new("notes","Ghi chú","memo")],
        "discipline"=>[new("employeeId","Nhân viên *","employee"),new("recordType","Loại ghi nhận","select",["Kỷ luật / Sự cố","Khen thưởng"]),new("title","Nội dung khen thưởng / vụ việc *","memo"),new("eventDate","Ngày ghi nhận / xảy ra *","date"),new("number","Số quyết định"),new("decisionDate","Ngày quyết định","date"),new("effectiveDate","Ngày hiệu lực","date"),new("measure","Hình thức khen thưởng / xử lý"),new("rewardAmount","Mức thưởng / phạt (VNĐ)","money"),new("handler","Người xử lý / đề xuất"),new("notes","Ghi chú","memo")],
        "salary"=>[new("employeeId","Nhân viên *","employee"),new("effectiveDate","Ngày hiệu lực *","date"),new("currentSalary","Tổng lương","money"),new("baseSalary","Lương cơ bản","money"),new("kpi","KPI","money"),new("allowance","Phụ cấp","money"),new("notes","Lý do thay đổi / ghi đè","memo")],
        "dependents"=>[new("employeeId","Nhân viên *","employee"),new("fullName","Họ tên thân nhân *"),new("relationship","Mối quan hệ *","select",["Vợ/Chồng","Con","Cha/Mẹ","Anh/Chị/Em","Khác"]),new("birthDate","Ngày sinh","date"),new("idNumber","Số CCCD / Giấy khai sinh"),new("taxCode","Mã số thuế NPT"),new("phone","Số điện thoại"),new("isEmergencyContact","Liên hệ khẩn cấp","select",["Không","Có"]),new("isTaxDependent","Giảm trừ gia cảnh","select",["Không","Có"]),new("deductionStart","Từ ngày giảm trừ","date"),new("deductionEnd","Đến ngày giảm trừ","date"),new("notes","Ghi chú","memo")],
        "leaves"=>[new("employeeId","Nhân viên *","employee"),new("leaveType","Loại nghỉ phép *","select",LeaveTypes),new("startDate","Từ ngày *","date"),new("endDate","Đến ngày *","date"),new("days","Số ngày nghỉ *"),new("paid","Hưởng lương","select",["Có","Không"]),new("status","Trạng thái","select",["Chờ duyệt","Đã duyệt","Từ chối","Đã hủy"]),new("reason","Lý do nghỉ *","memo"),new("notes","Ghi chú","memo")],
        "assets"=>[new("employeeId","Nhân viên *","employee"),new("assetCode","Mã tài sản *"),new("assetName","Tên tài sản / thiết bị *"),new("category","Phân loại *","select",AssetCategories),new("serialNumber","Số serial / cấu hình"),new("assignedDate","Ngày bàn giao *","date"),new("returnedDate","Ngày thu hồi","date"),new("value","Giá trị tài sản (VNĐ)","money"),new("condition","Tình trạng thiết bị","select",["Mới","Tốt","Đã qua sử dụng","Hư hỏng","Mất"]),new("status","Trạng thái quản lý *","select",AssetStatuses),new("notes","Ghi chú","memo")],
        "insurance"=>[new("employeeId","Nhân viên *","employee"),new("eventType","Nghiệp vụ BHXH *","select",InsuranceEvents),new("effectiveDate","Ngày hiệu lực *","date"),new("insuranceSalary","Mức lương đóng BHXH","money"),new("socialInsuranceNo","Mã số BHXH"),new("healthCardNo","Số thẻ BHYT"),new("hospital","Nơi ĐK KCB ban đầu"),new("status","Trạng thái xử lý *","select",InsuranceStatuses),new("notes","Ghi chú","memo")],
        "training"=>[new("employeeId","Nhân viên *","employee"),new("courseName","Tên khóa học / chứng chỉ *"),new("recordType","Phân loại *","select",TrainingTypes),new("provider","Đơn vị đào tạo / cấp"),new("certificateNo","Số chứng chỉ"),new("startDate","Ngày bắt đầu / cấp *","date"),new("endDate","Ngày kết thúc","date"),new("expiryDate","Ngày hết hạn chứng chỉ","date"),new("cost","Chi phí đào tạo (VNĐ)","money"),new("commitmentEndDate","Cam kết làm việc đến ngày","date"),new("result","Kết quả","select",["Đạt","Xuất sắc","Đang học","Không đạt"]),new("notes","Ghi chú","memo")],
        "reviews"=>[new("employeeId","Nhân viên *","employee"),new("reviewType","Loại đánh giá *","select",ReviewTypes),new("period","Kỳ đánh giá *"),new("reviewDate","Ngày đánh giá *","date"),new("reviewer","Người đánh giá"),new("selfScore","Tự đánh giá (0–100)"),new("managerScore","Quản lý đánh giá (0–100)"),new("score","Điểm tổng hợp (0–100)"),new("kpiCompletion","% Hoàn thành KPI (gắn lương)"),new("payrollPeriod","Kỳ lương áp dụng KPI (yyyy-MM)"),new("rating","Xếp loại / Kết quả *","select",ReviewRatings),new("recommendation","Đề xuất sau đánh giá","select",["Ký HĐ chính thức","Tăng lương","Bổ nhiệm","Gia hạn thử việc","Đào tạo thêm","Giữ nguyên","Chấm dứt HĐ"]),new("strengths","Điểm mạnh / thành tích","memo"),new("improvements","Điểm cần cải thiện","memo"),new("notes","Ghi chú","memo")],
        "candidates"=>[new("fullName","Họ và tên ứng viên *"),new("phone","Số điện thoại"),new("email","Email"),new("gender","Giới tính","select",["Nam","Nữ","Khác"]),new("birthDate","Ngày sinh","date"),new("department","Phòng ban ứng tuyển"),new("position","Vị trí ứng tuyển"),new("source","Nguồn ứng viên"),new("appliedDate","Ngày ứng tuyển *","date"),new("expectedSalary","Mức lương mong muốn","money"),new("offerSalary","Mức lương đề nghị (Offer)","money"),new("expectedJoinDate","Ngày dự kiến nhận việc","date"),new("interviewDate","Ngày phỏng vấn","date"),new("interviewer","Người phỏng vấn"),new("interviewScore","Điểm phỏng vấn (0–100)"),new("stage","Giai đoạn *","select",CandidateStages),new("rejectReason","Lý do không đạt / từ chối"),new("notes","Đánh giá / ghi chú","memo")],
        "payroll"=>[new("employeeId","Nhân viên *","employee"),new("period","Kỳ lương (yyyy-MM) *"),new("taxRegime","Biểu thuế","select",["2026","2020"]),new("standardDays","Công chuẩn"),new("workedDays","Ngày công thực tế"),new("paidLeaveDays","Nghỉ hưởng lương"),new("unpaidLeaveDays","Nghỉ không lương"),new("otPay","Lương tăng ca (OT)","money"),new("otTaxExempt","OT miễn thuế TNCN","money"),new("baseSalary","Lương cơ bản","money"),new("kpi","KPI định mức","money"),new("kpiPercent","% KPI"),new("actualKpi","KPI thực nhận","money"),new("allowance","Phụ cấp","money"),new("insuranceSalary","Lương đóng BH","money"),new("bonus","Thưởng","money"),new("advanceDeduction","Khấu trừ tạm ứng","money"),new("deduction","Khấu trừ khác","money"),new("grossSalary","Tổng thu nhập (Gross)","money"),new("bhxhEmployee","BHXH NLĐ (8%)","money"),new("bhytEmployee","BHYT NLĐ (1.5%)","money"),new("bhtnEmployee","BHTN NLĐ (1%)","money"),new("pitTax","Thuế TNCN","money"),new("netSalary","Thực lĩnh (Net)","money"),new("status","Trạng thái","select",["Nháp","Đã chốt","Đã chi trả"]),new("notes","Ghi chú","memo")],
        "googleUsers"=>[new("username","Email Google *"),new("role","Vai trò","select",["admin","hr","viewer"]),new("active","Hoạt động: 1 có / 0 khóa","select",["1","0"])],
        "users"=>[new("username","Tên đăng nhập *"),new("password","Mật khẩu (trống để giữ nguyên)","password"),new("role","Vai trò","select",["admin","hr","viewer"]),new("active","Hoạt động: 1 có / 0 khóa","select",["1","0"])],
        "rules"=>[new("probationDays","Số ngày thử việc"),new("kpiRate","Tỷ lệ KPI (0.3 = 30%)"),new("warningDays","Cảnh báo trước số ngày"),new("termMode","Cách tính kỳ hạn","select",["calendar","fixed"]),new("taxRegime","Biểu thuế TNCN (2026: 5 bậc 15,5tr/6,2tr · 2020: 7 bậc 11tr/4,4tr)","select",["2026","2020"]),new("standardWorkDays","Ngày công chuẩn tháng (15–31)"),new("workHoursPerDay","Giờ làm việc / ngày (4–12)"),new("insuranceCap","Trần lương đóng BHXH (VNĐ, 0 = không trần)","money"),new("lunchAllowanceExempt","Phụ cấp miễn thuế TNCN / tháng (VNĐ)","money")],
        "password"=>[new("oldPassword","Mật khẩu hiện tại","password"),new("password","Mật khẩu mới (tối thiểu 10 ký tự)","password")],
        "upload"=>[new("employeeId","Nhân viên *","employee")],
        _=>[]};
    public static Field[] Columns(string kind)=>kind switch {
        "dashboard"=>[new("category","Nhóm nhắc việc"),new("employeeName","Nhân viên"),new("department","Phòng ban"),new("title","Nội dung cần xử lý"),new("date","Ngày liên quan")],
        "employees"=>[new("code","Mã NV"),new("name","Họ tên"),new("department","Phòng ban"),new("position","Vị trí"),new("status","Trạng thái"),new("currentContractNumber","Hợp đồng hiện tại"),new("contractEndDate","Hết hạn HĐ")],
        "candidates"=>[new("fullName","Ứng viên"),new("department","Phòng ban"),new("position","Vị trí"),new("phone","Điện thoại"),new("appliedDate","Ngày ứng tuyển"),new("interviewScore","Điểm PV"),new("offerSalary","Mức Offer"),new("stage","Giai đoạn"),new("convertedEmployeeCode","Mã NV đã nhận")],
        "contracts"=>[new("employeeName","Nhân viên"),new("number","Số hợp đồng"),new("type","Loại"),new("startDate","Hiệu lực"),new("endDate","Hết hạn"),new("state","Tình trạng"),new("remainingDays","Còn ngày"),new("overlap","Kiểm tra")],
        "statuses"=>[new("employeeName","Nhân viên"),new("effectiveDate","Ngày hiệu lực"),new("status","Trạng thái"),new("department","Phòng ban"),new("position","Vị trí"),new("reason","Lý do")],
        "attendance"=>[new("employeeName","Nhân viên"),new("period","Kỳ công"),new("shiftName","Ca làm"),new("workedDays","Ngày công"),new("paidLeaveDays","Phép HL"),new("unpaidLeaveDays","Nghỉ KL"),new("lateMinutes","Đi muộn (p)"),new("otWeekdayHours","OT 150%"),new("otWeekendHours","OT 200%"),new("otHolidayHours","OT 300%"),new("status","Trạng thái")],
        "leaves"=>[new("employeeName","Nhân viên"),new("leaveType","Loại nghỉ"),new("startDate","Từ ngày"),new("endDate","Đến ngày"),new("days","Số ngày"),new("paid","Hưởng lương"),new("status","Trạng thái"),new("reason","Lý do")],
        "overtime"=>[new("employeeName","Nhân viên"),new("workDate","Ngày làm thêm"),new("otType","Loại tăng ca"),new("hours","Số giờ"),new("multiplier","Hệ số"),new("status","Trạng thái"),new("reason","Nội dung")],
        "advances"=>[new("employeeName","Nhân viên"),new("requestDate","Ngày đề nghị"),new("deductPeriod","Kỳ khấu trừ"),new("amount","Số tiền tạm ứng"),new("status","Trạng thái"),new("reason","Lý do")],
        "discipline"=>[new("employeeName","Nhân viên"),new("recordType","Loại"),new("title","Nội dung"),new("eventDate","Ngày ghi nhận"),new("number","Quyết định"),new("measure","Hình thức"),new("rewardAmount","Mức thưởng/phạt")],
        "salary"=>[new("employeeName","Nhân viên"),new("effectiveDate","Hiệu lực"),new("currentSalary","Tổng lương"),new("baseSalary","Lương cơ bản"),new("kpi","KPI"),new("allowance","Phụ cấp")],
        "dependents"=>[new("employeeName","Nhân viên"),new("fullName","Họ tên thân nhân"),new("relationship","Quan hệ"),new("birthDate","Ngày sinh"),new("isTaxDependent","Giảm trừ TNCN"),new("deductionStart","Từ ngày"),new("deductionEnd","Đến ngày"),new("phone","Liên hệ")],
        "insurance"=>[new("employeeName","Nhân viên"),new("eventType","Nghiệp vụ BHXH"),new("effectiveDate","Hiệu lực"),new("insuranceSalary","Lương đóng BH"),new("socialInsuranceNo","Mã số BHXH"),new("status","Trạng thái"),new("notes","Ghi chú")],
        "assets"=>[new("employeeName","Nhân viên"),new("assetCode","Mã tài sản"),new("assetName","Tên tài sản"),new("category","Phân loại"),new("assignedDate","Ngày giao"),new("returnedDate","Ngày trả"),new("status","Trạng thái"),new("value","Giá trị")],
        "training"=>[new("employeeName","Nhân viên"),new("courseName","Khóa học / Chứng chỉ"),new("recordType","Phân loại"),new("startDate","Ngày cấp/học"),new("expiryDate","Hết hạn"),new("commitmentEndDate","Cam kết đến"),new("result","Kết quả")],
        "reviews"=>[new("employeeName","Nhân viên"),new("reviewType","Loại đánh giá"),new("period","Kỳ đánh giá"),new("reviewDate","Ngày đánh giá"),new("score","Điểm"),new("kpiCompletion","% KPI"),new("rating","Xếp loại"),new("recommendation","Đề xuất")],
        "payroll"=>[new("employeeName","Nhân viên"),new("period","Kỳ lương"),new("workedDays","Ngày công"),new("otPay","Lương OT"),new("grossSalary","Tổng TN (Gross)"),new("bhxhEmployee","BHXH"),new("pitTax","Thuế TNCN"),new("advanceDeduction","Tạm ứng"),new("netSalary","Thực lĩnh (Net)"),new("status","Trạng thái")],
        "files"=>[new("employeeName","Nhân viên"),new("name","Tài liệu"),new("linkedTo","Liên kết hồ sơ"),new("size","Dung lượng (byte)"),new("updatedAt","Ngày tải lên")],
        "users"=>[new("username","Tên đăng nhập"),new("role","Vai trò"),new("active","Hoạt động")],
        "audit"=>[new("stamp","Thời gian UTC"),new("actor","Tài khoản"),new("action","Thao tác"),new("target","Hồ sơ"),new("before_json","Trước thay đổi"),new("after_json","Sau thay đổi")],
        _=>[]};
}

namespace BaoLai.Client;
public static class Calculations {
    public static DateTime ProbationEnd(DateTime start,int days)=>start.AddDays(days);
    public static DateTime ContractEnd(DateTime start,int months,string mode)=>mode=="fixed"?start.AddDays(months==12?364:729):start.AddMonths(months).AddDays(-1);
    public static (decimal Kpi,decimal Allowance) Salary(decimal total,decimal basic,decimal rate){if(total<0||basic<0||rate<0||rate>1)throw new ArgumentException("Lương hoặc tỷ lệ không hợp lệ.");var kpi=total*rate;var allowance=total-basic-kpi;if(allowance<0)throw new ArgumentException("Phụ cấp tính ra âm. Kiểm tra tổng lương, lương cơ bản và tỷ lệ KPI.");return(kpi,allowance);}
}

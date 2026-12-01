namespace G54.BLL.Common.Constants;

/// <summary>
/// Stable <c>job_position.code</c> values the department views use to break headcount down.
/// Matching is by code only; a position title is a display label and must not drive logic.
/// </summary>
public static class JobPositionCodes
{
    /// <summary>Giao dịch viên (counter staff).</summary>
    public const string Teller = "TELLER";

    /// <summary>Chuyên viên Kinh doanh (sales staff).</summary>
    public const string Sales = "SALES";

    /// <summary>Trưởng phòng Giao dịch (head of a teller department).</summary>
    public const string TellerManager = "TELLER_MANAGER";

    /// <summary>Trưởng phòng Kinh doanh (head of a sales department).</summary>
    public const string SalesManager = "SALES_MANAGER";

    /// <summary>Retired generic "Trưởng phòng" position, replaced by <see cref="TellerManager"/> and <see cref="SalesManager"/>.</summary>
    public const string DeptManager = "DEPT_MANAGER";

    /// <summary>Giám đốc chi nhánh (branch manager).</summary>
    public const string BranchManager = "BRANCH_MANAGER";

    /// <summary>Kiểm soát chất lượng (QA / verifier).</summary>
    public const string Qa = "QA";

    /// <summary>Chuyên viên nhân sự (HR officer).</summary>
    public const string HrOfficer = "HR_OFFICER";

    /// <summary>Quản trị hệ thống (system admin).</summary>
    public const string SysAdmin = "SYS_ADMIN";
}

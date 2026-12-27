namespace G54.BLL.Dtos.Employee;

public sealed class EmployeeFilterDto
{
    public string? Keyword { get; set; }
    public Guid? DepartmentId { get; set; }

    /// <summary>Widens <see cref="DepartmentId"/> to its whole subtree; never beyond the caller's scope.</summary>
    public bool IncludeSubDepartments { get; set; }
    public Guid? JobPositionId { get; set; }
    public Guid? ManagerId { get; set; }

    /// <summary>UPPER_SNAKE status filter, case-insensitive; an unknown value is 400 VALIDATION_ERROR.</summary>
    public string? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

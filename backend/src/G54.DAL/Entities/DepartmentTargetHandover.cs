namespace G54.DAL.Entities;

public sealed class DepartmentTargetHandover
{
    public const string Pending = "PENDING";
    public const string Confirmed = "CONFIRMED";
    public const string Returned = "RETURNED";

    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DepartmentId { get; set; }
    public int Year { get; set; }
    public int Version { get; set; }
    public string Status { get; set; } = Pending;
    public Guid ReleasedById { get; set; }
    public DateTimeOffset ReleasedAt { get; set; }
    public Guid? DecidedById { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? Reason { get; set; }
    public Employee? DecidedBy { get; set; }
}

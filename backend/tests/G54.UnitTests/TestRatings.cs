using G54.DAL.Entities;

namespace G54.UnitTests;

internal static class TestRatings
{
    public static IEnumerable<ServiceRating> Of(Guid employeeId, DateOnly date, params short[] scores) =>
        scores.Select((score, i) => new ServiceRating
        {
            Id = Guid.NewGuid(),
            ImportBatchId = Guid.NewGuid(),
            EmployeeId = employeeId,
            TransactionCode = $"R-{date:yyyyMMdd}-{i}",
            RatingDate = date,
            Score = score,
        });
}

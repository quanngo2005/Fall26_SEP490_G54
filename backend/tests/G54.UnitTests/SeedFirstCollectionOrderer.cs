using Xunit;
using Xunit.Abstractions;

[assembly: TestCollectionOrderer("G54.UnitTests.SeedFirstCollectionOrderer", "G54.UnitTests")]

namespace G54.UnitTests;

/// <summary>
/// Starts the two classes that build the seeded databases first and the classes that copy them last, so the long seeds
/// overlap with the rest of the run and no class holds a parallel slot while it waits for a copy.
/// </summary>
public sealed class SeedFirstCollectionOrderer : ITestCollectionOrderer
{
    private static readonly string[] Builders = [nameof(MasterSpecSeedRebuildPostgresTests), nameof(DemoSeedPostgresTests)];

    private static readonly HashSet<string> Copies = typeof(SeedFirstCollectionOrderer).Assembly.GetTypes()
        .Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IClassFixture<>)
            && i.GenericTypeArguments[0].IsSubclassOf(typeof(SeedDatabaseFixture))))
        .Select(t => t.Name)
        .ToHashSet();

    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        testCollections.OrderBy(c =>
        {
            var name = c.DisplayName[(c.DisplayName.LastIndexOf('.') + 1)..];
            return Builders.Contains(name) ? 0 : Copies.Contains(name) ? 2 : 1;
        });
}

using G54.BLL.Common;
using G54.BLL.Services;
using G54.DAL.Entities;
using Microsoft.Extensions.Options;

namespace G54.DbMigrator.PostSeed;

/// <summary>
/// The BR-32 QA sample at the configured rate, but decided by a stable hash of the work code and the seed instead of
/// <see cref="Random.Shared"/>, so two post-seed runs over the same data sample the same results.
/// </summary>
public sealed class SeededQaSamplingPolicy(int randomSeed, IOptions<SystemParametersOptions> parameters) : IQaSamplingPolicy
{
    public bool ShouldSample(Work work)
    {
        var rate = Math.Clamp((double)parameters.Value.QaSampleRatePercent / 100.0, 0.0, 1.0);
        return rate > 0.0 && StableBucket($"{randomSeed}:{work.Code}") < rate;
    }

    /// <summary>FNV-1a over the UTF-16 code units, mapped to [0, 1).</summary>
    private static double StableBucket(string value)
    {
        var hash = 2166136261u;
        foreach (var c in value)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash / 4294967296.0;
    }
}

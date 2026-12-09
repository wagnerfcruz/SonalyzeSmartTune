using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The fine-tune tool's latency measurement (Req. 22.4).
/// </summary>
/// <remarks>
/// The budget is wall-clock, so the measurement must not share the machine with the rest of the suite: run beside a dozen
/// solver property tests, a 78 ms evaluation reads past 300 ms and the test fails for the CPU's contention, not for the
/// code's cost. The collection serialises it against every other test.
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FineTuneLatencyCollection
{
    /// <summary>The collection's name.</summary>
    public const string Name = "finetune-latency";
}

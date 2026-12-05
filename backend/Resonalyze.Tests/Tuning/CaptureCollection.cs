using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Every test that runs a capture through <c>NativeCaptureService</c>.
/// </summary>
/// <remarks>
/// The capture gate is process-wide on purpose (Req. 8.1): a second sweep while the first is still playing would record the
/// first one's tail. That means two capture tests running side by side on different collections see each other as a busy
/// device and one of them fails with CAPTURE_BUSY. Serialising them is what the production rule already demands, so the
/// tests are collected here and never run in parallel with one another.
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CaptureCollection
{
    /// <summary>The collection's name, used by every capture test.</summary>
    public const string Name = "native-capture";
}

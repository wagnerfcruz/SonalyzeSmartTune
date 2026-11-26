namespace Resonalyze.Tuning.Projects;

/// <summary>A configuration saved for A/B listening (Variante, Req. 22.7, 23.4).</summary>
/// <param name="Id">Unique within the project.</param>
/// <param name="Name">The name shown to the user.</param>
/// <param name="BaseConfigVersionId">The configuration version the variant starts from.</param>
/// <param name="Channels">The variant's channel settings.</param>
/// <param name="Origin">Where the variant came from, such as a wizard candidate or the fine-tune tool.</param>
public sealed record VariantDocument(
    string Id,
    string Name,
    string BaseConfigVersionId,
    IReadOnlyList<ChannelConfig> Channels,
    string Origin);

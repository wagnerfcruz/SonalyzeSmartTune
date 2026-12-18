using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Eq;

/// <summary>How much of the boost budget the proposal may spend above 0 dB (T22.1, T22.2).</summary>
public enum ProductEqBoostPolicy
{
    /// <summary>Cuts only: the bank never lifts the response above the level it starts at.</summary>
    CutsOnly = 0,

    /// <summary>Boosts are allowed where the reliability mask trusts the dip, up to the operational ceiling.</summary>
    Allowed = 1
}

/// <summary>The two stages of the product EQ, and the knobs the caller may move (T22.2).</summary>
/// <param name="BoostPolicy">Whether the bank may boost at all.</param>
/// <param name="ResonanceSlots">How many slots stage one may spend on narrow resonances; the rest go to the broad shape.</param>
/// <param name="ResonanceQMin">The narrowest Q stage one places; a resonance is narrow by definition.</param>
/// <param name="BroadQMax">The widest Q stage two places; wider than this is a tilt, which is a shelf's or the level's job.</param>
/// <param name="FineWindowOctaves">The width of the trend stage one removes, in octaves: what is left over is the fine
/// structure it corrects.</param>
/// <param name="StopResidualDb">A deviation smaller than this is never given a band.</param>
/// <param name="AlignLevel">Whether the measured response is first aligned to the target's level over the fit band, so the
/// EQ only shapes and never levels. The level itself belongs to the level planner.</param>
/// <param name="AllowedTypes">The shapes the fit may place; null reads the capabilities' own list.</param>
/// <param name="ForbiddenRegionMaxBoostDb">The most a band's skirt may lift a frequency the mask forbids, in dB.</param>
/// <param name="CoherenceFloor">The reliability below which a boost is refused, in [0, 1].</param>
/// <param name="SmoothingOctaves">The smoothing the fit reads the measurement with; 0 reads it unsmoothed.</param>
public sealed record ProductEqOptions(
    ProductEqBoostPolicy BoostPolicy = ProductEqBoostPolicy.CutsOnly,
    int? ResonanceSlots = null,
    double ResonanceQMin = 2.0,
    double BroadQMax = 3.0,
    double FineWindowOctaves = 1.0,
    double StopResidualDb = 0.5,
    bool AlignLevel = true,
    IReadOnlyList<PeqBandType>? AllowedTypes = null,
    double ForbiddenRegionMaxBoostDb = 0.5,
    double CoherenceFloor = 0.5,
    double SmoothingOctaves = 1.0 / 6.0)
{
    /// <summary>The share of the slots stage one may spend when the caller does not state one: half, rounded up.</summary>
    public static int DefaultResonanceSlots(int slotCount) => Math.Max(1, (slotCount + 1) / 2);
}

/// <summary>
/// What the product EQ is asked (T22.1): one channel's measured response, the target it should reach, the bank the channel
/// already dials, what the processor accepts and what the operational envelope still allows. Everything the engine needs is
/// here, so the proposal is a pure function of the request and two identical requests always give the same bank.
/// </summary>
/// <param name="Source">The channel's measured response: a referenced solo or an MMM statistical magnitude.</param>
/// <param name="Target">The target curve the proposal aims at; null reads a flat 0 dB target.</param>
/// <param name="ExistingBank">The bank the channel already dials; locked slots survive the proposal untouched.</param>
/// <param name="Capabilities">What the processor accepts.</param>
/// <param name="Envelope">The whole car's operational envelope; its channel's ceiling bounds the boost. Null reads none.</param>
/// <param name="Options">The stages' knobs; null reads the defaults.</param>
public sealed record ProductEqRequest(
    ProductEqSource Source,
    TargetCurve? Target,
    DeclaredPeqBank ExistingBank,
    ProductEqCapabilities Capabilities,
    OperationalEnvelope? Envelope = null,
    ProductEqOptions? Options = null)
{
    /// <summary>The options in force.</summary>
    public ProductEqOptions EffectiveOptions => Options ?? new ProductEqOptions();

    /// <summary>The highest gain the bank may reach at any frequency, in dB.</summary>
    public double BoostCeilingDb => Capabilities.BoostCeilingDb(Envelope, Source.ChannelId);
}

/// <summary>One band of the proposal, with the slot it occupies and its response on its own (T22.4).</summary>
/// <param name="Slot">The device slot the band sits in.</param>
/// <param name="Band">The band as the DSP realizes it, its Q already in the RBJ convention the cascade is computed in.</param>
/// <param name="ResponseDb">The band's own magnitude, as (Hz, dB) points on the proposal's display grid.</param>
/// <param name="Stage">Which stage placed it: 1 for a resonance, 2 for the broad shape, 0 for a slot kept from the bank.</param>
public sealed record ProductEqBandProposal(
    int Slot,
    PeqBand Band,
    IReadOnlyList<SignalPoint> ResponseDb,
    int Stage)
{
    /// <summary>True when the band lifts the response anywhere: the value the headroom rule reads.</summary>
    public bool Boosts => Band.GainDb > 0.0;
}

/// <summary>
/// What the product EQ proposes for one channel (T22.1–T22.2), and why. When the budget cannot improve the channel the
/// bank is the one that came in, <see cref="Changed"/> is false and <see cref="Reason"/> says so in Portuguese.
/// </summary>
/// <param name="ChannelId">The channel the proposal is for.</param>
/// <param name="Bank">The bank the channel should dial: the existing one, untouched, when nothing was gained.</param>
/// <param name="Bands">The proposed bands with their slots and their own responses.</param>
/// <param name="TotalEqDb">The whole cascade's magnitude, preamp included, as (Hz, dB) points.</param>
/// <param name="MaxGainMaskDb">The most the bank may lift at each frequency: the ceiling where a boost is trusted, 0 where
/// it is not, as (Hz, dB) points.</param>
/// <param name="RmsErrorBeforeDb">The RMS deviation from the target before the proposal, in dB.</param>
/// <param name="RmsErrorAfterDb">The RMS deviation after it, in dB.</param>
/// <param name="HighestBoostDb">The highest total gain the cascade reaches, in dB.</param>
/// <param name="LevelOffsetDb">How far the measurement sat above or below the target's level before aligning, in dB; the
/// level planner's business, reported so it is never mistaken for EQ.</param>
/// <param name="PreampDb">The preamp the bank carries, in dB; never positive.</param>
/// <param name="Changed">True when the proposal differs from the bank that came in.</param>
/// <param name="Reason">Why nothing was gained, in Portuguese; null when the proposal is an improvement.</param>
/// <param name="Warnings">What the user should know, in Portuguese: a skipped boost, a clipped slot, a rate mismatch.</param>
/// <param name="AddedBank">The bands this proposal ADDS, alone: the new slots without the ones the bank already carried.
/// A caller that wants to know how the proposal changes the channel must read this, never <see cref="Bank"/> — the
/// measurement already contains the existing slots, so applying the whole bank again would count every locked slot
/// twice.</param>
public sealed record ProductEqProposal(
    string ChannelId,
    DeclaredPeqBank Bank,
    IReadOnlyList<ProductEqBandProposal> Bands,
    IReadOnlyList<SignalPoint> TotalEqDb,
    IReadOnlyList<SignalPoint> MaxGainMaskDb,
    double RmsErrorBeforeDb,
    double RmsErrorAfterDb,
    double HighestBoostDb,
    double LevelOffsetDb,
    double PreampDb,
    bool Changed,
    string? Reason,
    IReadOnlyList<string> Warnings,
    DeclaredPeqBank AddedBank)
{
    /// <summary>The cascade of the bands this proposal adds, alone, on <paramref name="grid"/>, in dB.</summary>
    /// <param name="grid">The frequencies, ascending.</param>
    /// <param name="processorSampleRateHz">The DSP's filter rate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="grid"/> is null.</exception>
    public double[] AddedCascadeDb(IReadOnlyList<double> grid, int processorSampleRateHz) =>
        ProductEqEngine.CascadeOf(AddedBank, grid, processorSampleRateHz);
}

/// <summary>One channel's proposal inside a pair's result (T22.1).</summary>
/// <param name="Proposal">The channel's proposal.</param>
/// <param name="DifferenceBeforeDb">The RMS difference between the two sides before the proposal, in dB; NaN when the pair
/// has no common band to compare on.</param>
/// <param name="DifferenceAfterDb">The same after it, in dB.</param>
public sealed record ProductEqSideProposal(
    ProductEqProposal Proposal,
    double DifferenceBeforeDb,
    double DifferenceAfterDb);

/// <summary>
/// A left/right pair's proposal (T22.1, T22.2): each side fitted to the same target, with the pair's own difference
/// measured before and after, because correcting a side's resonances and its level against the other is what makes the
/// stage before the broad tone meaningful.
/// </summary>
/// <param name="Left">The left side.</param>
/// <param name="Right">The right side.</param>
/// <param name="DifferenceBeforeDb">The pair's RMS difference before, in dB.</param>
/// <param name="DifferenceAfterDb">The pair's RMS difference after, in dB.</param>
/// <param name="Warnings">What the user should know, in Portuguese.</param>
public sealed record ProductEqPairProposal(
    ProductEqSideProposal Left,
    ProductEqSideProposal Right,
    double DifferenceBeforeDb,
    double DifferenceAfterDb,
    IReadOnlyList<string> Warnings);

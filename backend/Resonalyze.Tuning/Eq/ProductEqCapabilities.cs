using Resonalyze.Dsp;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Profiles;

namespace Resonalyze.Tuning.Eq;

/// <summary>
/// What the active processor actually accepts from a product EQ (T22.2): how many PEQ slots a channel has, which band
/// shapes those slots realize, the Q convention their numbers are dialled in, the gain and frequency steps of the device
/// grid, and the DSP's own filter rate — which is NOT the capture's rate, so a fit computed at 48 kHz is realized at 96 or
/// 192 kHz and the cascade must be re-evaluated at the device's rate.
/// </summary>
/// <remarks>
/// The profile states the rate, the Q convention, the gain range and the crossover grid; the slot count and the band
/// shapes are a declaration about the model, so they travel here with a documented generic default rather than being
/// guessed from the catalog. Nothing in this record is inferred from a measurement: a capture never widens what the device
/// can dial.
/// </remarks>
/// <param name="SlotCount">How many PEQ slots a channel carries; the fit never places more.</param>
/// <param name="AllowedTypes">The band shapes the slots realize, in display order.</param>
/// <param name="QConvention">The convention the device's Q numbers are dialled in.</param>
/// <param name="BandGainStepDb">The device's PEQ band gain step, in dB. This is the BAND's resolution, not the output
/// gain's: a channel's output gain is a different control with its own range, and a cut-only output range says nothing
/// about what a band may boost.</param>
/// <param name="BandGainMinDb">The lowest gain a PEQ band accepts, in dB.</param>
/// <param name="BandGainMaxDb">The highest gain a PEQ band accepts, in dB, before the envelope's ceiling lowers it.</param>
/// <param name="FrequencyStepHz">The device's frequency step, in Hz; 0 when the device states none.</param>
/// <param name="ProcessorSampleRateHz">The DSP's filter rate, in Hz.</param>
/// <param name="CaptureSampleRateHz">The rate the response was measured at, in Hz; 0 when the caller did not state one.</param>
/// <param name="MinFrequencyHz">The lowest frequency a band may sit at, in Hz.</param>
/// <param name="MaxFrequencyHz">The highest, in Hz: below the device's Nyquist.</param>
public sealed record ProductEqCapabilities(
    int SlotCount,
    IReadOnlyList<PeqBandType> AllowedTypes,
    PeqQConvention QConvention,
    double BandGainStepDb,
    double BandGainMinDb,
    double BandGainMaxDb,
    double FrequencyStepHz,
    int ProcessorSampleRateHz,
    int CaptureSampleRateHz = 0,
    double MinFrequencyHz = 20.0,
    double MaxFrequencyHz = 20_000.0)
{
    /// <summary>The slot count a processor that states none is assumed to have: the generic model's, not a brand's.</summary>
    public const int GenericSlotCount = 12;

    /// <summary>The band gain range a processor that states none is assumed to have, in dB.</summary>
    public const double GenericBandGainMinDb = -20.0;

    /// <summary>The band gain ceiling a processor that states none is assumed to have, in dB.</summary>
    public const double GenericBandGainMaxDb = 12.0;

    /// <summary>The band gain step a processor that states none is assumed to have, in dB.</summary>
    public const double GenericBandGainStepDb = 0.1;

    /// <summary>The band gain range a processor that states none is assumed to have.</summary>
    private static GainRange GenericBandGain { get; } =
        new(GenericBandGainMinDb, GenericBandGainMaxDb, GenericBandGainStepDb);

    /// <summary>The shapes a generic processor's EQ slots realize: a bell and both shelves.</summary>
    public static IReadOnlyList<PeqBandType> GenericTypes { get; } = Array.AsReadOnly(new[]
    {
        PeqBandType.Peaking,
        PeqBandType.LowShelf,
        PeqBandType.HighShelf
    });

    /// <summary>True when the capture rate and the DSP rate differ, so a fitted band must be realized at another rate.</summary>
    public bool RatesDiffer =>
        CaptureSampleRateHz > 0 && CaptureSampleRateHz != ProcessorSampleRateHz;

    /// <summary>The device's Nyquist frequency, in Hz: the highest frequency any band may sit below.</summary>
    public double NyquistHz => ProcessorSampleRateHz / 2.0;

    /// <summary>True when the device's slots realize <paramref name="type"/>.</summary>
    public bool Accepts(PeqBandType type) => AllowedTypes.Contains(type);

    /// <summary>
    /// The capabilities of <paramref name="profile"/> (T22.1, T22.2): its rate, its Q convention, the output gain's range
    /// and step, its crossover frequency step, and the EQ band's own lower edge. The slot count and the shapes come from
    /// <paramref name="slotCount"/> and <paramref name="allowedTypes"/>, or from the generic defaults when the caller does
    /// not state them — a catalog that does not list a processor's PEQ slots is not evidence that it has none.
    /// </summary>
    /// <param name="profile">The active profile.</param>
    /// <param name="captureSampleRateHz">The rate the response was measured at; 0 when unstated.</param>
    /// <param name="slotCount">The channel's PEQ slot count; null reads <see cref="GenericSlotCount"/>.</param>
    /// <param name="allowedTypes">The shapes the slots realize; null reads <see cref="GenericTypes"/>.</param>
    /// <param name="bandGain">The PEQ band's own gain range and step; null reads the generic one. The profile's output gain
    /// is deliberately NOT used here: an output control that only cuts says nothing about what a band may boost.</param>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A slot count below one, or a capture rate that is negative.</exception>
    public static ProductEqCapabilities FromProfile(
        DeviceProfile profile,
        int captureSampleRateHz = 0,
        int? slotCount = null,
        IReadOnlyList<PeqBandType>? allowedTypes = null,
        GainRange? bandGain = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        int slots = slotCount ?? GenericSlotCount;
        if (slots < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slotCount), slots, "Um canal com menos de um slot de PEQ não pode receber equalização.");
        }
        if (captureSampleRateHz < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(captureSampleRateHz), captureSampleRateHz, "A taxa de captura não pode ser negativa.");
        }

        IReadOnlyList<PeqBandType> types = allowedTypes ?? GenericTypes;
        if (types.Count == 0)
        {
            throw new ArgumentException(
                "A grade de PEQ precisa de ao menos uma forma de banda.", nameof(allowedTypes));
        }

        GainRange range = bandGain ?? GenericBandGain;
        DeviceGrid grid = profile.Grid;
        double maxHz = Math.Min(20_000.0, grid.ProcessorSampleRateHz * 0.49);
        return new ProductEqCapabilities(
            slots,
            types,
            profile.QConvention,
            range.StepDb,
            range.MinDb,
            range.MaxDb,
            grid.CrossoverFrequencyStepHz,
            grid.ProcessorSampleRateHz,
            captureSampleRateHz,
            MinFrequencyHz: 20.0,
            MaxFrequencyHz: maxHz);
    }

    /// <summary>
    /// The highest gain a band may dial, in dB: the device's own ceiling, lowered by the operational envelope's
    /// <c>maxGainCeilingDb</c> when that is known. An envelope limit that nobody stated does not raise the ceiling, and a
    /// measured or nominal ceiling never widens the device's own range — the weaker of the two always wins (T20, T22).
    /// </summary>
    /// <param name="envelope">The channel's envelope; null when the channel has none.</param>
    public double BoostCeilingDb(ChannelEnvelope? envelope)
    {
        double ceiling = BandGainMaxDb;
        if (envelope?.MaxGainCeilingDb is { IsKnown: true, Value: { } stated } &&
            double.IsFinite(stated) &&
            stated < ceiling)
        {
            ceiling = stated;
        }

        return ceiling;
    }

    /// <summary>
    /// The ceiling for a channel of <paramref name="envelope"/>, or the device's own when the envelope has no channel of
    /// that id. Kept separate from <see cref="BoostCeilingDb(ChannelEnvelope?)"/> so a caller holding the whole car's
    /// envelope cannot accidentally apply another channel's reserve.
    /// </summary>
    /// <param name="envelope">The whole car's envelope; null when none was declared.</param>
    /// <param name="channelId">The channel whose ceiling is read.</param>
    public double BoostCeilingDb(OperationalEnvelope? envelope, string channelId) =>
        BoostCeilingDb(envelope?.Channel(channelId));

    /// <summary>
    /// The boost ceiling quantized DOWN onto the device's gain step, so a positive ceiling such as +1.96 dB on a 0.1 dB
    /// grid never rounds UP past protection (+2.0 dB).
    /// </summary>
    public double QuantizedBoostCeilingDb(double ceilingDb)
    {
        if (!double.IsFinite(ceilingDb))
        {
            return 0.0;
        }

        double clamped = Math.Min(ceilingDb, BandGainMaxDb);
        if (clamped <= 0.0)
        {
            return 0.0;
        }

        if (BandGainStepDb > 0.0)
        {
            // Small epsilon guards exact multiples like 2.0 / 0.1 = 19.999999999999996 from flooring to 1.9.
            return Math.Floor((clamped / BandGainStepDb) + 1e-9) * BandGainStepDb;
        }

        return clamped;
    }

    /// <summary>
    /// Shared parameter validator for PEQ slots across manual editing (T22) and DSP export (T25): enforces the declared
    /// frequency window [MinFrequencyHz, min(MaxFrequencyHz, NyquistHz)), the band gain range AND alignment to
    /// <see cref="BandGainStepDb"/>, and a positive finite Q. Returns null when valid, or the refusal message in pt-BR.
    /// </summary>
    public string? FindSlotParameterProblem(
        int slotNumber, double frequencyHz, double gainDb, double q, string channelId)
    {
        double maxAllowedHz = Math.Min(MaxFrequencyHz, NyquistHz);
        if (!double.IsFinite(frequencyHz) ||
            frequencyHz < MinFrequencyHz - 1e-9 ||
            frequencyHz > maxAllowedHz + 1e-9 ||
            frequencyHz >= NyquistHz)
        {
            return $"A frequência de {PtBr.Number(frequencyHz, 1)} Hz do slot {slotNumber} do canal '{channelId}' " +
                   $"precisa ficar entre {PtBr.Number(MinFrequencyHz, 0)} Hz e {PtBr.Number(maxAllowedHz, 0)} Hz " +
                   $"(abaixo de Nyquist em {PtBr.Number(NyquistHz, 0)} Hz).";
        }

        if (FrequencyStepHz > 0.0)
        {
            double nearestHz = Math.Round(frequencyHz / FrequencyStepHz, MidpointRounding.AwayFromZero) * FrequencyStepHz;
            if (Math.Abs(frequencyHz - nearestHz) > 1e-4)
            {
                return $"A frequência de {PtBr.Number(frequencyHz, 1)} Hz do slot {slotNumber} do canal '{channelId}' " +
                       $"está fora do passo de {PtBr.Number(FrequencyStepHz, 1)} Hz do perfil.";
            }
        }

        if (!double.IsFinite(gainDb) ||
            gainDb < BandGainMinDb - 1e-9 ||
            gainDb > BandGainMaxDb + 1e-9)
        {
            return $"O ganho de {PtBr.Number(gainDb, 2)} dB do slot {slotNumber} do canal '{channelId}' precisa " +
                   $"ficar entre {PtBr.Number(BandGainMinDb, 1)} dB e {PtBr.Number(BandGainMaxDb, 1)} dB.";
        }

        if (BandGainStepDb > 0.0)
        {
            double nearest = Math.Round(gainDb / BandGainStepDb, MidpointRounding.AwayFromZero) * BandGainStepDb;
            if (Math.Abs(gainDb - nearest) > 1e-4)
            {
                return $"O ganho de {PtBr.Number(gainDb, 2)} dB do slot {slotNumber} do canal '{channelId}' está fora " +
                       $"do passo de {PtBr.Number(BandGainStepDb, 2)} dB do perfil.";
            }
        }

        if (!double.IsFinite(q) || !(q > 0.0))
        {
            return $"O Q de {PtBr.Number(q, 3)} do slot {slotNumber} do canal '{channelId}' precisa ser um número " +
                   "finito maior que zero.";
        }

        return null;
    }
}

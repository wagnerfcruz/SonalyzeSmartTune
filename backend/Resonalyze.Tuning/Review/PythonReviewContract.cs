using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;

namespace Resonalyze.Tuning.Review;

/// <summary>How the review's two stages classify a divergence (T29): the sum itself, or the order the candidates were
/// put in. The report never mixes the two — a ranking difference with matching sums is a criterion divergence, and a sum
/// that differs beyond tolerance is a calculation divergence whatever the ranking does.</summary>
public enum PythonReviewDivergenceKind
{
    /// <summary>The complex sums (or the metrics read on them) differ beyond the tolerance, so at least one engine
    /// computes a different junction.</summary>
    Calculation = 0,

    /// <summary>The sums agree within the tolerance, but the engines order the same candidates differently.</summary>
    Criterion = 1
}

/// <summary>One candidate the review evaluates in BOTH engines (T29): the settings the C# solver dials, identified by a
/// stable key. The Python bench receives the same plants, the same chains and the same grid, so both engines multiply
/// the same numbers.</summary>
/// <param name="Key">A stable ordinal key, unique within the review.</param>
/// <param name="FrontShiftTicks">The front's delay relative to the sub, in device ticks.</param>
/// <param name="SubInvert">The subwoofer's polarity is inverted.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB.</param>
/// <param name="RotationDegrees">The rotation dialled on the subwoofer; null for none.</param>
/// <param name="AllPass">The all-pass dialled on the subwoofer; null for none.</param>
public sealed record PythonReviewCandidate(
    string Key,
    int FrontShiftTicks,
    bool SubInvert,
    double SubLevelDb,
    double? RotationDegrees = null,
    AllPassSetting? AllPass = null);

/// <summary>One way's plant as the contract serializes it (T29): the complex response on the junction's decision grid,
/// with nulls where the capture carries nothing. The plant is what a candidate's chain multiplies — the capture with the
/// declared chain already divided out — so the two engines start from the same physical reading.</summary>
/// <param name="PointId">The microphone point, e.g. "p5".</param>
/// <param name="Position">The physical position: "central" (the bench centre: p1, p5, p9), "esquerdo" (left lateral:
/// p2–p4), "direito" (right lateral: p6–p8) or "fora" (a point outside the three ear groups).</param>
/// <param name="TimeOfFlightMs">The way's time of flight from the capture's arrival; information only.</param>
/// <param name="FrequenciesHz">The decision grid, ascending.</param>
/// <param name="Re">The real part of each bin; NaN where the bin is null.</param>
/// <param name="Im">The imaginary part of each bin; NaN where the bin is null.</param>
public sealed record PythonReviewPlant(
    string PointId,
    string Position,
    double TimeOfFlightMs,
    IReadOnlyList<double> FrequenciesHz,
    IReadOnlyList<double> Re,
    IReadOnlyList<double> Im)
{
    /// <summary>The plant of a way's spectrum, with NaN for the null bins.</summary>
    public static PythonReviewPlant Of(string pointId, double timeOfFlightMs, PointSpectrum spectrum)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        var re = new double[spectrum.Count];
        var im = new double[spectrum.Count];
        for (int i = 0; i < spectrum.Count; i++)
        {
            if (spectrum.Values[i] is { } value && double.IsFinite(value.Real) && double.IsFinite(value.Imaginary))
            {
                re[i] = value.Real;
                im[i] = value.Imaginary;
            }
            else
            {
                re[i] = double.NaN;
                im[i] = double.NaN;
            }
        }

        return new PythonReviewPlant(pointId, PositionOf(pointId), timeOfFlightMs, spectrum.FrequenciesHz, re, im);
    }

    /// <summary>The physical position of a point id, by the protocol's own ear groups (Req. 13.11): "central" for
    /// p1, p5 and p9, "esquerdo" for p2–p4, "direito" for p6–p8 and "fora" for anything else.</summary>
    /// <param name="pointId">The point id, with or without a channel prefix.</param>
    public static string PositionOf(string pointId) =>
        WizardPoints.TryCanonical(pointId, out string canonical) && WizardPoints.EarGroupOf(canonical) is { } group
            ? group
            : "fora";

    /// <summary>The plant back as a spectrum; NaN bins read as null.</summary>
    public PointSpectrum ToSpectrum(int sampleRateHz)
    {
        var values = new Complex?[FrequenciesHz.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = double.IsFinite(Re[i]) && double.IsFinite(Im[i]) ? new Complex(Re[i], Im[i]) : null;
        }

        return new PointSpectrum(FrequenciesHz, Array.AsReadOnly(values), sampleRateHz);
    }
}

/// <summary>One side's plants as the contract serializes them (T29): the sub's and the midbass's plant at each point,
/// the side's own front delay and the side's own midbass crossover.</summary>
/// <param name="SideDelayMs">The delay the side's own front channel already carries, in ms.</param>
/// <param name="MidbassHighPass">The side's own midbass high-pass; null for none.</param>
/// <param name="MidbassLowPass">The side's own midbass low-pass; null for none.</param>
/// <param name="Sub">The subwoofer's plant at each point of this side.</param>
/// <param name="Midbass">The midbass's plant at each point of this side, in the same order.</param>
public sealed record PythonReviewSide(
    double SideDelayMs,
    PythonReviewFilter? MidbassHighPass,
    PythonReviewFilter? MidbassLowPass,
    IReadOnlyList<PythonReviewPlant> Sub,
    IReadOnlyList<PythonReviewPlant> Midbass);

/// <summary>One crossover edge as the contract serializes it (T29): family, slope and corner, exactly as the DSP dials
/// it. The Python bench realizes the same edge with its own biquad synthesis, so a divergence in the filter itself is a
/// calculation divergence the first stage catches.</summary>
/// <param name="Family">"Butterworth", "LinkwitzRiley", "Bessel" or "Chebyshev".</param>
/// <param name="SlopeDbPerOctave">The slope, in dB/octave.</param>
/// <param name="FrequencyHz">The corner, in Hz.</param>
public sealed record PythonReviewFilter(string Family, int SlopeDbPerOctave, double FrequencyHz)
{
    /// <summary>The filter as the contract writes it.</summary>
    public static PythonReviewFilter? Of(FilterSetting? filter) => filter is null ? null : new(
        filter.Family.ToString(),
        filter.SlopeDbPerOctave,
        filter.FrequencyHz);

    /// <summary>The filter back as the solver's own setting; null when the contract names no filter or a family the
    /// engine does not have.</summary>
    public FilterSetting? ToSetting() =>
        Enum.TryParse<Resonalyze.Dsp.CrossoverFilterFamily>(Family, out var family) &&
        Enum.IsDefined(family)
            ? new FilterSetting(family, SlopeDbPerOctave, FrequencyHz)
            : null;

    /// <summary>The setting of a filter the contract may not carry.</summary>
    public static FilterSetting? SettingOf(PythonReviewFilter? filter) => filter?.ToSetting();
}

/// <summary>One PEQ band as the contract serializes it (T29), already in the RBJ convention the C# simulator computes
/// in, so the Python bench needs no convention of its own.</summary>
/// <param name="Type">"Peaking", "LowShelf", "HighShelf", "AllPassFirstOrder" or "AllPassSecondOrder".</param>
/// <param name="FrequencyHz">The band's frequency, in Hz.</param>
/// <param name="Q">The band's Q in the RBJ convention.</param>
/// <param name="GainDb">The band's gain, in dB; zero for an all-pass.</param>
public sealed record PythonReviewPeqBand(string Type, double FrequencyHz, double Q, double GainDb);

/// <summary>One channel's chain as the contract serializes it (T29): the factors the candidate dials, resolved exactly
/// as <see cref="SubIntegrationSolver.ChainsFor"/> applies them. The Python bench multiplies the same factors in its own
/// order, so the first stage compares the product, not the recipe.</summary>
/// <param name="HighPass">The high-pass dialled; null for none.</param>
/// <param name="LowPass">The low-pass dialled; null for none.</param>
/// <param name="Peq">The PEQ bands, in the RBJ convention; empty for none.</param>
/// <param name="Invert">The polarity is at 180°.</param>
/// <param name="GainDb">The output gain, in dB.</param>
/// <param name="DelayMs">The output delay, in ms.</param>
/// <param name="RotationDegrees">The rotation dialled; null for none.</param>
/// <param name="RotationReferenceHz">The crossover the rotation is stated at.</param>
/// <param name="RotationLaw">The law that realizes the rotation: "helix", "constant", "allPassAtReference" or
/// "fixedReference"; null when the chain dials no rotation.</param>
/// <param name="RotationLawOrder">The rotation law's all-pass order; 0 for a constant law.</param>
/// <param name="RotationLawQ">The rotation law's Q; 1 for a constant law.</param>
/// <param name="RotationLawFixedHz">The fixed reference of a fixed-reference law; null otherwise.</param>
/// <param name="AllPass">The dialled all-pass; null for none.</param>
public sealed record PythonReviewChain(
    PythonReviewFilter? HighPass,
    PythonReviewFilter? LowPass,
    IReadOnlyList<PythonReviewPeqBand> Peq,
    bool Invert,
    double GainDb,
    double DelayMs,
    double? RotationDegrees,
    double RotationReferenceHz,
    string? RotationLaw,
    int RotationLawOrder,
    double RotationLawQ,
    double? RotationLawFixedHz,
    PythonReviewAllPass? AllPass);

/// <summary>An all-pass as the contract serializes it (T29).</summary>
/// <param name="Order">1 or 2.</param>
/// <param name="FrequencyHz">The corner, in Hz.</param>
/// <param name="Q">The width of a second-order section.</param>
public sealed record PythonReviewAllPass(int Order, double FrequencyHz, double Q);

/// <summary>The whole dual-engine review's input (T29): the plants, the profile's grid, the junction's class, the
/// chains each candidate dials and the candidates themselves. This is the ONE contract both engines read, so a divergence
/// can never be blamed on one engine having received a different input.</summary>
/// <param name="ContractVersion">The contract's version; "1" today.</param>
/// <param name="JunctionClassName">The junction's class name, e.g. "grave".</param>
/// <param name="ProcessorSampleRateHz">The rate the DSP's filters run at.</param>
/// <param name="CaptureSampleRateHz">The rate the captures were taken at.</param>
/// <param name="DelayStepMs">The device's delay step, in ms.</param>
/// <param name="MaxDelayTicks">The device's delay ceiling, in ticks.</param>
/// <param name="LargestInternalDelayMs">The front block's largest internal delay, in ms.</param>
/// <param name="SubLevelHighDb">The ceiling of the sub's relative level, in dB.</param>
/// <param name="GainMinDb">The device's lowest gain, in dB.</param>
/// <param name="GainMaxDb">The device's highest gain, in dB.</param>
/// <param name="GainStepDb">The device's gain step, in dB.</param>
/// <param name="BesselCornerScale">The profile's verified Bessel corner scale; 1 when not verified.</param>
/// <param name="Left">The left side.</param>
/// <param name="Right">The right side.</param>
/// <param name="SubHighPass">The subwoofer's high-pass the candidates dial; null for none.</param>
/// <param name="SubLowPass">The subwoofer's low-pass the candidates dial; null for none.</param>
/// <param name="SharedMidbassHighPass">The shared midbass high-pass a side without its own falls back to; null for none.</param>
/// <param name="SharedMidbassLowPass">The shared midbass low-pass a side without its own falls back to; null for none.</param>
/// <param name="TargetDb">The target in dB per bin of the decision grid; null entries mean "no target here"; null for a
/// flat 0 dB target.</param>
/// <param name="Candidates">The candidates both engines evaluate, each with its resolved chains.</param>
public sealed record PythonReviewInput(
    string ContractVersion,
    string JunctionClassName,
    int ProcessorSampleRateHz,
    int CaptureSampleRateHz,
    double DelayStepMs,
    int MaxDelayTicks,
    double LargestInternalDelayMs,
    double SubLevelHighDb,
    double GainMinDb,
    double GainMaxDb,
    double GainStepDb,
    double BesselCornerScale,
    PythonReviewSide Left,
    PythonReviewSide Right,
    PythonReviewFilter? SubHighPass,
    PythonReviewFilter? SubLowPass,
    PythonReviewFilter? SharedMidbassHighPass,
    PythonReviewFilter? SharedMidbassLowPass,
    IReadOnlyList<double?>? TargetDb,
    IReadOnlyList<PythonReviewCandidateChains> Candidates)
{
    /// <summary>The contract's version.</summary>
    public const string CurrentVersion = "1";

    /// <summary>Serializes the input as the JSON the Python bench reads: invariant, camelCase, with NaN written as
    /// <c>null</c> so no non-finite number ever crosses the boundary.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, PythonReviewJson.Options);

    /// <summary>Reads the input back from the JSON the bench's answer carries.</summary>
    public static PythonReviewInput? FromJson(string json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<PythonReviewInput>(json, PythonReviewJson.Options);
}

/// <summary>One candidate with its chains resolved (T29): the subwoofer's chain and each side's midbass chain, exactly
/// as the C# engine applies them, so the Python bench multiplies the same factors.</summary>
/// <param name="Key">The candidate's stable key.</param>
/// <param name="FrontShiftTicks">The front's delay relative to the sub, in device ticks.</param>
/// <param name="SubInvert">The subwoofer's polarity is inverted.</param>
/// <param name="SubLevelDb">The subwoofer's level relative to the front, in dB.</param>
/// <param name="SubGainDb">The subwoofer's physical gain, in dB.</param>
/// <param name="FrontGainDb">The front's physical gain, in dB.</param>
/// <param name="SubChain">The subwoofer's chain.</param>
/// <param name="LeftChain">The left midbass's chain.</param>
/// <param name="RightChain">The right midbass's chain.</param>
public sealed record PythonReviewCandidateChains(
    string Key,
    int FrontShiftTicks,
    bool SubInvert,
    double SubLevelDb,
    double SubGainDb,
    double FrontGainDb,
    PythonReviewChain SubChain,
    PythonReviewChain LeftChain,
    PythonReviewChain RightChain);

/// <summary>
/// The JSON of the review's contract (T29): one set of options for both directions, camelCase, and a converter that
/// writes every non-finite double as <c>null</c> and reads <c>null</c> back as NaN. No NaN or infinity ever crosses the
/// boundary, so the bench's answer is always valid JSON and the C# side never has to parse a named literal.
/// </summary>
public static class PythonReviewJson
{
    private static readonly JsonSerializerOptions OptionsField = Create();

    /// <summary>The options the review's JSON uses.</summary>
    public static JsonSerializerOptions Options => OptionsField;

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new FiniteDoubleConverter());
        options.Converters.Add(new FiniteNullableDoubleConverter());
        options.MakeReadOnly();
        return options;
    }
}

/// <summary>Writes a double as a JSON number, or as <c>null</c> when it is not finite; reads <c>null</c> back as NaN.</summary>
public sealed class FiniteDoubleConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? double.NaN : reader.GetDouble();

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (double.IsFinite(value))
        {
            writer.WriteNumberValue(value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}

/// <summary>Writes a nullable double as a JSON number, or as <c>null</c> when it is null or not finite; reads
/// <c>null</c> back as null.</summary>
public sealed class FiniteNullableDoubleConverter : JsonConverter<double?>
{
    public override double? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? null : reader.GetDouble();

    public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is { } number && double.IsFinite(number))
        {
            writer.WriteNumberValue(number);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}

/// <summary>
/// Builds the review's contract from the solver's own request (T29): the same plants, the same profile grid, the same
/// junction class and the same chains <see cref="SubIntegrationSolver"/> applies, serialized once so both engines read
/// one input. The builder is pure — it never runs the solver — and the chains are resolved by the solver's own
/// <see cref="SubIntegrationSolver.ChainsFor"/>, so the bench cannot re-derive a different chain from the request.
/// </summary>
public static class PythonReviewContract
{
    /// <summary>
    /// The contract of <paramref name="request"/> over <paramref name="candidates"/>: the plants, the grid, the class
    /// and each candidate's resolved chains.
    /// </summary>
    /// <param name="request">The junction's request, the same one the C# engine solves.</param>
    /// <param name="candidates">The candidates both engines evaluate.</param>
    /// <param name="captureSampleRateHz">The rate the captures were taken at; the plants' own rate when null.</param>
    /// <exception cref="ArgumentNullException">The request, a side or a candidate is null.</exception>
    /// <exception cref="ArgumentException">A candidate's key repeats, or a side's plants differ in count.</exception>
    public static PythonReviewInput Build(
        SubSolveRequest request, IReadOnlyList<PythonReviewCandidate> candidates, int? captureSampleRateHz = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Left);
        ArgumentNullException.ThrowIfNull(request.Right);
        ArgumentNullException.ThrowIfNull(candidates);
        for (int i = 0; i < candidates.Count; i++)
        {
            ArgumentNullException.ThrowIfNull(candidates[i], $"candidates[{i}]");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (PythonReviewCandidate candidate in candidates)
        {
            if (!seen.Add(candidate.Key))
            {
                throw new ArgumentException(
                    $"A chave do candidato '{candidate.Key}' aparece mais de uma vez na revisão.", nameof(candidates));
            }
        }

        JunctionClass junction = request.JunctionClass ?? JunctionClass.Bass;
        DeviceGrid grid = request.Profile.Grid;
        int captureRate = captureSampleRateHz ?? request.Left.Points.FirstOrDefault()?.Sub.Spectrum.SampleRateHz
            ?? request.Right.Points.FirstOrDefault()?.Sub.Spectrum.SampleRateHz ?? grid.ProcessorSampleRateHz;

        var chains = new List<PythonReviewCandidateChains>(candidates.Count);
        foreach (PythonReviewCandidate candidate in candidates)
        {
            double shiftMs = grid.DelayMs(candidate.FrontShiftTicks);
            RotationChoice? rotation = RotationOf(request, junction, candidate.RotationDegrees);
            AllPassChoice? allPass = AllPassOf(candidate.AllPass);
            (double subGainDb, double frontGainDb) =
                SubIntegrationSolver.RealizableGains(candidate.SubLevelDb, request.Filters.SubLevelHighDb, grid);
            (ChannelChain sub, ChannelChain left, ChannelChain right) = SubIntegrationSolver.ChainsFor(
                request, junction, shiftMs, subGainDb, frontGainDb, candidate.SubInvert, rotation, allPass);
            chains.Add(new PythonReviewCandidateChains(
                candidate.Key,
                candidate.FrontShiftTicks,
                candidate.SubInvert,
                candidate.SubLevelDb,
                subGainDb,
                frontGainDb,
                ChainOf(sub, request, junction),
                ChainOf(left, request, junction),
                ChainOf(right, request, junction)));
        }

        return new PythonReviewInput(
            ContractVersion: PythonReviewInput.CurrentVersion,
            JunctionClassName: junction.Name,
            ProcessorSampleRateHz: grid.ProcessorSampleRateHz,
            CaptureSampleRateHz: captureRate,
            DelayStepMs: grid.DelayStepMs,
            MaxDelayTicks: grid.MaxDelayTicks,
            LargestInternalDelayMs: request.Front.LargestInternalDelayMs,
            SubLevelHighDb: request.Filters.SubLevelHighDb,
            GainMinDb: grid.Gain.MinDb,
            GainMaxDb: grid.Gain.MaxDb,
            GainStepDb: grid.Gain.StepDb,
            BesselCornerScale: ChainSimulator.BesselCornerScaleOf(request.Profile),
            Left: SideOf(request.Left, request),
            Right: SideOf(request.Right, request),
            SubHighPass: PythonReviewFilter.Of(request.Filters.SubHighPass),
            SubLowPass: PythonReviewFilter.Of(request.Filters.SubLowPass),
            SharedMidbassHighPass: PythonReviewFilter.Of(request.Filters.MidbassHighPass),
            SharedMidbassLowPass: PythonReviewFilter.Of(request.Filters.MidbassLowPass),
            TargetDb: request.TargetDb,
            Candidates: Array.AsReadOnly(chains.ToArray()));
    }

    /// <summary>The contract's plants back as the solver's own request, so a test can round-trip the input through the
    /// JSON and re-run the C# engine on what came back.</summary>
    /// <param name="input">The contract.</param>
    /// <param name="profile">The profile the grid comes from.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The contract names a junction class or a filter family the engine does not
    /// have.</exception>
    public static SubSolveRequest ToRequest(PythonReviewInput input, DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(profile);

        JunctionClass? junction = JunctionClass.All.FirstOrDefault(
            candidate => string.Equals(candidate.Name, input.JunctionClassName, StringComparison.Ordinal));
        if (junction is null)
        {
            throw new ArgumentException(
                $"A classe de junção '{input.JunctionClassName}' não existe.", nameof(input));
        }

        return new SubSolveRequest(
            Left: SideOf(input.Left, input.CaptureSampleRateHz),
            Right: SideOf(input.Right, input.CaptureSampleRateHz),
            Filters: new SubFilters(
                SubHighPass: PythonReviewFilter.SettingOf(input.SubHighPass),
                SubLowPass: PythonReviewFilter.SettingOf(input.SubLowPass),
                MidbassHighPass: PythonReviewFilter.SettingOf(input.SharedMidbassHighPass),
                MidbassLowPass: PythonReviewFilter.SettingOf(input.SharedMidbassLowPass),
                SubLevelHighDb: input.SubLevelHighDb),
            Profile: profile,
            Front: new FrontBlock(input.LargestInternalDelayMs),
            JunctionClass: junction,
            TargetDb: input.TargetDb);
    }

    private static PythonReviewSide SideOf(JunctionSide side, SubSolveRequest request)
    {
        var sub = new List<PythonReviewPlant>(side.Points.Count);
        var mid = new List<PythonReviewPlant>(side.Points.Count);
        foreach (JunctionPoint point in side.Points)
        {
            sub.Add(PythonReviewPlant.Of(point.PointId, point.Sub.TimeOfFlightMs, point.Sub.Spectrum));
            mid.Add(PythonReviewPlant.Of(point.PointId, point.Midbass.TimeOfFlightMs, point.Midbass.Spectrum));
        }

        return new PythonReviewSide(
            side.SideDelayMs,
            PythonReviewFilter.Of(side.Filters?.HighPass),
            PythonReviewFilter.Of(side.Filters?.LowPass),
            Array.AsReadOnly(sub.ToArray()),
            Array.AsReadOnly(mid.ToArray()));
    }

    private static JunctionSide SideOf(PythonReviewSide side, int sampleRateHz)
    {
        if (side.Sub.Count != side.Midbass.Count)
        {
            throw new ArgumentException(
                "Cada ponto do lado precisa da planta do sub e do midbass.", nameof(side));
        }

        var points = new List<JunctionPoint>(side.Sub.Count);
        for (int i = 0; i < side.Sub.Count; i++)
        {
            PythonReviewPlant sub = side.Sub[i];
            PythonReviewPlant mid = side.Midbass[i];
            points.Add(new JunctionPoint(
                sub.PointId,
                new WayPlant(sub.PointId, sub.TimeOfFlightMs, sub.ToSpectrum(sampleRateHz)),
                new WayPlant(mid.PointId, mid.TimeOfFlightMs, mid.ToSpectrum(sampleRateHz))));
        }

        return new JunctionSide(
            Array.AsReadOnly(points.ToArray()),
            side.SideDelayMs,
            new MidbassFilters(
                PythonReviewFilter.SettingOf(side.MidbassHighPass),
                PythonReviewFilter.SettingOf(side.MidbassLowPass)));
    }

    private static PythonReviewChain ChainOf(ChannelChain chain, SubSolveRequest request, JunctionClass junction)
    {
        IPhaseRotationLaw law = ChainSimulator.LawFor(request.Profile);
        DeclaredPeqBank bank = chain.AsDeclared().ResolvedPeqBank;
        var peq = new List<PythonReviewPeqBand>(bank.Slots.Count);
        foreach (PeqBand band in bank.ActiveBands())
        {
            peq.Add(new PythonReviewPeqBand(
                band.Type.ToString(), band.FrequencyHz, band.Q, band.GainDb));
        }

        string? lawName = chain.RotationDegrees is null ? null : LawNameOf(law);
        return new PythonReviewChain(
            HighPass: PythonReviewFilter.Of(chain.HighPass),
            LowPass: PythonReviewFilter.Of(chain.LowPass),
            Peq: Array.AsReadOnly(peq.ToArray()),
            Invert: chain.Invert,
            GainDb: chain.GainDb,
            DelayMs: chain.DelayMs,
            RotationDegrees: chain.RotationDegrees,
            RotationReferenceHz: chain.RotationReferenceHz,
            RotationLaw: lawName,
            RotationLawOrder: lawName is null ? 0 : law.Fact.AllPassOrder,
            RotationLawQ: lawName is null ? 1.0 : law.Fact.Q,
            RotationLawFixedHz: lawName is null ? null : law.Fact.FixedReferenceHz,
            AllPass: chain.AllPass is { } allPass
                ? new PythonReviewAllPass(allPass.Order, allPass.FrequencyHz, allPass.Q)
                : null);
    }

    private static string LawNameOf(IPhaseRotationLaw law) => law switch
    {
        HelixLaw => "helix",
        ConstantLaw => "constant",
        FixedReferenceLaw => "fixedReference",
        AllPassAtReferenceLaw => "allPassAtReference",
        _ => "helix"
    };

    private static RotationChoice? RotationOf(
        SubSolveRequest request, JunctionClass junction, double? degrees) =>
        degrees is { } angle && angle > 0.0
            ? new RotationChoice(angle, SubIntegrationSolver.RotationReferenceOf(request, junction), null, 0.0)
            : null;

    private static AllPassChoice? AllPassOf(AllPassSetting? setting) => setting is null ? null : new AllPassChoice(
        setting,
        new AllPassSpec(
            setting.Order == 1 ? AllPassType.FirstOrder : AllPassType.SecondOrder,
            setting.FrequencyHz,
            setting.Order == 1 ? 1.0 : setting.Q),
        0.0);
}

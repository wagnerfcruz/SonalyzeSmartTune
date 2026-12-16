using System.Numerics;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tuning.Verification;

/// <summary>
/// The verification (Req. 23.1–23.3): compares each measured sum — the four guided ones and any channel or group by id — with
/// what the applied configuration predicts, reads the error of every junction band the sum crosses, approves at 1 dB, and
/// suggests the causes of a difference ordered by how much each explains.
/// </summary>
/// <remarks>
/// The prediction and the measurement are read by the SAME reader on the SAME grid (<see cref="TransferReader"/>), so the
/// difference the report shows is the DSP's and the room's, never a difference between two ways of reading. Nothing here
/// touches a display curve or a junction's own short window: those are the engine's decisions, and the verification is
/// checking the engine's output against a microphone, not re-deciding either (Req. 5.10).
/// </remarks>
public static class VerificationService
{
    /// <summary>The bands each predefined sum is compared in: the junctions its channels actually cross.</summary>
    private static readonly IReadOnlyDictionary<SumKind, IReadOnlyList<JunctionClass>> SumBands =
        new Dictionary<SumKind, IReadOnlyList<JunctionClass>>
        {
            [SumKind.SubMidbassLeft] = [JunctionClass.Bass],
            [SumKind.SubMidbassRight] = [JunctionClass.Bass],
            [SumKind.FrontLeftRight] = [JunctionClass.MidbassMid, JunctionClass.MidTweeter],
            [SumKind.System] = [JunctionClass.Bass, JunctionClass.MidbassMid, JunctionClass.MidTweeter]
        };

    /// <summary>
    /// Verifies the applied configuration against the round's sums.
    /// </summary>
    /// <param name="inputs">The round, the applied version, the profile and the captures.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static VerificationReport Verify(VerificationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var refusals = new List<CaptureIssue>();
        IReadOnlyList<ChannelPlant> plants = SumPredictor.Plants(inputs, refusals);

        var sums = new List<SumComparison>();
        var causeTargets = new List<CauseTarget>();
        foreach (CaptureDocument capture in SumCaptures(inputs))
        {
            SumComparison? comparison = Compare(inputs, plants, capture, causeTargets);
            if (comparison is not null)
            {
                sums.Add(comparison);
            }
        }

        var ordered = Array.AsReadOnly(sums.OrderBy(sum => sum.Key, StringComparer.Ordinal).ToArray());
        bool passed = ordered.Count > 0 && ordered.All(sum => sum.MagnitudePassed);
        IReadOnlyList<CauseHypothesis> causes = passed
            ? Array.Empty<CauseHypothesis>()
            : CauseSearch.Search(inputs, plants, causeTargets);

        return new VerificationReport(passed, inputs.Context, ordered, causes, VariantLeveler.Level(inputs, plants));
    }

    /// <summary>
    /// The verification sums the user asked for: the ones named in <see cref="VerificationInputs.TargetSumIds"/>, or every
    /// verification sum of the round when none was named. Only the round's own captures are read.
    /// </summary>
    /// <param name="inputs">The round and the captures.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputs"/> is null.</exception>
    public static IReadOnlyList<CaptureDocument> SumCaptures(VerificationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        HashSet<string>? requested = inputs.TargetSumIds is { Count: > 0 } ids
            ? new HashSet<string>(ids, StringComparer.Ordinal)
            : null;

        return Array.AsReadOnly(inputs.Captures
            .Where(capture => string.Equals(capture.RoundId, inputs.Context.RoundId, StringComparison.Ordinal))
            .Where(capture => capture.Kind == CaptureKind.VerificationSum ||
                              (requested is not null && requested.Contains(capture.Id)))
            .Where(capture => requested is null || requested.Contains(capture.Id))
            .OrderBy(capture => capture.Id, StringComparer.Ordinal)
            .ToArray());
    }

    /// <summary>The junction bands a sum is compared in, by its kind; resolved from its members for a sum named by id.</summary>
    /// <param name="sum">The sum's kind; null for a channel or group.</param>
    /// <param name="members">The channels that played, for a sum named by id.</param>
    /// <param name="inputs">The car, for the roles the bands follow.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<JunctionClass> BandsOf(
        SumKind? sum, IReadOnlyList<string> members, VerificationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(inputs);

        if (sum is { } kind && SumBands.TryGetValue(kind, out IReadOnlyList<JunctionClass>? bands))
        {
            return bands;
        }

        // A sum named by id is read where its own channels cross: the bass when a subwoofer plays with a midbass, the upper
        // two when the front block plays.
        bool hasSub = members.Any(id => inputs.RoleOf(id) == ChannelRole.Subwoofer);
        bool hasMidbass = members.Any(id => inputs.RoleOf(id) == ChannelRole.Midbass);
        bool hasMidrange = members.Any(id => inputs.RoleOf(id) == ChannelRole.Midrange);
        bool hasTweeter = members.Any(id => inputs.RoleOf(id) == ChannelRole.Tweeter);

        var resolved = new List<JunctionClass>(3);
        if (hasSub && hasMidbass)
        {
            resolved.Add(JunctionClass.Bass);
        }

        if (hasMidbass && hasMidrange)
        {
            resolved.Add(JunctionClass.MidbassMid);
        }

        if (hasMidrange && hasTweeter)
        {
            resolved.Add(JunctionClass.MidTweeter);
        }

        return resolved.Count > 0 ? Array.AsReadOnly(resolved.ToArray()) : JunctionClass.All;
    }

    /// <summary>
    /// Compares one measured sum with its prediction at the same point and records what a cause search needs to score a later
    /// change against it. Null when the sum's target cannot be resolved or the prediction has no member to build from.
    /// </summary>
    private static SumComparison? Compare(
        VerificationInputs inputs,
        IReadOnlyList<ChannelPlant> plants,
        CaptureDocument capture,
        ICollection<CauseTarget> causeTargets)
    {
        if (!SumTarget.TryResolve(capture.Sum, capture.GroupId, capture.MemberChannelIds, inputs.Project.Car, out SumTarget target))
        {
            return null;
        }

        string pointId;
        if (!WizardPoints.TryCanonical(capture.PointId, capture.ChannelId, out pointId) &&
            !WizardPoints.TryCanonical(capture.PointId, out pointId))
        {
            return null;
        }

        var chains = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        foreach (string channelId in target.MemberChannelIds)
        {
            if (inputs.AppliedConfig(channelId) is { } applied)
            {
                chains[channelId] = SumPredictor.ChainOf(applied, inputs.Profile, inputs.RoleOf(channelId));
            }
        }

        PredictedSum? predicted = SumPredictor.Sum(inputs.Profile, plants, chains, target.MemberChannelIds, pointId);
        if (predicted is null)
        {
            return null;
        }

        double[] impulse = Float32Base64.DecodeToDoubles(capture.ImpulseFloat32Base64);
        PointSpectrum measured = TransferReader.Read(impulse, capture.SampleRateHz, predicted.Spectrum.FrequenciesHz);

        var bands = new List<SumBand>();
        var failing = new List<JunctionClass>();
        IReadOnlyList<JunctionClass> crossing = BandsOf(capture.Sum, target.MemberChannelIds, inputs);
        double worst = double.NegativeInfinity;
        foreach (JunctionClass junction in crossing)
        {
            (double low, double high) = VerificationTolerances.BandOf(junction);
            ErrorReading reading = VerificationErrorReader.Read(predicted.Spectrum, measured, low, high, inputs.FrameworkDb);
            double? error = reading.IsUnreadable ? null : reading.RmsErrorDb;
            bands.Add(new SumBand(
                junction.Name,
                error,
                Dip(predicted.Spectrum, junction),
                Dip(measured, junction),
                reading.ArrivalDifferenceMs,
                reading.Bins));

            if (error is null)
            {
                continue;
            }

            worst = Math.Max(worst, error.Value);

            // A band takes part in the cause search whenever it FAILS, and a band fails for either of the two reasons the verdict
            // has: the sum difference over the bar, or the sums displaced past the tolerance. Collecting only the first would
            // leave a sum refused for its displacement with no cause to explain it — the exact mistake Req. 23.3 names.
            if (!reading.Approved)
            {
                failing.Add(junction);
            }
        }

        double? worstError = double.IsNegativeInfinity(worst) ? null : worst;
        if (failing.Count > 0)
        {
            causeTargets.Add(new CauseTarget(
                target.Key,
                target.MemberChannelIds,
                pointId,
                Array.AsReadOnly(failing.ToArray()),
                measured,
                chains));
        }

        return new SumComparison(
            capture.Sum,
            capture.GroupId,
            target.MemberChannelIds,
            pointId,
            Array.AsReadOnly(bands.ToArray()),
            worstError,
            MeasurementArrival(impulse, capture.SampleRateHz),
            capture.Id);
    }

    /// <summary>
    /// The Vale of one response in one junction: the worst deviation inside the class's dip band from the level fitted over its
    /// fit band. The fit is the response's own level, so a Vale of −6 dB means the sum dips 6 dB below where its own fit band
    /// sits — the reading a user makes of the graph, not a comparison with an external target the verification does not have.
    /// </summary>
    private static double? Dip(PointSpectrum spectrum, JunctionClass junction)
    {
        double[] magnitudes = spectrum.MagnitudeDb();
        IReadOnlyList<double?> target = Array.ConvertAll(magnitudes, value =>
            double.IsNaN(value) ? (double?)null : 0.0);
        double dip = JunctionMetrics.DipDb(spectrum.Values, spectrum.FrequenciesHz, target, junction);
        return double.IsNaN(dip) || double.IsInfinity(dip) ? null : dip;
    }

    /// <summary>The measured sum's arrival, in ms after the loopback reference: the index of the impulse's own peak.</summary>
    private static double? MeasurementArrival(double[] impulse, int sampleRateHz)
    {
        if (impulse.Length == 0 || sampleRateHz <= 0)
        {
            return null;
        }

        int peak = 0;
        double best = 0.0;
        for (int i = 0; i < impulse.Length; i++)
        {
            double magnitude = Math.Abs(impulse[i]);
            if (magnitude > best)
            {
                best = magnitude;
                peak = i;
            }
        }

        return peak * 1000.0 / sampleRateHz;
    }
}
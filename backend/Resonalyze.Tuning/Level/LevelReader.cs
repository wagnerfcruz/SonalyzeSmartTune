using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Fingerprint;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;

namespace Resonalyze.Tuning.Level;

/// <summary>One capture the level reader reads.</summary>
/// <param name="ChannelId">The channel that played.</param>
/// <param name="PointId">The microphone point.</param>
/// <param name="Impulse">The impulse response, with t = 0 at the loopback, so captures at one point share a time origin.</param>
/// <param name="SampleRateHz">The capture's rate.</param>
/// <param name="Residual">The chain that was active when the capture was taken, already reduced to the stages the capture
/// did not remove (<see cref="ChainDeembedder.Residual"/>).</param>
public sealed record LevelCapture(
    string ChannelId, string PointId, IReadOnlyList<double> Impulse, int SampleRateHz, DeclaredChain Residual);

/// <summary>
/// The level reader (design C5): turns each capture into the linear-bin spectrum the channel will have with the proposed
/// chain, before its gain. Every capture at a point is read through one window — from 5 ms before the point's earliest peak
/// to 500 ms after it, the last tenth tapered by a half cosine — and zero-padded to a power of two, so the point's channels
/// keep their relative timing. The capture's chain is divided out (a bin where it sits below −40 dB has no plant), and the
/// proposed chain with its gain at 0 dB is multiplied in. A bin without plant where the proposed chain itself sits at or
/// below −40 dB carries nothing and reads 0, so the system's sum keeps its data where a channel is filtered away; inside
/// the channel's band it stays null. Rear fill is the rear planner's and is not read.
/// </summary>
public static class LevelReader
{
    /// <summary>
    /// Reads <paramref name="captures"/> of <paramref name="channels"/> through the proposed <paramref name="chains"/>.
    /// One input per channel, in ordinal id order, with its points in ordinal order and its proposed filters and gain; a
    /// channel whose captures were all refused, or that has none, comes back without points. A refused capture or channel
    /// is a Warning in <paramref name="messages"/>: no chain proposed, an impulse that is empty, silent or not a number, a
    /// PEQ bank nobody declared on the proposed chain or on the capture's (<see cref="LevelCodes.PeqUnknown"/>), a rotation
    /// the profile's law does not realize, or a rate other than the one most captures share.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">A channel or capture is null, an id is empty or repeated, a capture names an
    /// unknown channel, or a capture has no impulse or no chain.</exception>
    public static IReadOnlyList<LevelChannelInput> Read(
        IReadOnlyList<ChannelSetup> channels,
        IReadOnlyList<LevelCapture> captures,
        IReadOnlyDictionary<string, ChannelChain> chains,
        DeviceProfile profile,
        ICollection<WizardMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(captures);
        ArgumentNullException.ThrowIfNull(chains);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(messages);
        SortedDictionary<string, ChannelSetup> setups = Validate(channels, captures);

        int processorRate = profile.Grid.ProcessorSampleRateHz;

        // The rotation law is the profile's VERIFIED one, or null: a chain that dials a rotation on an unverified profile is
        // refused below instead of being simulated with an assumed law (Req. 12.7).
        IPhaseRotationLaw? law = ChainSimulator.VerifiedLawFor(profile);
        double bessel = ChainSimulator.BesselCornerScaleOf(profile);

        // The channels that can be read, with the chain they will play through.
        var readable = new Dictionary<string, ChannelChain>(StringComparer.Ordinal);
        foreach (ChannelSetup channel in setups.Values.Where(c => c.Role != ChannelRole.Rear))
        {
            if (!chains.TryGetValue(channel.ChannelId, out ChannelChain? chain) || chain is null)
            {
                messages.Add(Warning(
                    LevelCodes.NoChain,
                    $"O canal {channel.ChannelId} não tem a cadeia proposta; as capturas dele ficaram fora dos níveis."));
                continue;
            }

            if (Unsimulable(chain.PeqBank, chain.RotationDegrees, chain.RotationReferenceHz, processorRate, law) is { } why)
            {
                messages.Add(Warning(
                    why.Code,
                    $"A cadeia proposta para o canal {channel.ChannelId} não pode ser simulada: {why.Reason}. " +
                    "As capturas dele ficaram fora dos níveis."));
                continue;
            }

            readable[channel.ChannelId] = chain;
        }

        // The captures that can be read, refused one by one with the reason.
        var accepted = new List<LevelCapture>();
        foreach (LevelCapture capture in captures
                     .Where(c => readable.ContainsKey(c.ChannelId))
                     .OrderBy(c => c.ChannelId, StringComparer.Ordinal)
                     .ThenBy(c => c.PointId, StringComparer.Ordinal))
        {
            if (capture.SampleRateHz <= 0 || capture.Impulse.Count == 0 || capture.Impulse.Any(x => !double.IsFinite(x)) ||
                capture.Impulse.All(x => x == 0.0))
            {
                messages.Add(Warning(
                    LevelCodes.InvalidImpulse,
                    $"A captura {capture.PointId} do canal {capture.ChannelId} não tem um impulso válido (vazio, sem sinal, " +
                    "com valores que não são números ou sem taxa); ela ficou fora dos níveis."));
                continue;
            }

            DeclaredChain residual = capture.Residual;
            if (Unsimulable(residual.PeqBank, residual.RotationDegrees, residual.RotationReferenceHz, processorRate, law) is { } why)
            {
                messages.Add(Warning(
                    why.Code,
                    $"A cadeia ativa na captura {capture.PointId} do canal {capture.ChannelId} não pode ser removida: {why.Reason}. " +
                    "A captura ficou fora dos níveis."));
                continue;
            }

            accepted.Add(capture);
        }

        // One rate for every capture, so every point is read on one layout: the rate most captures share (the higher on a tie).
        int rate = accepted.Count == 0
            ? 0
            : accepted.GroupBy(c => c.SampleRateHz)
                .OrderByDescending(group => group.Count())
                .ThenByDescending(group => group.Key)
                .First().Key;
        foreach (LevelCapture capture in accepted.Where(c => c.SampleRateHz != rate).ToArray())
        {
            messages.Add(Warning(
                LevelCodes.RateMismatch,
                $"A captura {capture.PointId} do canal {capture.ChannelId} foi feita a {PtBr.Number(capture.SampleRateHz)} Hz, " +
                $"e as demais a {PtBr.Number(rate)} Hz; ela ficou fora dos níveis."));
            accepted.Remove(capture);
        }

        var points = new Dictionary<string, List<LevelPointResponse>>(StringComparer.Ordinal);
        if (accepted.Count > 0)
        {
            var layout = new WindowLayout(rate);
            var candidates = readable.ToDictionary(
                pair => pair.Key,
                pair => CandidateResponse(pair.Value, layout, processorRate, law, bessel),
                StringComparer.Ordinal);
            foreach (IGrouping<string, LevelCapture> atPoint in accepted.GroupBy(c => c.PointId, StringComparer.Ordinal))
            {
                int[] peaks = atPoint.Select(c => FilteredImpulse.FindPeakIndex(c.Impulse)).ToArray();
                int start = peaks.Min() - layout.Pre;
                foreach (LevelCapture capture in atPoint)
                {
                    LevelSpectrum spectrum = ReadOne(capture, start, layout, candidates[capture.ChannelId], processorRate, law, bessel);
                    if (!points.TryGetValue(capture.ChannelId, out List<LevelPointResponse>? list))
                    {
                        points[capture.ChannelId] = list = [];
                    }

                    list.Add(new LevelPointResponse(capture.PointId, spectrum));
                }
            }
        }

        var inputs = new List<LevelChannelInput>(setups.Count);
        foreach (ChannelSetup channel in setups.Values)
        {
            readable.TryGetValue(channel.ChannelId, out ChannelChain? chain);
            chains.TryGetValue(channel.ChannelId, out ChannelChain? proposed);
            LevelPointResponse[] read = points.TryGetValue(channel.ChannelId, out List<LevelPointResponse>? list)
                ? list.OrderBy(point => point.PointId, StringComparer.Ordinal).ToArray()
                : [];
            ChannelChain? stated = chain ?? proposed;
            inputs.Add(new LevelChannelInput(
                channel.ChannelId,
                channel.Role,
                channel.Side,
                stated?.HighPass,
                stated?.LowPass,
                stated?.GainDb ?? 0.0,
                Array.AsReadOnly(read)));
        }

        return Array.AsReadOnly(inputs.ToArray());
    }

    // The window every capture of a rate is read through, and the bins kept: up to the first one at or past 20 kHz.
    private sealed class WindowLayout
    {
        public WindowLayout(int rate)
        {
            Pre = (int)Math.Round(rate * JunctionConstants.ReadBelowPreMs / 1000.0);
            int post = (int)Math.Round(rate * JunctionConstants.ReadBelowPostMs / 1000.0);
            Length = Math.Max(1, Pre + post);
            Taper = Math.Clamp((int)Math.Round(post * JunctionConstants.ReadBelowTaperFraction), 0, Length);
            FftSize = 1;
            while (FftSize < Length)
            {
                FftSize <<= 1;
            }

            BinWidthHz = rate / (double)FftSize;
            LastBin = Math.Min(FftSize / 2, (int)Math.Ceiling(LogGrid.StopHz / BinWidthHz));
            FrequenciesHz = Enumerable.Range(1, LastBin).Select(k => k * BinWidthHz).ToArray();
        }

        public int Pre { get; }

        public int Length { get; }

        public int Taper { get; }

        public int FftSize { get; }

        public double BinWidthHz { get; }

        public int LastBin { get; }

        /// <summary>The frequencies of bins 1 to <see cref="LastBin"/>.</summary>
        public double[] FrequenciesHz { get; }
    }

    private sealed record Candidate(Complex[] Response, bool[] Silent);

    // The proposed chain at 0 dB on the layout's bins, and where it sits at or below the −40 dB floor.
    private static Candidate CandidateResponse(
        ChannelChain chain, WindowLayout layout, int processorRate, IPhaseRotationLaw? law, double bessel)
    {
        ChannelChain unity = chain with { GainDb = 0.0 };
        Func<double, Complex> response = ChainSimulator.Response(unity, processorRate, law, bessel);
        double[] magnitude = ChainDeembedder.ChainMagnitude(layout.FrequenciesHz, unity.AsDeclared(), processorRate, bessel);
        double floor = Math.Pow(10.0, ChainDeembedder.FloorDb / 20.0);
        var values = new Complex[layout.FrequenciesHz.Length];
        var silent = new bool[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = response(layout.FrequenciesHz[i]);
            silent[i] = magnitude[i] <= floor;
        }

        return new Candidate(values, silent);
    }

    private static LevelSpectrum ReadOne(
        LevelCapture capture,
        int start,
        WindowLayout layout,
        Candidate candidate,
        int processorRate,
        IPhaseRotationLaw? law,
        double bessel)
    {
        var buffer = new Complex[layout.FftSize];
        int taperStart = layout.Length - layout.Taper;
        for (int i = 0; i < layout.Length; i++)
        {
            int index = start + i;
            if (index < 0 || index >= capture.Impulse.Count)
            {
                continue;
            }

            double weight = 1.0;
            if (layout.Taper > 0 && i >= taperStart)
            {
                double t = (i - taperStart + 1) / (double)(layout.Taper + 1);
                weight = 0.5 * (1.0 + Math.Cos(Math.PI * t));
            }

            buffer[i] = new Complex(capture.Impulse[index] * weight, 0.0);
        }

        Fourier.Forward(buffer, FourierOptions.Matlab);
        var measured = new Complex[layout.LastBin];
        Array.Copy(buffer, 1, measured, 0, layout.LastBin);
        IReadOnlyList<Complex?> plant = capture.Residual.IsTransparent
            ? Array.ConvertAll(measured, value => (Complex?)value)
            : ChainDeembedder.Deembed(measured, layout.FrequenciesHz, capture.Residual, processorRate, bessel, law).Plant;

        var bins = new Complex?[layout.LastBin + 1];
        for (int i = 0; i < measured.Length; i++)
        {
            bins[i + 1] = plant[i] is { } value
                ? value * candidate.Response[i]
                : candidate.Silent[i] ? Complex.Zero : null;
        }

        return new LevelSpectrum(layout.BinWidthHz, Array.AsReadOnly(bins));
    }

    // Why a chain cannot be simulated or divided out, with its code; null when it can (Req. 11.11, 12.7). A rotation is
    // refused when the profile's law is not verified (a null law) or when the verified law cannot realize the angle.
    private static (string Code, string Reason)? Unsimulable(
        DeclaredPeqBank? bank, double? rotationDegrees, double rotationReferenceHz, int processorRate, IPhaseRotationLaw? law)
    {
        if ((bank ?? DeclaredPeqBank.Unknown).State == PeqDeclarationState.Unknown)
        {
            return (LevelCodes.PeqUnknown, "o banco PEQ não foi declarado");
        }

        if (rotationDegrees is { } degrees && degrees > 0.0 && rotationReferenceHz > 0.0)
        {
            if (law is null)
            {
                return (LevelCodes.ChainUnsimulable,
                    $"a rotação de {PtBr.Number(Math.Round(degrees, 2))}° exige uma lei de rotação verificada no perfil");
            }

            if (ChainSimulator.RotationResponse(degrees, rotationReferenceHz, processorRate, law) is null)
            {
                return (LevelCodes.ChainUnsimulable,
                    $"a rotação de {PtBr.Number(Math.Round(degrees, 2))}° não é realizada pela lei de rotação do perfil");
            }
        }

        return null;
    }

    private static WizardMessage Warning(string code, string message) =>
        new(code, WizardMessageSeverity.Warning, message);

    private static SortedDictionary<string, ChannelSetup> Validate(
        IReadOnlyList<ChannelSetup> channels, IReadOnlyList<LevelCapture> captures)
    {
        var setups = new SortedDictionary<string, ChannelSetup>(StringComparer.Ordinal);
        foreach (ChannelSetup? channel in channels)
        {
            if (channel is null || string.IsNullOrWhiteSpace(channel.ChannelId) || !setups.TryAdd(channel.ChannelId, channel))
            {
                throw new ArgumentException("Every channel needs its own non-empty id.", nameof(channels));
            }
        }

        var seen = new HashSet<(string, string)>();
        foreach (LevelCapture? capture in captures)
        {
            if (capture is null || string.IsNullOrWhiteSpace(capture.PointId) || capture.Impulse is null || capture.Residual is null)
            {
                throw new ArgumentException("Every capture needs a point, an impulse and the chain it was taken with.", nameof(captures));
            }

            if (capture.ChannelId is null || !setups.ContainsKey(capture.ChannelId))
            {
                throw new ArgumentException($"A capture names the unknown channel '{capture.ChannelId}'.", nameof(captures));
            }

            if (!seen.Add((capture.ChannelId, capture.PointId)))
            {
                throw new ArgumentException(
                    $"Channel '{capture.ChannelId}' has two captures at point '{capture.PointId}'.", nameof(captures));
            }
        }

        return setups;
    }
}

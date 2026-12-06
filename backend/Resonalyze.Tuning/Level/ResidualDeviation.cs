using System.Numerics;
using Resonalyze.Tuning.Junctions;

namespace Resonalyze.Tuning.Level;

/// <summary>
/// The residual deviation table (Req. 18.9, design C5): per ISO third-octave band, how far a channel — or the summed
/// system — sits from the target once its own level is taken out, as the input of the Phase 2 EQ. Each band is the median
/// over the points of the band's 1/f-weighted energy mean of response ÷ target, so a narrow null reads as a small negative
/// value rather than asking the EQ to fill it. The table is levelled by the MEDIAN of its bands: a single band that moves
/// shows its whole move and moves no other band, which a mean could not give (Property 36). A band without data is null.
/// </summary>
public static class ResidualDeviation
{
    /// <summary>A band is a channel's when at least this share of its 1/f weight lies in the channel's level band.</summary>
    public const double BandMembership = 0.5;

    /// <summary>The system is levelled on its bands in the levelling window when it has at least this many of them.</summary>
    public const int MinLevelingBands = 3;

    /// <summary>The channel's residual per band: its bands (those with at least half their weight in
    /// <paramref name="band"/>) read on the part inside the level band, levelled by their median; null elsewhere.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The channel's points are malformed.</exception>
    public static IReadOnlyList<double?> ChannelBands(
        LevelChannelInput channel, LevelBand band, TargetCurve target, double minWeightCoverage = 0.5)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(target);
        LevelPointResponse[] points = LevelPlanner.ValidatePoints(channel);
        var deviations = new double?[ThirdOctaveBands.Count];
        foreach ((ThirdOctaveBand iso, double from, double to) in OwnBands(band))
        {
            deviations[iso.Index] = MedianOver(points.Select(point => point.Spectrum), target, from, to, minWeightCoverage);
        }

        return Level(deviations, _ => true);
    }

    /// <summary>The ISO bands that are a level band's own — at least <see cref="BandMembership"/> of their 1/f weight lies
    /// in it — each with the part of it inside the level band.</summary>
    internal static IEnumerable<(ThirdOctaveBand Band, double FromHz, double ToHz)> OwnBands(LevelBand band)
    {
        foreach (ThirdOctaveBand iso in ThirdOctaveBands.All)
        {
            (double low, double high) = ThirdOctaveBands.Support(iso);
            double from = Math.Max(low, band.LowHz);
            double to = Math.Min(high, band.HighHz);
            if (to > from && Math.Log(to / from) >= (BandMembership * Math.Log(high / low)) - 1e-12)
            {
                yield return (iso, from, to);
            }
        }
    }

    /// <summary>
    /// The system's residual per band: at every point all <paramref name="members"/> have, the complex sum of their responses
    /// with <paramref name="gainsDb"/> applied, read on every band and levelled by the median of the bands whose centres lie
    /// in the options' levelling window (all bands when it holds fewer than <see cref="MinLevelingBands"/>). A bin that one
    /// member has no value at has no sum. A point whose members were read on different bins is left out and said so.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">A member has no gain, or its points are malformed.</exception>
    public static IReadOnlyList<double?> SystemBands(
        IReadOnlyList<LevelChannelInput> members,
        IReadOnlyDictionary<string, double> gainsDb,
        TargetCurve target,
        LevelPlanOptions options,
        ICollection<WizardMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(gainsDb);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(messages);
        options.Validate();
        var empty = Array.AsReadOnly(new double?[ThirdOctaveBands.Count]);
        if (members.Count == 0)
        {
            return empty;
        }

        var amplitudes = new double[members.Count];
        var pointSets = new Dictionary<string, LevelSpectrum>[members.Count];
        for (int m = 0; m < members.Count; m++)
        {
            LevelChannelInput member = members[m] ?? throw new ArgumentException("A member is null.", nameof(members));
            if (!gainsDb.TryGetValue(member.ChannelId, out double gain) || !double.IsFinite(gain))
            {
                throw new ArgumentException($"Channel '{member.ChannelId}' has no finite gain.", nameof(gainsDb));
            }

            amplitudes[m] = Math.Pow(10.0, gain / 20.0);
            pointSets[m] = LevelPlanner.ValidatePoints(member)
                .ToDictionary(point => point.PointId, point => point.Spectrum, StringComparer.Ordinal);
        }

        string[] common = pointSets[0].Keys
            .Where(id => pointSets.All(set => set.ContainsKey(id)))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        if (common.Length == 0)
        {
            messages.Add(new WizardMessage(
                LevelCodes.SystemNoCommonPoint,
                WizardMessageSeverity.Info,
                "Nenhum ponto de microfone tem captura de todos os canais; a tabela do sistema ficou sem dado."));
            return empty;
        }

        var sums = new List<LevelSpectrum>();
        foreach (string pointId in common)
        {
            LevelSpectrum[] spectra = pointSets.Select(set => set[pointId]).ToArray();
            LevelSpectrum first = spectra[0];
            if (spectra.Any(s => s.BinWidthHz != first.BinWidthHz || s.Bins.Count != first.Bins.Count))
            {
                messages.Add(new WizardMessage(
                    LevelCodes.SystemLayout,
                    WizardMessageSeverity.Warning,
                    $"No ponto {pointId} os canais não foram lidos com a mesma taxa e o mesmo tamanho; o ponto ficou fora da soma do sistema."));
                continue;
            }

            var bins = new Complex?[first.Bins.Count];
            for (int k = 0; k < bins.Length; k++)
            {
                Complex sum = Complex.Zero;
                bool known = true;
                for (int m = 0; m < spectra.Length && known; m++)
                {
                    if (spectra[m].Bins[k] is { } value && double.IsFinite(value.Real) && double.IsFinite(value.Imaginary))
                    {
                        sum += amplitudes[m] * value;
                    }
                    else
                    {
                        known = false;
                    }
                }

                bins[k] = known ? sum : null;
            }

            sums.Add(new LevelSpectrum(first.BinWidthHz, Array.AsReadOnly(bins)));
        }

        if (sums.Count == 0)
        {
            return empty;
        }

        var deviations = new double?[ThirdOctaveBands.Count];
        foreach (ThirdOctaveBand iso in ThirdOctaveBands.All)
        {
            (double low, double high) = ThirdOctaveBands.Support(iso);
            deviations[iso.Index] = MedianOver(sums, target, low, high, options.MinWeightCoverage);
        }

        int inWindow = ThirdOctaveBands.All.Count(iso =>
            deviations[iso.Index] is not null &&
            iso.CenterHz >= options.SystemLevelingLowHz && iso.CenterHz <= options.SystemLevelingHighHz);
        return Level(deviations, index =>
            inWindow < MinLevelingBands ||
            (ThirdOctaveBands.All[index].CenterHz >= options.SystemLevelingLowHz &&
             ThirdOctaveBands.All[index].CenterHz <= options.SystemLevelingHighHz));
    }

    private static double? MedianOver(
        IEnumerable<LevelSpectrum> spectra, TargetCurve target, double lowHz, double highHz, double minWeightCoverage)
    {
        var values = new List<double>();
        foreach (LevelSpectrum spectrum in spectra)
        {
            if (LevelEnergy.Read(spectrum, target, lowHz, highHz, minWeightCoverage).EnergyDb is { } energy)
            {
                values.Add(energy);
            }
        }

        return values.Count == 0 ? null : LevelPlanner.Median(values);
    }

    private static IReadOnlyList<double?> Level(double?[] deviations, Func<int, bool> levelsOn)
    {
        var reference = new List<double>();
        for (int i = 0; i < deviations.Length; i++)
        {
            if (deviations[i] is { } value && levelsOn(i))
            {
                reference.Add(value);
            }
        }

        var residual = new double?[deviations.Length];
        if (reference.Count > 0)
        {
            double leveling = LevelPlanner.Median(reference);
            for (int i = 0; i < deviations.Length; i++)
            {
                residual[i] = deviations[i] - leveling;
            }
        }

        return Array.AsReadOnly(residual);
    }
}

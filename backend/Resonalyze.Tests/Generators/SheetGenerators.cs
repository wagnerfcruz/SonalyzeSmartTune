using FsCheck;
using Resonalyze.Dsp;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Sheets;
using Resonalyze.Tuning.Wizard;

namespace Resonalyze.Tests.Generators;

/// <summary>
/// FsCheck generators for the Folha_STEG (Property 39, Req. 21.8, 21.9). Channel names carry the separator, quotes,
/// accents, leading and trailing spaces and line breaks on purpose, so the CSV's quoting is exercised on every run; delays
/// land on the device's own grid, and the phase controls, the filters and the unavailable metrics come and go.
/// </summary>
public static class SheetGenerators
{
    private static readonly string[] NameFragments =
    [
        "Sub", "MB L", "TW R", "Mid & Bass", "canal \"esquerdo\"", "Porta; traseira", "  espaço  ",
        "Acentuação: ção", "linha\nquebrada", "aspas \"\" duplas", "100% mono", "pé de cabra", "semi;colon;"
    ];

    private static readonly string[] ReasonTexts =
    [
        "A lei de rotação deste perfil não está verificada.",
        "A junção do grave é pontuada pela largura; não há soma de potência a ler.",
        "Nenhum candidato teve cruzamento certificado.",
        "Sem captura aprovada em p5; a leitura fica indisponível.",
        "Motivo com ; e \"aspas\"."
    ];

    private static readonly string[] MetricKeys =
    [
        DspSheetBuilder.CrossingHzKey, DspSheetBuilder.MarginOctKey, DspSheetBuilder.MedianWidthOctKey,
        DspSheetBuilder.WorstLossDbKey, DspSheetBuilder.MedianLossDbKey, DspSheetBuilder.PowerSumDbKey,
        DspSheetBuilder.RotationKey, DspSheetBuilder.AllPassKey
    ];

    private static readonly string?[] Units = ["Hz", "oct", "dB", "graus", null];

    private static readonly int[] DelayTicks = [0, 1, 5, 13, 138, 200, 555, 1_000, 2_000];

    private static readonly int[] GainHalves = [0, -1, -2, -7, -12, -20, -40];

    private static readonly CrossoverFilterFamily[] Families =
        [CrossoverFilterFamily.Butterworth, CrossoverFilterFamily.LinkwitzRiley, CrossoverFilterFamily.Bessel];

    private static readonly int[] Slopes = [6, 12, 18, 24, 36, 48];

    private static readonly double[] Frequencies = [20, 63, 80, 100, 125, 200, 1_000, 2_500, 3_150, 20_000];

    /// <summary>A generated sheet.</summary>
    public static Arbitrary<DspSheet> Sheets() => SheetGen().ToArbitrary();

    private static Gen<DspSheet> SheetGen() =>
        from rows in Gen.Choose(0, 9).SelectMany(count => Gen.ListOf(count, RowGen()).Select(list => list.ToArray()))
        from intent in Gen.Elements(PresetIntent.NewTuning, PresetIntent.ExistingPreset)
        from presetVersion in Gen.Elements<string?>(null, "v0", "v3", "v12")
        from baseVersion in Gen.Elements<string?>(null, "v0", "v1", "v7")
        from candidate in Gen.Elements<string?>(null, "sol-0123456789abcdef/driver", "sol-ffffffffffffffff/both")
        from revision in Gen.Elements("preset:steg-ss-dsp12", "preset:helix-dsp-ultra-s", "")
        from solution in Gen.Elements<string?>(null, "sol-0123456789abcdef", "")
        from round in Gen.Elements("r1", "rodada 1", "")
        from point in Gen.Elements("p1–p9", "p1–p9 e pa1–pa3", "p5", "")
        from groupId in Gen.Elements<string?>(null, "System", "sub+mb-l")
        from quantity in Gen.Elements("soma prevista na junção", "IR filtrada", "")
        from metrics in Gen.Choose(0, 8)
            .SelectMany(count => Gen.ListOf(count, MetricGen()).Select(list => list.ToArray()))
        select new DspSheet(
            new SheetContext(
                intent,
                presetVersion,
                baseVersion,
                candidate,
                revision,
                solution,
                new SheetCondition(round, point, groupId, quantity),
                Array.AsReadOnly(metrics)),
            Array.AsReadOnly(rows));

    private static Gen<DspSheetRow> RowGen() =>
        from name in Gen.Elements(NameFragments)
        from channel in Gen.Elements("sub", "mb-l", "mb-r", "mid-l", "tw-r", "rear l", "canal;1", "  espaço  ")
        from ticks in Gen.Elements(DelayTicks)
        from invert in Arb.Generate<bool>()
        from rotation in Gen.Elements<double?>(null, 0, 5, 15, 90, 355, 360)
        from allPass in Gen.Elements<AllPassSetting?>(null, new AllPassSetting(1, 120, 0.5), new AllPassSetting(2, 80, 0.707))
        from highPass in FilterGen()
        from lowPass in FilterGen()
        from gain in Gen.Elements(GainHalves)
        let delayMs = ticks * 0.01
        select new DspSheetRow(
            channel,
            name,
            delayMs,
            Math.Round(delayMs * 34.32, 2, MidpointRounding.AwayFromZero),
            invert,
            rotation,
            allPass,
            highPass,
            lowPass,
            gain * 0.5);

    private static Gen<FilterSetting?> FilterGen() =>
        from isSet in Arb.Generate<bool>()
        from family in Gen.Elements(Families)
        from slope in Gen.Elements(Slopes)
        from frequency in Gen.Elements(Frequencies)
        select isSet ? new FilterSetting(family, slope, frequency) : null;

    private static Gen<SheetMetric> MetricGen() =>
        from key in Gen.Elements(MetricKeys)
        from label in Gen.Elements("Cruzamento acústico", "Margem da Largura_30", "Perda de soma pior")
        from unit in Gen.Elements(Units)
        from available in Arb.Generate<bool>()
        from value in Gen.Elements(0.0, -3.5, 0.020000000000000004, 95, 1e-9, -12.25, 1234.5678)
        from reason in Gen.Elements(ReasonTexts)
        from reasonCode in Gen.Elements<string?>(null, SheetMetric.LawNotVerifiedCode, SheetMetric.NotProposedCode)
        select available
            ? SheetMetric.Read(key, label, unit, value)
            : SheetMetric.Unavailable(key, label, unit, reason, reasonCode);
}
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Profiles;

/// <summary>Checks a value for one profile fact and converts it to the fact's type, so values the user types, values the
/// electrical fingerprint fits and values stored as JSON reach a <see cref="DeviceProfile"/> the same way. The bounds keep
/// every fact physically meaningful and the tick grids small; the catalog defaults sit well inside them.</summary>
public static class DeviceFactValues
{
    // A 0.001 ms step under a 1000 ms ceiling is a million ticks at most.
    private const double MinDelayStepMs = 0.001;
    private const double MaxDelayStepMs = 10.0;
    private const double MaxDelayCeilingMs = 1000.0;
    private const double MinCrossoverFrequencyStepHz = 0.01;
    private const double MaxCrossoverFrequencyStepHz = 1000.0;
    private const double MinRotationStepDegrees = 0.01;
    private const double MaxRotationStepDegrees = 180.0;
    private const double MinGainStepDb = 0.01;
    private const double MaxGainStepDb = 6.0;
    private const double LowestGainDb = -120.0;
    private const double HighestGainDb = 24.0;
    private const double MaxLawQ = 20.0;
    private const double MaxAllPassFrequencyScale = 10.0;

    // A Bessel corner a quarter off is already a different filter; the bound keeps a bad fit from stating nonsense.
    private const double MinBesselCornerScale = 0.5;
    private const double MaxBesselCornerScale = 2.0;

    private const string UnknownCode = "FACT_UNKNOWN";
    private const string MissingCode = "FACT_VALUE_MISSING";
    private const string InvalidCode = "FACT_VALUE_INVALID";
    private const string OutOfRangeCode = "FACT_VALUE_OUT_OF_RANGE";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Accepted with the value in the fact's type (<see cref="int"/>, <see cref="double"/>, <see cref="bool"/>,
    /// <see cref="GainRange"/>, <see cref="RotationLawFact"/>, <see cref="AllPassLawFact"/> or a read-only list of
    /// <see cref="FilterFamilySlopes"/>), or rejected with the reason in Portuguese. Numbers of any CLR type and
    /// <see cref="JsonElement"/> values are read as the fact's type.</summary>
    public static GridResult<object?> Normalize(string factKey, object? value)
    {
        ArgumentNullException.ThrowIfNull(factKey);
        if (!DeviceFactKeys.IsKnown(factKey))
        {
            return GridResult.Rejected(value, UnknownCode, $"O fato '{factKey}' não existe no perfil do processador.");
        }
        if (value is null or JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined })
        {
            return GridResult.Rejected(value, MissingCode, $"Informe um valor para {DeviceFactKeys.Label(factKey)}.");
        }

        return factKey switch
        {
            DeviceFactKeys.SampleRateHz => SampleRate(value),
            DeviceFactKeys.DelayStepMs => Bounded(
                factKey, value, MinDelayStepMs, MaxDelayStepMs, lowerExclusive: false,
                $"O passo do delay de saída precisa ficar entre {PtBr.Number(MinDelayStepMs)} e " +
                $"{PtBr.Number(MaxDelayStepMs)} ms."),
            DeviceFactKeys.MaxDelayMs => Bounded(
                factKey, value, 0, MaxDelayCeilingMs, lowerExclusive: true,
                $"O teto do delay de saída precisa ser maior que 0 ms e de no máximo {PtBr.Number(MaxDelayCeilingMs)} ms."),
            DeviceFactKeys.FilterGrid => FilterGrid(value),
            DeviceFactKeys.CrossoverFrequencyStepHz => Bounded(
                factKey, value, MinCrossoverFrequencyStepHz, MaxCrossoverFrequencyStepHz, lowerExclusive: false,
                $"O passo de frequência de crossover precisa ficar entre {PtBr.Number(MinCrossoverFrequencyStepHz)} e " +
                $"{PtBr.Number(MaxCrossoverFrequencyStepHz)} Hz."),
            DeviceFactKeys.Polarity or DeviceFactKeys.PhaseRotation or DeviceFactKeys.AllPass => Flag(factKey, value),
            DeviceFactKeys.RotationStepDegrees => Bounded(
                factKey, value, MinRotationStepDegrees, MaxRotationStepDegrees, lowerExclusive: false,
                $"O passo de rotação de fase precisa ficar entre {PtBr.Number(MinRotationStepDegrees)}° e " +
                $"{PtBr.Number(MaxRotationStepDegrees)}°."),
            DeviceFactKeys.RotationLaw => RotationLaw(value),
            DeviceFactKeys.AllPassLaw => AllPassLaw(value),
            DeviceFactKeys.GainRange => Gain(value),
            DeviceFactKeys.BesselCornerScale => Bounded(
                factKey, value, MinBesselCornerScale, MaxBesselCornerScale, lowerExclusive: false,
                $"O fator de canto Bessel precisa ficar entre {PtBr.Number(MinBesselCornerScale, 2)} e " +
                $"{PtBr.Number(MaxBesselCornerScale, 2)}."),
            _ => throw new UnreachableException($"No normalizer for fact '{factKey}'.")
        };
    }

    /// <summary>The filter grid in canonical form: families in enum order, slopes ascending and distinct, each family one
    /// a <see cref="FilterSetting"/> describes and each slope one <see cref="CrossoverFilter"/> realizes.</summary>
    internal static GridResult<object?> NormalizeFilterGrid(IReadOnlyList<FilterFamilySlopes> entries, object? original)
    {
        if (entries.Count == 0)
        {
            return OutOfRange(original, "Informe pelo menos uma família de filtro com as suas inclinações.");
        }

        var normalized = new List<FilterFamilySlopes>(entries.Count);
        foreach (FilterFamilySlopes entry in entries)
        {
            string family = FilterFamilies.Display(entry.Family);
            if (!FilterFamilies.Settable.Contains(entry.Family))
            {
                string settable = PtBr.List(FilterFamilies.Settable.Select(FilterFamilies.Display).ToList(), "ou");
                return OutOfRange(original, $"A família {family} não pode entrar na grade de filtros; use {settable}.");
            }
            if (normalized.Any(previous => previous.Family == entry.Family))
            {
                return OutOfRange(original, $"A família {family} aparece mais de uma vez na grade de filtros.");
            }

            int[] slopes = entry.Slopes.Distinct().Order().ToArray();
            if (slopes.Length == 0)
            {
                return OutOfRange(original, $"Informe pelo menos uma inclinação para {family}.");
            }

            IReadOnlyList<int> realizable = CrossoverFilter.SupportedSlopes(entry.Family);
            int[] unrealizable = slopes.Where(slope => !realizable.Contains(slope)).ToArray();
            if (unrealizable.Length > 0)
            {
                string options = PtBr.List(realizable.Select(Invariant).ToList(), "ou");
                return OutOfRange(
                    original,
                    $"A inclinação de {Invariant(unrealizable[0])} dB/oct não existe para {family} no simulador; " +
                    $"use {options} dB/oct.");
            }

            normalized.Add(new FilterFamilySlopes(entry.Family, Array.AsReadOnly(slopes)));
        }

        IReadOnlyList<FilterFamilySlopes> grid = Array.AsReadOnly(normalized.OrderBy(entry => entry.Family).ToArray());
        return GridResult.Accepted<object?>(grid);
    }

    private static GridResult<object?> SampleRate(object value)
    {
        if (!TryGetNumber(value, out double number))
        {
            return Invalid(DeviceFactKeys.SampleRateHz, value);
        }

        IReadOnlyList<int> rates = DspProcessorCatalog.SelectableSampleRatesHz;
        foreach (int rate in rates)
        {
            if (rate == number)
            {
                return GridResult.Accepted<object?>(rate);
            }
        }

        return OutOfRange(value, $"A taxa interna precisa ser {PtBr.List(rates.Select(Invariant).ToList(), "ou")} Hz.");
    }

    private static GridResult<object?> Bounded(
        string factKey,
        object value,
        double min,
        double max,
        bool lowerExclusive,
        string rangeMessage)
    {
        if (!TryGetNumber(value, out double number))
        {
            return Invalid(factKey, value);
        }

        bool aboveMin = lowerExclusive ? number > min : number >= min;
        return double.IsFinite(number) && aboveMin && number <= max
            ? GridResult.Accepted<object?>(number)
            : OutOfRange(value, rangeMessage);
    }

    private static GridResult<object?> Flag(string factKey, object value) => value switch
    {
        bool flag => GridResult.Accepted<object?>(flag),
        JsonElement { ValueKind: JsonValueKind.True } => GridResult.Accepted<object?>(true),
        JsonElement { ValueKind: JsonValueKind.False } => GridResult.Accepted<object?>(false),
        _ => Invalid(factKey, value)
    };

    private static GridResult<object?> FilterGrid(object value)
    {
        List<FilterFamilySlopes>? entries = value switch
        {
            IEnumerable<FilterFamilySlopes> list => list.ToList(),
            IEnumerable<(CrossoverFilterFamily Family, IReadOnlyList<int> Slopes)> tuples =>
                tuples.Select(entry => new FilterFamilySlopes(entry.Family, entry.Slopes)).ToList(),
            JsonElement element when TryRead(element, out List<FilterFamilySlopes>? read) => read,
            _ => null
        };
        if (entries is null || entries.Any(entry => entry is null || entry.Slopes is null || !Enum.IsDefined(entry.Family)))
        {
            return Invalid(DeviceFactKeys.FilterGrid, value);
        }

        return NormalizeFilterGrid(entries, value);
    }

    private static GridResult<object?> RotationLaw(object value)
    {
        if (!TryRead(value, out RotationLawFact? law) || !Enum.IsDefined(law.Kind) || !Enum.IsDefined(law.Reference))
        {
            return Invalid(DeviceFactKeys.RotationLaw, value);
        }
        if (law.Kind != RotationLawKind.Constant)
        {
            if (law.AllPassOrder is not (1 or 2))
            {
                return OutOfRange(value, "A lei de rotação de fase precisa de um all-pass de ordem 1 ou 2.");
            }
            if (!(double.IsFinite(law.Q) && law.Q > 0 && law.Q <= MaxLawQ))
            {
                return OutOfRange(
                    value, $"O Q da lei de rotação de fase precisa ser maior que 0 e de no máximo {PtBr.Number(MaxLawQ)}.");
            }
        }
        if (law.Kind == RotationLawKind.FixedReference && law.Reference != RotationReference.FixedFrequency)
        {
            return OutOfRange(value, "A lei de rotação com referência fixa precisa usar uma frequência fixa como referência.");
        }
        if (law.Reference == RotationReference.FixedFrequency &&
            !(law.FixedReferenceHz is double referenceHz && double.IsFinite(referenceHz) && referenceHz > 0))
        {
            return OutOfRange(value, "A lei de rotação de fase com referência fixa precisa da frequência de referência em Hz.");
        }

        return GridResult.Accepted<object?>(law);
    }

    private static GridResult<object?> AllPassLaw(object value)
    {
        if (!TryRead(value, out AllPassLawFact? law))
        {
            return Invalid(DeviceFactKeys.AllPassLaw, value);
        }
        if (law.Order is not (1 or 2))
        {
            return OutOfRange(value, "O all-pass precisa ter ordem 1 ou 2.");
        }
        if (!(double.IsFinite(law.QDefault) && law.QDefault > 0 && law.QDefault <= MaxLawQ))
        {
            return OutOfRange(value, $"O Q padrão do all-pass precisa ser maior que 0 e de no máximo {PtBr.Number(MaxLawQ)}.");
        }
        if (!(double.IsFinite(law.FrequencyScale) && law.FrequencyScale > 0 && law.FrequencyScale <= MaxAllPassFrequencyScale))
        {
            return OutOfRange(
                value,
                "A escala de frequência do all-pass precisa ser maior que 0 e de no máximo " +
                $"{PtBr.Number(MaxAllPassFrequencyScale)}.");
        }

        return GridResult.Accepted<object?>(law);
    }

    private static GridResult<object?> Gain(object value)
    {
        if (!TryRead(value, out GainRange? range))
        {
            return Invalid(DeviceFactKeys.GainRange, value);
        }
        if (!(double.IsFinite(range.MinDb) && double.IsFinite(range.MaxDb) && double.IsFinite(range.StepDb)))
        {
            return OutOfRange(value, "A faixa de ganho de saída precisa ter números válidos.");
        }
        if (range.StepDb < MinGainStepDb || range.StepDb > MaxGainStepDb)
        {
            return OutOfRange(
                value,
                $"O passo de ganho precisa ficar entre {PtBr.Number(MinGainStepDb)} e {PtBr.Number(MaxGainStepDb)} dB.");
        }
        if (range.MaxDb < 0 || range.MaxDb > HighestGainDb)
        {
            return OutOfRange(value, $"O ganho máximo precisa ficar entre 0 e +{PtBr.Number(HighestGainDb)} dB.");
        }
        // Cut-only planning puts the loudest channel at 0 dB, so the range must hold 0 dB and at least one cut step.
        if (range.MinDb < LowestGainDb || range.MinDb > -range.StepDb)
        {
            return OutOfRange(
                value,
                $"O ganho mínimo precisa ficar entre {PtBr.Number(LowestGainDb)} e {PtBr.Number(-range.StepDb)} dB, " +
                "para permitir ao menos um passo de corte.");
        }

        return GridResult.Accepted<object?>(range);
    }

    private static bool TryGetNumber(object value, out double number)
    {
        switch (value)
        {
            case double d:
                number = d;
                return true;
            case float f:
                number = f;
                return true;
            case decimal m:
                number = (double)m;
                return true;
            case int i:
                number = i;
                return true;
            case long l:
                number = l;
                return true;
            case short s:
                number = s;
                return true;
            case byte b:
                number = b;
                return true;
            case JsonElement { ValueKind: JsonValueKind.Number } element:
                return element.TryGetDouble(out number);
            default:
                number = 0;
                return false;
        }
    }

    private static bool TryRead<T>(object value, [NotNullWhen(true)] out T? result)
        where T : class
    {
        switch (value)
        {
            case T typed:
                result = typed;
                return true;
            case JsonElement element:
                try
                {
                    result = element.Deserialize<T>(JsonOptions);
                    return result is not null;
                }
                catch (JsonException)
                {
                    result = null;
                    return false;
                }
            default:
                result = null;
                return false;
        }
    }

    private static GridResult<object?> Invalid(string factKey, object? value) =>
        GridResult.Rejected(
            value, InvalidCode, $"O valor informado para {DeviceFactKeys.Label(factKey)} não tem o formato esperado.");

    private static GridResult<object?> OutOfRange(object? value, string message) =>
        GridResult.Rejected(value, OutOfRangeCode, message);

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}

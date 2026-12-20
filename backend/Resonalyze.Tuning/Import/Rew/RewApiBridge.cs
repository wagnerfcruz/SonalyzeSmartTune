using System.Globalization;
using System.Text.Json;
using Resonalyze.Dsp;

namespace Resonalyze.Tuning.Import.Rew;

/// <summary>What the REW's installation announced about itself, discovered rather than assumed.</summary>
/// <param name="Reachable">Whether the REW is answering on the configured port at all.</param>
/// <param name="ApiVersion">The API's own version string, as <c>GET /doc.json</c> states it; null when the REW does not
/// publish a specification or states no version.</param>
/// <param name="ApplicationVersion">The application's version, from <c>GET /application</c>; null when the REW does not
/// answer it or states none.</param>
/// <param name="HasMeasurements">Whether <c>GET /measurements</c> answers: without it no measurement can be listed.</param>
/// <param name="HasImpulseResponse">Whether the impulse-response endpoint is among the REW's paths, as the OpenAPI
/// specification lists them.</param>
/// <param name="HasIrWindows">Whether the IR-window endpoint is among the REW's paths, which is what lets the bridge read
/// the window state of a measurement instead of guessing it.</param>
/// <param name="Endpoints">Every path the REW's specification lists; empty when it publishes none.</param>
public sealed record RewCapabilities(
    bool Reachable,
    string? ApiVersion,
    string? ApplicationVersion,
    bool HasMeasurements,
    bool HasImpulseResponse,
    bool HasIrWindows,
    IReadOnlyList<string> Endpoints)
{
    /// <summary>The capabilities of a REW that is not answering: nothing can be done through it.</summary>
    public static RewCapabilities Unreachable { get; } = new(
        Reachable: false,
        ApiVersion: null,
        ApplicationVersion: null,
        HasMeasurements: false,
        HasImpulseResponse: false,
        HasIrWindows: false,
        Endpoints: Array.Empty<string>());
}

/// <summary>
/// The bridge to a running REW through its local REST API (T24).
/// </summary>
/// <remarks>
/// <para>The bridge never guesses. It discovers what the REW's installation can do (its version and its own list of paths)
/// instead of hardcoding a release's shape, reads each measurement's summary by meaning instead of by member name, and
/// refuses a measurement that cannot answer what the caller needs — an RTA or a statistical average has no impulse
/// response, no phase and no arrival, and is refused as such rather than handed on as if it were one (the T21 rule).</para>
/// <para>Everything it returns is a <see cref="RewApiResult{T}"/>: a closed REW, a slow one, a measurement that was
/// deleted between the listing and the read, and a body this bridge cannot read all come back as a refusal with a
/// Portuguese reason, never as an exception into the request pipeline.</para>
/// </remarks>
public sealed class RewApiBridge : IDisposable
{
    /// <summary>
    /// The culture the bridge's messages to the user are written in: the numbers a Brazilian user reads, never the
    /// machine's culture. Data — samples, rates, the values the engine reads — stays invariant.
    /// </summary>
    private static readonly CultureInfo PtBrCulture = CultureInfo.GetCultureInfo("pt-BR");

    private readonly RewApiClient client;

    /// <summary>A bridge over the platform's sockets.</summary>
    public RewApiBridge(RewApiOptions? options = null)
        : this(new RewApiClient(options))
    {
        ownsClient = true;
    }

    /// <summary>A bridge over <paramref name="client"/>, which the caller keeps ownership of.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> is null.</exception>
    public RewApiBridge(RewApiClient client)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
    }

    private readonly bool ownsClient;

    /// <summary>The endpoint this bridge talks to.</summary>
    public RewApiEndpoint Endpoint => client.Endpoint;

    /// <summary>
    /// Asks the REW what it is and what it can do. A REW that is not answering yields
    /// <see cref="RewCapabilities.Unreachable"/> rather than a refusal: "the REW is closed" is a state the user can fix by
    /// opening it, not an error in the request.
    /// </summary>
    public async Task<RewCapabilities> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        if (!await client.IsReachableAsync(cancellationToken).ConfigureAwait(false))
        {
            return RewCapabilities.Unreachable;
        }

        // The specification, when the REW publishes one, is the honest source for both the version and the paths: a
        // release that renames an endpoint is visible here instead of failing at the first call.
        var endpoints = new List<string>();
        string? apiVersion = null;
        RewApiResult<JsonElement> specification = await client
            .GetJsonAsync("doc.json", cancellationToken).ConfigureAwait(false);
        if (specification.Value is { ValueKind: JsonValueKind.Object } document)
        {
            apiVersion = ReadVersion(document);
            if (RewJson.Member(document, "paths") is { ValueKind: JsonValueKind.Object } paths)
            {
                foreach (JsonProperty path in paths.EnumerateObject())
                {
                    endpoints.Add(path.Name);
                }
            }
        }

        string? applicationVersion = null;
        RewApiResult<JsonElement> application = await client
            .GetJsonAsync("application", cancellationToken).ConfigureAwait(false);
        if (application.Value is { ValueKind: JsonValueKind.Object } applicationDocument)
        {
            applicationVersion = RewJson.Text(applicationDocument, "version", "rewVersion", "applicationVersion");
        }

        bool listsPaths = endpoints.Count > 0;
        bool Has(params string[] candidates) => !listsPaths || endpoints.Any(
            path => candidates.Any(candidate => path.Contains(candidate, StringComparison.OrdinalIgnoreCase)));

        return new RewCapabilities(
            Reachable: true,
            ApiVersion: apiVersion,
            ApplicationVersion: applicationVersion,
            // Without a published specification the endpoints are probed by use, so each capability is assumed present
            // until a call proves otherwise; that is the only safe reading of a REW that lists no paths.
            HasMeasurements: Has("/measurements"),
            HasImpulseResponse: Has("impulse-response"),
            HasIrWindows: Has("ir-windows"),
            Endpoints: Array.AsReadOnly(endpoints.ToArray()));
    }

    /// <summary>The measurements open in the REW, in the REW's own order, or the reason they cannot be listed.</summary>
    /// <remarks>
    /// A measurement is identified by its UUID, never by its index: the REW's documentation is explicit that indices move
    /// when measurements are added, removed or grouped. The index is carried for display only.
    /// </remarks>
    public async Task<RewApiResult<IReadOnlyList<RewMeasurementSummary>>> ListMeasurementsAsync(
        CancellationToken cancellationToken = default)
    {
        RewApiResult<JsonElement> listing = await client
            .GetJsonAsync("measurements", cancellationToken).ConfigureAwait(false);
        if (listing.Failure is { } failure)
        {
            return RewApiResult<IReadOnlyList<RewMeasurementSummary>>.Fail(failure);
        }

        JsonElement root = listing.Value;
        if (root.ValueKind != JsonValueKind.Object && root.ValueKind != JsonValueKind.Array)
        {
            return RewApiResult<IReadOnlyList<RewMeasurementSummary>>.Fail(RewApiCodes.BadPayload,
                "O REW respondeu com uma lista de medições em um formato que esta ponte não conhece. Use a importação por arquivo.");
        }

        var summaries = new List<RewMeasurementSummary>();
        if (root.ValueKind == JsonValueKind.Array)
        {
            int index = 1;
            foreach (JsonElement item in root.EnumerateArray())
            {
                if (ReadSummary(item, index) is { } summary)
                {
                    summaries.Add(summary);
                }

                index++;
            }
        }
        else
        {
            // The REW lists measurements as an object keyed by index ("1", "2", …).
            foreach (JsonProperty property in root.EnumerateObject())
            {
                int? index = int.TryParse(
                    property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                    ? parsed
                    : null;
                if (ReadSummary(property.Value, index) is { } summary)
                {
                    summaries.Add(summary);
                }
            }
        }

        return RewApiResult<IReadOnlyList<RewMeasurementSummary>>.Ok(Array.AsReadOnly(summaries.ToArray()));
    }

    /// <summary>One measurement's summary, by UUID, or the reason there is none.</summary>
    public async Task<RewApiResult<RewMeasurementSummary>> GetMeasurementAsync(
        string uuid, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(uuid))
        {
            return RewApiResult<RewMeasurementSummary>.Fail(RewApiCodes.NotFound,
                "Informe o UUID da medição do REW a ser lida.");
        }

        RewApiResult<JsonElement> response = await client
            .GetJsonAsync($"measurements/{Uri.EscapeDataString(uuid)}", cancellationToken).ConfigureAwait(false);
        if (response.Failure is { } failure)
        {
            return RewApiResult<RewMeasurementSummary>.Fail(failure);
        }

        return ReadSummary(response.Value, null) is { } summary
            ? RewApiResult<RewMeasurementSummary>.Ok(summary)
            : RewApiResult<RewMeasurementSummary>.Fail(RewApiCodes.BadPayload,
                "O REW respondeu com um resumo de medição que esta ponte não consegue ler. Use a importação por arquivo.");
    }

    /// <summary>
    /// One measurement's impulse response, whole and unnormalised, with the time base that places it — or the reason it
    /// cannot be read.
    /// </summary>
    /// <remarks>
    /// The bridge asks for the data with no window and no normalisation (<c>?windowed=false&amp;normalised=false</c>), so
    /// what arrives is the response itself, on REW's own scale and time base. It then refuses what cannot be used: a
    /// statistical magnitude, a windowed or minimum-phase view, a measurement without a loopback reference, a rate that is
    /// not a whole number. A refusal here is the same refusal the file path makes, with the same code.
    /// </remarks>
    public async Task<RewApiResult<RewImpulseResponseData>> GetImpulseResponseAsync(
        string uuid, CancellationToken cancellationToken = default)
    {
        RewApiResult<RewMeasurementSummary> summaryResult = await GetMeasurementAsync(uuid, cancellationToken)
            .ConfigureAwait(false);
        if (summaryResult.Failure is { } summaryFailure)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(summaryFailure);
        }

        RewMeasurementSummary summary = summaryResult.Value!;
        if (summary.IsStatisticalMagnitudeOnly)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.StatisticalMagnitudeOnly,
                StatisticalMagnitudeMessage(summary));
        }

        string path = $"measurements/{Uri.EscapeDataString(uuid)}/impulse-response";
        RewApiResult<JsonElement> response = await client
            .GetJsonAsync(path, "windowed=false&normalised=false", cancellationToken).ConfigureAwait(false);
        if (response.Failure is { } failure)
        {
            // A measurement the REW says has an impulse response but will not hand over is one this bridge cannot use:
            // say so in the measurement's terms instead of leaving the REW's status as the answer.
            if (failure.Code == RewApiCodes.NotFound && !summary.HasImpulseResponse)
            {
                return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.NoImpulseResponse,
                    NoImpulseResponseMessage(summary));
            }

            return RewApiResult<RewImpulseResponseData>.Fail(failure);
        }

        JsonElement document = response.Value;
        if (document.ValueKind != JsonValueKind.Object)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.NoImpulseResponse,
                NoImpulseResponseMessage(summary));
        }

        double[]? samples = RewJson.Member(document, "response", "data", "samples", "impulseResponse") is { } samplesValue
            ? RewJson.Array(samplesValue)
            : null;
        if (samples is null)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.BadPayload,
                "O REW devolveu uma resposta ao impulso em um formato que esta ponte não conhece. Use a importação por arquivo.");
        }

        if (samples.Length == 0)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.Empty,
                "A resposta ao impulso devolvida pelo REW não tem nenhuma amostra. Confira a medição no REW.");
        }

        double maxMagnitude = 0.0;
        int computedPeakIndex = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double sample = samples[i];
            if (!double.IsFinite(sample))
            {
                return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.BadPayload,
                    string.Create(CultureInfo.InvariantCulture,
                        $"A amostra {i} da resposta ao impulso do REW não é um número finito. Use a importação por arquivo."));
            }

            double magnitude = Math.Abs(sample);
            if (magnitude > maxMagnitude)
            {
                maxMagnitude = magnitude;
                computedPeakIndex = i;
            }
        }

        if (!(maxMagnitude > 0.0))
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.Empty,
                "A resposta ao impulso devolvida pelo REW tem energia nula (todas as amostras são zero). Confira a medição no REW.");
        }

        // The rate: the response states it, and the summary states it too. The response is the carrier of the samples, so
        // it wins; the summary is the fallback when the response omits it.
        double? rateHz = RewJson.Number(document, "sampleRate", "samplerate", "sampleRateHz") ??
                         summary.SampleRateHz;
        if (rateHz is not { } rate || !(rate > 0))
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.BadPayload,
                "O REW não informou a taxa de amostragem da resposta ao impulso. Use a importação por arquivo.");
        }

        double roundedRate = Math.Round(rate);
        if (Math.Abs(rate - roundedRate) > 1e-6 * Math.Max(1.0, rate) || roundedRate < 1 || roundedRate > int.MaxValue)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.FractionalRate,
                string.Create(PtBrCulture,
                    $"A resposta ao impulso do REW tem uma taxa de {rate:0.####} Hz, que não é um número inteiro de amostras por segundo."));
        }

        double? startTime = RewJson.Number(document, "startTime", "startTimeSeconds", "t0", "timeZero");
        if (startTime is not { } start)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.BadPayload,
                "O REW não informou a base de tempo da resposta ao impulso. Use a importação por arquivo.");
        }

        // The time base must place t = 0 inside the buffer; outside it the samples do not contain the arrival.
        double timeZero = -start * rate;
        if (!(timeZero >= 0) || timeZero >= samples.Length)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.BadPayload,
                string.Create(PtBrCulture,
                    $"O instante t = 0 do REW cai na amostra {timeZero:0.###} de {samples.Length}, fora do buffer: essas amostras não contêm a chegada da referência."));
        }

        string? documentTiming = RewJson.Text(document, "timingReference", "timing", "reference");
        string? timingReference = documentTiming ?? summary.TimingReference;
        bool summaryContradictsLoopback = !string.IsNullOrWhiteSpace(summary.TimingReference) &&
            !DescribesLoopback(summary.TimingReference);
        bool isLoopbackReferenced = DescribesLoopback(timingReference) && !summaryContradictsLoopback;
        if (!isLoopbackReferenced)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(
                RewApiCodes.NoLoopback,
                NoLoopbackMessage(summaryContradictsLoopback ? summary.TimingReference : timingReference));
        }

        // The window: the bridge asked for the un-windowed data (<c>?windowed=false</c>), so what came back is the response
        // itself. A REW that ignored the request is caught only when the payload says so; the measurement's *window
        // settings* describe the view the user has open, not the data this call returned, and reading them as evidence
        // would refuse every measurement whose IR view happens to have a window configured.
        bool isWindowed = StatesWindowApplied(document);
        if (isWindowed)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.WindowApplied,
                "A resposta ao impulso do REW está com a janela de IR aplicada. Desligue a janela na vista de IR do REW e leia de novo.");
        }

        // A minimum-phase measurement: the REW's summary states it when the measurement is one, and the response may say so
        // too. Either is enough — a minimum-phase response has lost the excess phase the import exists to keep.
        bool isMinimumPhase = IsMinimumPhase(summary) || IsMinimumPhase(document);
        if (isMinimumPhase)
        {
            return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.MinimumPhase,
                "A medição do REW é a versão de fase mínima: o tempo de chegada foi removido. Meça novamente com a resposta ao impulso completa.");
        }

        int peakIndex = computedPeakIndex;
        if (RewJson.Member(document, "peakIndex", "peak") is { ValueKind: not JsonValueKind.Null } peakMember)
        {
            int? declaredPeak = RewJson.AsInteger(peakMember);
            if (declaredPeak is not { } candidatePeak ||
                candidatePeak < 0 ||
                candidatePeak >= samples.Length ||
                Math.Abs(samples[candidatePeak]) < maxMagnitude * (1.0 - 1e-6))
            {
                return RewApiResult<RewImpulseResponseData>.Fail(RewApiCodes.BadPayload,
                    "O índice de pico informado pelo REW é incompatível com as amostras da resposta ao impulso. Use a importação por arquivo.");
            }

            peakIndex = candidatePeak;
        }

        double? lowHz = summary.StartFrequencyHz ?? RewJson.Number(document, "startFrequency", "startFreq");
        double? highHz = summary.EndFrequencyHz ?? RewJson.Number(document, "endFrequency", "endFreq");

        return RewApiResult<RewImpulseResponseData>.Ok(new RewImpulseResponseData(
            samples,
            (int)roundedRate,
            start,
            peakIndex,
            lowHz,
            highHz,
            summary.Name,
            isLoopbackReferenced,
            isWindowed,
            isMinimumPhase,
            timingReference));
    }

    /// <summary>
    /// Whether the payload itself says the data was windowed. The bridge asks for un-windowed data, so this only catches a
    /// REW that states it applied a window anyway.
    /// </summary>
    private static bool StatesWindowApplied(JsonElement document) =>
        RewJson.Member(document, "windowed", "windowApplied", "isWindowed") is { } flag &&
        RewJson.AsBoolean(flag) == true;

    private static readonly HashSet<string> AffirmativeLoopbackReferences = new(StringComparer.OrdinalIgnoreCase)
    {
        "loopback",
        "loopback reference",
        "loopback timing",
        "loopback timing reference",
        "loopback as timing reference",
        "loopback as a timing reference",
        "use loopback as timing reference",
        "use loopback as a timing reference",
        "using loopback as timing reference",
        "using a loopback as a timing reference",
        "use loopback as ref",
        "loopback ref",
        "timing reference: loopback"
    };

    internal static bool DescribesLoopback(string? timingReference)
    {
        if (string.IsNullOrWhiteSpace(timingReference))
        {
            return false;
        }

        string normalized = System.Text.RegularExpressions.Regex.Replace(
            timingReference.Trim(), @"\s+", " ");
        return AffirmativeLoopbackReferences.Contains(normalized);
    }

    private static bool IsMinimumPhase(RewMeasurementSummary summary) =>
        (summary.Notes?.Contains("min phase", StringComparison.OrdinalIgnoreCase) ?? false) ||
        (summary.RawKind?.Contains("min phase", StringComparison.OrdinalIgnoreCase) ?? false);

    private static bool IsMinimumPhase(JsonElement document) =>
        RewJson.Member(document, "isMinimumPhase", "minimumPhase") is { } flag &&
        RewJson.AsBoolean(flag) == true;

    private static string StatisticalMagnitudeMessage(RewMeasurementSummary summary)
    {
        string name = string.IsNullOrWhiteSpace(summary.Name) ? summary.Uuid : summary.Name;
        string kind = string.IsNullOrWhiteSpace(summary.RawKind) ? "magnitude estatística" : summary.RawKind;
        return $"A medição '{name}' do REW é uma {kind}: ela tem magnitude, mas não tem resposta ao impulso, fase nem tempo de chegada. " +
            "Meça com sweep e referência de loopback para usar esta medição no alinhamento.";
    }

    private static string NoImpulseResponseMessage(RewMeasurementSummary summary)
    {
        string name = string.IsNullOrWhiteSpace(summary.Name) ? summary.Uuid : summary.Name;
        return $"A medição '{name}' do REW não tem resposta ao impulso. Meça com sweep para usá-la no alinhamento.";
    }

    private static string NoLoopbackMessage(string? timingReference) =>
        timingReference is { Length: > 0 } text
            ? $"A medição do REW usou '{text}' como referência de tempo, e não um loopback: o instante t = 0 dela não tem significado absoluto. Meça com referência de loopback."
            : "A medição do REW não usou referência de tempo por loopback: o instante t = 0 dela não tem significado absoluto. Meça com referência de loopback.";

    /// <summary>
    /// Reads one measurement summary by meaning. The type is decided from every field that could name it, so a release
    /// that renames one still reads the same measurement the same way; a summary that says nothing about its type is
    /// <see cref="RewMeasurementKind.Unknown"/> and the caller must probe the impulse response before using it.
    /// </summary>
    private static RewMeasurementSummary? ReadSummary(JsonElement element, int? index)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? uuid = RewJson.Text(element, "uuid", "id", "measurementUuid");
        if (string.IsNullOrWhiteSpace(uuid))
        {
            // An entry without an identity cannot be resolved later; it is not a measurement this bridge can use.
            return null;
        }

        string? rawKind = RewJson.Text(element, "measurementType", "type", "measurementTypeName", "kind");
        string? timingReference = RewJson.Text(element, "timingReference", "timing");
        string? notes = RewJson.Text(element, "notes", "note");

        return new RewMeasurementSummary(
            Uuid: uuid,
            Index: RewJson.AsInteger(RewJson.Member(element, "index") ?? default) ?? index,
            Name: RewJson.Text(element, "title", "name"),
            Notes: notes,
            Kind: Classify(rawKind, timingReference),
            SampleRateHz: Rate(RewJson.Number(element, "sampleRate", "samplerate", "sampleRateHz")),
            StartFrequencyHz: RewJson.Number(element, "startFreq", "startFrequency", "startFrequencyHz"),
            EndFrequencyHz: RewJson.Number(element, "endFreq", "endFrequency", "endFrequencyHz"),
            TimingReference: timingReference,
            LoopbackDelaySeconds: RewJson.Number(element, "delay", "loopbackDelay", "t0", "timeZero"),
            SignalToNoiseDb: RewJson.Number(element, "signalToNoisedB", "signalToNoise", "snrDb"),
            CreatedUtc: RewJson.Member(element, "date", "created", "createdUtc", "time") is { } date
                ? RewJson.AsInstant(date)
                : null,
            GroupId: RewJson.Text(element, "groupUuid", "groupId"),
            GroupName: RewJson.Text(element, "groupName", "group"),
            RawKind: rawKind);
    }

    /// <summary>
    /// What a measurement can answer, from the two fields that state what it is. The words are the REW's own: a sweep or an
    /// impulse response has an impulse response; an RTA, a spectrum, a stepped or a statistical average does not.
    /// </summary>
    /// <remarks>
    /// Only <paramref name="rawKind"/> and <paramref name="timingReference"/> are read. The measurement's notes are the
    /// user's free text and say nothing about the measurement's type: "Midbass porta esquerda", "cortada em 80 Hz" and
    /// "porta aberta" are ordinary Portuguese descriptions of a sweep, and reading them would refuse a valid measurement
    /// for a substring. A summary that states no type is <see cref="RewMeasurementKind.Unknown"/>, and the caller probes the
    /// impulse response instead of guessing.
    /// </remarks>
    internal static RewMeasurementKind Classify(string? rawKind, string? timingReference)
    {
        foreach (string? field in new[] { rawKind, timingReference })
        {
            if (string.IsNullOrWhiteSpace(field))
            {
                continue;
            }

            if (MentionsStatisticalMagnitude(field))
            {
                return RewMeasurementKind.StatisticalMagnitude;
            }

            if (MentionsImpulseResponse(field))
            {
                return RewMeasurementKind.ImpulseResponse;
            }
        }

        return RewMeasurementKind.Unknown;
    }

    // "RTA" as a word of its own. A plain substring match would read the "rta" inside "porta", "porta-malas", "aberta"
    // and "cortada" — ordinary Portuguese in a car-audio measurement's name and notes — and refuse a valid sweep.
    private static readonly System.Text.RegularExpressions.Regex RtaWord = new(
        @"\brta\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase |
        System.Text.RegularExpressions.RegexOptions.CultureInvariant |
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static bool MentionsStatisticalMagnitude(string text) =>
        RtaWord.IsMatch(text) ||
        text.Contains("real time analyser", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("real time analyzer", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("spectrum", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("statistical", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("average", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("stepped", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("noise", StringComparison.OrdinalIgnoreCase);

    private static bool MentionsImpulseResponse(string text) =>
        text.Contains("sweep", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("impulse", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("ir ", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("log swept", StringComparison.OrdinalIgnoreCase);

    private static int? Rate(double? rateHz)
    {
        if (rateHz is not { } rate || !(rate > 0))
        {
            return null;
        }

        double rounded = Math.Round(rate);
        return Math.Abs(rate - rounded) < 1e-6 * Math.Max(1.0, rate) && rounded <= int.MaxValue
            ? (int)rounded
            : null;
    }

    private static string? ReadVersion(JsonElement document)
    {
        if (RewJson.Member(document, "info") is { ValueKind: JsonValueKind.Object } info &&
            RewJson.Text(info, "version") is { } infoVersion)
        {
            return infoVersion;
        }

        return RewJson.Text(document, "version", "openapi", "apiVersion");
    }

    /// <summary>Releases the client when this bridge created it.</summary>
    public void Dispose()
    {
        if (ownsClient)
        {
            client.Dispose();
        }
    }
}

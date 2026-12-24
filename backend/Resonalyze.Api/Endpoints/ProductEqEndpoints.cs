using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Envelope;
using Resonalyze.Tuning.Eq;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Refinement;

namespace Resonalyze.Api.Endpoints;

/// <summary>
/// Request body for <c>POST /api/eq/review</c> (T22.4): the Auto EQ's proposal for one channel or a left/right pair.
/// </summary>
/// <param name="ChannelId">The channel the proposal is for; required.</param>
/// <param name="PairedChannelId">The other side of a left/right pair; null fits the channel alone.</param>
/// <param name="ObservationId">The MMM observation the channel's response comes from (T21); the latest of that channel
/// when null.</param>
/// <param name="BoostPolicy">"CutsOnly" (the default) or "Allowed".</param>
/// <param name="SlotCount">The channel's PEQ slot count; null reads the generic default.</param>
/// <param name="ResonanceSlots">How many slots stage one may spend; null reads half the budget.</param>
/// <param name="TargetPresetId">A target preset to aim at; null reads the project's own target, then flat.</param>
public sealed record ProductEqReviewRequest(
    string? ChannelId = null,
    string? PairedChannelId = null,
    string? ObservationId = null,
    string? BoostPolicy = null,
    int? SlotCount = null,
    int? ResonanceSlots = null,
    string? TargetPresetId = null);

/// <summary>One PEQ band as the Auto PEQ Table shows it (T22.4).</summary>
/// <param name="Slot">The device slot.</param>
/// <param name="Type">The band shape.</param>
/// <param name="FrequencyHz">The band's frequency, in Hz.</param>
/// <param name="GainDb">The band's gain, in dB.</param>
/// <param name="Q">The Q, in <paramref name="Convention"/>.</param>
/// <param name="Convention">The Q convention the number is dialled in.</param>
/// <param name="Bypassed">The slot is bypassed.</param>
/// <param name="Stage">1 for a resonance, 2 for the broad shape, 0 for a slot kept from the bank.</param>
/// <param name="ResponseDb">The band's OWN response, as <c>[Hz, dB]</c> pairs; null for a kept slot whose band the
/// proposal does not carry.</param>
public sealed record ProductEqBandDto(
    int Slot,
    string Type,
    double FrequencyHz,
    double GainDb,
    double Q,
    string Convention,
    bool Bypassed,
    int Stage,
    List<double?[]>? ResponseDb);

/// <summary>The product EQ proposal as the API shows it (T22.4): everything the Auto EQ modal and the Auto PEQ Table
/// draw, with no NaN or ±Infinity anywhere.</summary>
/// <param name="ChannelId">The channel the proposal is for.</param>
/// <param name="Changed">True when the proposal differs from the bank that came in.</param>
/// <param name="Reason">Why nothing was gained, in Portuguese; null when the proposal is an improvement.</param>
/// <param name="Bands">The proposed bands, in slot order.</param>
/// <param name="TotalEqDb">The whole cascade, preamp included, as <c>[Hz, dB]</c> pairs.</param>
/// <param name="MaxGainMaskDb">The most the bank may lift at each frequency, as <c>[Hz, dB]</c> pairs.</param>
/// <param name="RmsErrorBeforeDb">The RMS deviation from the target before, in dB.</param>
/// <param name="RmsErrorAfterDb">The RMS deviation after, in dB.</param>
/// <param name="HighestBoostDb">The highest total gain the cascade reaches, in dB.</param>
/// <param name="LevelOffsetDb">How far the measurement sat above the target's level, in dB — the level planner's
/// business, never the EQ's.</param>
/// <param name="SlotCount">The channel's PEQ slot count.</param>
/// <param name="Warnings">What the user should know, in Portuguese.</param>
public sealed record ProductEqProposalDto(
    string ChannelId,
    bool Changed,
    string? Reason,
    IReadOnlyList<ProductEqBandDto> Bands,
    List<double?[]> TotalEqDb,
    List<double?[]> MaxGainMaskDb,
    double? RmsErrorBeforeDb,
    double? RmsErrorAfterDb,
    double? HighestBoostDb,
    double? LevelOffsetDb,
    int SlotCount,
    IReadOnlyList<string> Warnings);

/// <summary>The pair's proposal as the API shows it (T22.4).</summary>
/// <param name="Left">The left side.</param>
/// <param name="Right">The right side.</param>
/// <param name="DifferenceBeforeDb">The pair's RMS difference before, in dB.</param>
/// <param name="DifferenceAfterDb">The same after, in dB.</param>
/// <param name="Warnings">What the user should know, in Portuguese.</param>
public sealed record ProductEqPairDto(
    ProductEqProposalDto Left,
    ProductEqProposalDto Right,
    double? DifferenceBeforeDb,
    double? DifferenceAfterDb,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Request body for <c>PUT /api/eq/{channelId}/bank</c> (T22.4): a manual edit of one channel's PEQ bank. Every slot the
/// body lists is validated against the profile before the session accepts it, so a manual edit can never record a band
/// the device cannot dial.
/// </summary>
/// <param name="Slots">The slots to dial, exactly as the user typed them.</param>
/// <param name="DeclarationSource">Where the edit came from; "manual" when null.</param>
/// <param name="ExpectedConfigVersionId">Optional base configuration version id to detect concurrent edits (N02).</param>
/// <param name="ExpectedEnvelopeMapRevision">Optional envelope map revision to detect stale envelope assumptions (N02).</param>
public sealed record ProductEqEditRequest(
    IReadOnlyList<ProductEqSlotEdit>? Slots = null,
    string? DeclarationSource = null,
    string? ExpectedConfigVersionId = null,
    string? ExpectedEnvelopeMapRevision = null);

/// <summary>One slot of a manual edit (T22.4).</summary>
/// <param name="Slot">The device slot, from 1.</param>
/// <param name="Type">The band shape: "Peaking", "LowShelf", "HighShelf", "AllPassFirstOrder", "AllPassSecondOrder".</param>
/// <param name="FrequencyHz">The frequency, in Hz.</param>
/// <param name="GainDb">The gain, in dB.</param>
/// <param name="Q">The Q, in the profile's own convention.</param>
/// <param name="Bypassed">The slot is bypassed.</param>
public sealed record ProductEqSlotEdit(
    int Slot,
    string? Type = null,
    double FrequencyHz = 0.0,
    double GainDb = 0.0,
    double Q = 0.0,
    bool Bypassed = false);

/// <summary>The channel's bank after an edit, as the API shows it (T22.4).</summary>
/// <param name="ChannelId">The channel.</param>
/// <param name="State">"Unknown", "ConfirmedEmpty" or "Known".</param>
/// <param name="Slots">The slots, in device order.</param>
/// <param name="TotalEqDb">The whole cascade, as <c>[Hz, dB]</c> pairs, so the edit is shown as it sounds.</param>
/// <param name="ConfigVersionId">The version the edit was recorded as.</param>
/// <param name="JunctionsToReverify">The junctions whose phase or level this edit moves. The user's delays are kept as
/// dialled, so these need a new alignment check (N05).</param>
public sealed record ProductEqBankDto(
    string ChannelId,
    string State,
    IReadOnlyList<ProductEqBandDto> Slots,
    List<double?[]> TotalEqDb,
    string? ConfigVersionId = null,
    IReadOnlyList<string>? JunctionsToReverify = null);

/// <summary>
/// The product EQ's HTTP surface (T22.4): the Auto EQ's review of one channel or a pair, and the manual edit of a
/// channel's bank. The handlers are static so a test calls them without a server; the arithmetic stays in
/// <see cref="ProductEqEngine"/>.
/// </summary>
public static class ProductEqEndpoints
{
    /// <summary>Problem code of a channel the project does not have.</summary>
    public const string UnknownChannelCode = "UNKNOWN_CHANNEL";

    /// <summary>Problem code of an edit the device or the bank rule refuses.</summary>
    public const string InvalidBankCode = "INVALID_PEQ_BANK";

    /// <summary>Problem code of a request with no usable measurement.</summary>
    public const string NoMeasurementCode = "NO_MEASUREMENT";

    /// <summary>Problem code of a boost policy this API does not know.</summary>
    public const string InvalidPolicyCode = "INVALID_REQUEST";

    private static readonly JsonSerializerOptions Json = WizardEndpoints.SheetJsonOptions;

    /// <summary>Maps the product EQ's routes.</summary>
    public static IEndpointRouteBuilder MapProductEqEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/eq/review", (ProductEqReviewRequest? body, WizardSessionState state) =>
            Review(body, state));
        endpoints.MapPut("/api/eq/{channelId}/bank", (string channelId, ProductEqEditRequest? body, WizardSessionState state) =>
            EditBank(channelId, body, state));
        return endpoints;
    }

    /// <summary><c>POST /api/eq/review</c>: the Auto EQ's proposal for one channel, or for a pair when a paired channel
    /// is named.</summary>
    public static Results<JsonHttpResult<ProductEqProposalDto>, JsonHttpResult<ProductEqPairDto>, ProblemHttpResult> Review(
        ProductEqReviewRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new ProductEqReviewRequest();

        if (string.IsNullOrWhiteSpace(request.ChannelId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Canal não informado", InvalidPolicyCode,
                "Informe o canal a equalizar.");
        }

        ProductEqBoostPolicy policy = ProductEqBoostPolicy.CutsOnly;
        if (!string.IsNullOrWhiteSpace(request.BoostPolicy) &&
            !TryPolicy(request.BoostPolicy, out policy))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Política de boost inválida", InvalidPolicyCode,
                $"A política '{request.BoostPolicy}' não existe; use CutsOnly ou Allowed.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);

        if (!TrySource(snapshot, project, request.ChannelId, request.ObservationId,
                out ProductEqSource source, out ProblemHttpResult? problem))
        {
            return problem!;
        }

        DeviceProfile profile = snapshot.Profile;
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(
            profile, source.SampleRateHz, request.SlotCount);

        TargetCurve? target = ResolveTarget(snapshot);
        DeclaredPeqBank bank = ExistingBank(project, snapshot, request.ChannelId);
        var options = new ProductEqOptions(
            BoostPolicy: policy,
            ResonanceSlots: request.ResonanceSlots);

        ProductEqProposal left;
        try
        {
            left = ProductEqEngine.Propose(new ProductEqRequest(
                source, target, bank, capabilities, EnvelopeOf(snapshot), options));
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Medição insuficiente", NoMeasurementCode, exception.Message);
        }

        if (string.IsNullOrWhiteSpace(request.PairedChannelId))
        {
            return TypedResults.Json(ToDto(left, capabilities), Json, statusCode: StatusCodes.Status200OK);
        }

        // The observation id names ONE channel's round. Passing it to the paired channel would ask for an observation of
        // that other channel and always be refused, so the pair reads each side's own latest observation instead.
        if (!TrySource(snapshot, project, request.PairedChannelId, observationId: null,
                out ProductEqSource paired, out problem))
        {
            return problem!;
        }

        ProductEqCapabilities pairedCapabilities = ProductEqCapabilities.FromProfile(
            profile, paired.SampleRateHz, request.SlotCount);
        ProductEqProposal right;
        try
        {
            right = ProductEqEngine.Propose(new ProductEqRequest(
                paired, target, ExistingBank(project, snapshot, request.PairedChannelId), pairedCapabilities,
                EnvelopeOf(snapshot), options));
        }
        catch (ArgumentException exception)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Medição insuficiente", NoMeasurementCode, exception.Message);
        }

        double before = PairDifference(
            source, paired, capabilities, pairedCapabilities,
            left.AddedBank, right.AddedBank, applied: false);
        double after = PairDifference(
            source, paired, capabilities, pairedCapabilities,
            left.AddedBank, right.AddedBank, applied: true);
        var warnings = new List<string>(left.Warnings.Count + right.Warnings.Count);
        warnings.AddRange(left.Warnings);
        warnings.AddRange(right.Warnings);

        return TypedResults.Json(
            new ProductEqPairDto(
                ToDto(left, capabilities),
                ToDto(right, pairedCapabilities),
                Fn(before),
                Fn(after),
                Array.AsReadOnly(warnings.ToArray())),
            Json,
            statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// <c>PUT /api/eq/{channelId}/bank</c>: records a manual PEQ edit on one channel. Every slot is validated against the
    /// profile's shapes, slots, gain grid and frequency grid, and the bank against the same rule a saved project is read
    /// with, so an edit the repository would refuse never reaches the session.
    /// </summary>
    public static Results<JsonHttpResult<ProductEqBankDto>, ProblemHttpResult> EditBank(
        string channelId, ProductEqEditRequest? request, WizardSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        request ??= new ProductEqEditRequest();

        if (string.IsNullOrWhiteSpace(channelId))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Canal não informado", InvalidPolicyCode,
                "Informe o canal cujo banco será editado.");
        }

        WizardSessionSnapshot snapshot = state.GetSnapshot();
        ProjectSnapshot project = QualityEndpoints.ToSnapshot(snapshot);
        if (project.Channel(channelId) is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Canal desconhecido", UnknownChannelCode,
                $"O canal '{channelId}' não existe no projeto.");
        }

        if (request.Slots is not { } edits)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Banco vazio", InvalidBankCode,
                "Envie os slots do banco; para confirmar que o canal não usa PEQ, envie uma lista vazia.");
        }

        DeviceProfile profile = snapshot.Profile;
        ProductEqCapabilities capabilities = ProductEqCapabilities.FromProfile(profile);
        var slots = new List<DeclaredPeqSlot>(edits.Count);
        string source = string.IsNullOrWhiteSpace(request.DeclarationSource) ? "manual" : request.DeclarationSource.Trim();

        foreach (ProductEqSlotEdit edit in edits)
        {
            if (edit is null)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Slot inválido", InvalidBankCode,
                    "Um slot do banco está vazio.");
            }

            if (!TryBandType(edit.Type, out PeqBandType type))
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Tipo de banda inválido", InvalidBankCode,
                    $"O tipo '{edit.Type}' não existe; use Peaking, LowShelf, HighShelf, AllPassFirstOrder ou " +
                    "AllPassSecondOrder.");
            }

            if (edit.Slot < 1 || edit.Slot > capabilities.SlotCount)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Slot fora da grade", InvalidBankCode,
                    $"O slot {edit.Slot} do canal '{channelId}' está fora dos {capabilities.SlotCount} slots do perfil.");
            }

            if (capabilities.FindSlotParameterProblem(
                    edit.Slot, edit.FrequencyHz, edit.GainDb, edit.Q, channelId) is { } paramProblem)
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Parâmetro fora da grade", InvalidBankCode, paramProblem);
            }

            if (!capabilities.Accepts(type))
            {
                return ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Tipo não aceito pelo perfil", InvalidBankCode,
                    $"O perfil deste processador não realiza bandas do tipo {type}.");
            }

            slots.Add(new DeclaredPeqSlot(
                edit.Slot,
                type,
                edit.FrequencyHz,
                edit.GainDb,
                edit.Q,
                profile.QConvention,
                edit.Bypassed,
                source));
        }

        DeclaredPeqBank bank = slots.Count == 0 ? DeclaredPeqBank.ConfirmedEmpty : DeclaredPeqBank.Known(slots);

        // The same rule a saved project is read with: a known bank lists each slot once.
        if (PeqBankRules.FindProblem(bank) is { } bankProblem)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Banco inválido", InvalidBankCode, bankProblem);
        }

        // Validate operational envelope and base version atomically under the session gate (N02) so concurrent edits
        // or envelope updates never bypass boost protection or leave orphan configuration versions behind.
        IReadOnlyList<double> grid = DisplayGrid(capabilities);
        IReadOnlyList<ChannelConfig> before = [];
        PeqBankEditOutcome outcome = state.UpdateChannelPeqBank(
            channelId,
            bank,
            expectedConfigVersionId: request.ExpectedConfigVersionId,
            expectedEnvelopeMapRevision: request.ExpectedEnvelopeMapRevision,
            validateUnderLock: liveSnapshot =>
            {
                before = liveSnapshot.ConfigVersions[^1].Channels;
                OperationalEnvelope? envelope = EnvelopeOf(liveSnapshot);
                if (envelope?.Channel(channelId) is { MaxGainCeilingDb: { IsKnown: true, Value: { } statedCeiling } } &&
                    double.IsFinite(statedCeiling))
                {
                    ProductEqCapabilities liveCapabilities = ProductEqCapabilities.FromProfile(liveSnapshot.Profile);
                    IReadOnlyList<double> liveGrid = DisplayGrid(liveCapabilities);
                    double ceiling = liveCapabilities.QuantizedBoostCeilingDb(
                        liveCapabilities.BoostCeilingDb(envelope, channelId));

                    foreach (DeclaredPeqSlot slot in bank.Slots)
                    {
                        if (!slot.Bypassed && slot.GainDb > ceiling + 1e-6)
                        {
                            return (
                                "Ganho acima do envelope",
                                InvalidBankCode,
                                $"O ganho de {PtBr.Number(slot.GainDb, 2)} dB do slot {slot.Slot} no canal '{channelId}' " +
                                $"ultrapassa o teto de proteção de {PtBr.Number(ceiling, 2)} dB do envelope operacional.");
                        }
                    }

                    IReadOnlyList<double> checkGrid = EnvelopeCheckGrid(liveGrid, bank, liveCapabilities);
                    double peakCascade = PeakCascadeDb(bank, checkGrid, liveCapabilities);
                    if (peakCascade > ceiling + 1e-6)
                    {
                        return (
                            "Cascata acima do envelope",
                            InvalidBankCode,
                            $"A cascata do banco no canal '{channelId}' atinge {PtBr.Number(peakCascade, 2)} dB e " +
                            $"ultrapassa o teto de proteção de {PtBr.Number(ceiling, 2)} dB do envelope operacional.");
                    }
                }

                return null;
            });

        if (outcome.Status != PeqBankEditStatus.Updated)
        {
            int statusCode = outcome.Status == PeqBankEditStatus.ValidationRejected
                ? StatusCodes.Status400BadRequest
                : StatusCodes.Status409Conflict;
            return ApiProblems.Create(
                statusCode,
                outcome.ErrorTitle ?? "Edição de PEQ recusada",
                outcome.ErrorCode ?? InvalidBankCode,
                outcome.ErrorDetail ?? "Não foi possível gravar o banco PEQ.");
        }

        return TypedResults.Json(
            new ProductEqBankDto(
                channelId,
                bank.State.ToString(),
                ToBandDtos(bank, grid, capabilities),
                ToPairs(grid, CascadeDb(bank, grid, capabilities.ProcessorSampleRateHz)),
                outcome.CurrentConfigVersionId,
                PostEqRealignment.Impacts(profile, state.GetSnapshot().Car, before, outcome.Version!.Channels)
                    .Select(impact => impact.Junction.Name).ToArray()),
            Json,
            statusCode: StatusCodes.Status200OK);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // DTO mapping
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The proposal as the API shows it (T22.4), with every non-finite scalar turned into null.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="proposal"/> or <paramref name="capabilities"/> is null.</exception>
    public static ProductEqProposalDto ToDto(ProductEqProposal proposal, ProductEqCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(capabilities);

        IReadOnlyList<double> grid = DisplayGrid(capabilities);
        var bands = new ProductEqBandDto[proposal.Bands.Count];
        for (int i = 0; i < proposal.Bands.Count; i++)
        {
            ProductEqBandProposal band = proposal.Bands[i];

            // The number the user types into the DSP, in the convention the DSP reads it: the proposal carries the band in
            // RBJ (what the cascade computes), so restating it is what makes the label true. Reporting the RBJ Q under a
            // "Symmetric" or "Classic" label would hand the user a number the device realizes as a different filter.
            PeqBand dialled = PeqQConventions.ToConvention(band.Band, capabilities.QConvention);

            bands[i] = new ProductEqBandDto(
                band.Slot,
                band.Band.Type.ToString(),
                band.Band.FrequencyHz,
                band.Band.GainDb,
                dialled.Q,
                capabilities.QConvention.ToString(),
                Bypassed: false,
                band.Stage,
                ToPairs(band.ResponseDb));
        }

        return new ProductEqProposalDto(
            proposal.ChannelId,
            proposal.Changed,
            proposal.Reason,
            Array.AsReadOnly(bands),
            ToPairs(proposal.TotalEqDb),
            ToPairs(proposal.MaxGainMaskDb),
            Fn(proposal.RmsErrorBeforeDb),
            Fn(proposal.RmsErrorAfterDb),
            Fn(proposal.HighestBoostDb),
            Fn(proposal.LevelOffsetDb),
            capabilities.SlotCount,
            proposal.Warnings);
    }

    private static IReadOnlyList<ProductEqBandDto> ToBandDtos(
        DeclaredPeqBank bank, IReadOnlyList<double> grid, ProductEqCapabilities capabilities)
    {
        var bands = new ProductEqBandDto[bank.Slots.Count];
        for (int i = 0; i < bank.Slots.Count; i++)
        {
            DeclaredPeqSlot slot = bank.Slots[i];
            PeqBand band = slot.ToBand();
            var response = new double[grid.Count];
            for (int j = 0; j < grid.Count; j++)
            {
                response[j] = slot.Bypassed
                    ? 0.0
                    : DigitalEqualizationResponse.MagnitudeDbAt(band, grid[j], capabilities.ProcessorSampleRateHz);
            }

            bands[i] = new ProductEqBandDto(
                slot.Slot,
                slot.Type.ToString(),
                slot.FrequencyHz,
                slot.GainDb,
                slot.Q,
                slot.Convention.ToString(),
                slot.Bypassed,
                Stage: 0,
                ToPairs(grid, response));
        }

        return Array.AsReadOnly(bands);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Resolution helpers
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The channel's measured response as the product EQ reads it (T22.1): the MMM observation the request names, else the
    /// latest observation of that channel. A channel with no observation is refused with the reason, because a product EQ
    /// without a measurement would be a bank nobody asked for.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool TrySource(
        WizardSessionSnapshot snapshot,
        ProjectSnapshot project,
        string channelId,
        string? observationId,
        out ProductEqSource source,
        out ProblemHttpResult? problem)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(project);

        source = null!;
        problem = null;

        if (project.Channel(channelId) is null)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Canal desconhecido", UnknownChannelCode,
                $"O canal '{channelId}' não existe no projeto.");
            return false;
        }

        MmmObservation? chosen;
        if (!string.IsNullOrWhiteSpace(observationId))
        {
            chosen = snapshot.Observations.FirstOrDefault(observation =>
                string.Equals(observation.Id, observationId, StringComparison.Ordinal));
            if (chosen is null)
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Observação desconhecida", NoMeasurementCode,
                    $"O projeto não tem a observação MMM '{observationId}'.");
                return false;
            }

            if (!string.Equals(chosen.ChannelId, channelId, StringComparison.Ordinal))
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Observação de outro canal", NoMeasurementCode,
                    $"A observação '{observationId}' é do canal '{chosen.ChannelId}', não de '{channelId}'.");
                return false;
            }
        }
        else
        {
            chosen = snapshot.Observations
                .Where(observation => string.Equals(observation.ChannelId, channelId, StringComparison.Ordinal))
                .OrderBy(observation => observation.CreatedUtc)
                .ThenBy(observation => observation.Id, StringComparer.Ordinal)
                .LastOrDefault();

            if (chosen is null)
            {
                problem = ApiProblems.Create(
                    StatusCodes.Status400BadRequest, "Sem medição", NoMeasurementCode,
                    $"O canal '{channelId}' ainda não tem nenhuma observação MMM para equalizar.");
                return false;
            }
        }

        try
        {
            source = ProductEqSource.FromObservation(chosen);
        }
        catch (ArgumentException exception)
        {
            problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest, "Medição inválida", NoMeasurementCode, exception.Message);
            return false;
        }

        return true;
    }

    /// <summary>
    /// The target the proposal aims at (T22.1): the project's own target, or flat when the project has none. The target is
    /// the project's, never a curve invented here — a preset the user picked in the wizard is already the project's target
    /// by the time it reaches the engine.
    /// </summary>
    public static TargetCurve? ResolveTarget(WizardSessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return snapshot.Target is { } spec ? TargetCurve.FromSpec(spec).Curve : null;
    }

    /// <summary>The bank the channel already dials (T22.1): its current version's, or the unknown bank when the project
    /// says nothing about it.</summary>
    public static DeclaredPeqBank ExistingBank(
        ProjectSnapshot project, WizardSessionSnapshot snapshot, string channelId)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(snapshot);

        ChannelConfig? config = project.ChannelConfigFor(snapshot.CurrentConfigVersion?.Id, channelId);
        return config?.PeqBank ?? DeclaredPeqBank.Unknown;
    }

    private static OperationalEnvelope? EnvelopeOf(WizardSessionSnapshot snapshot)
    {
        if (snapshot.EnvelopeMap is not { } map)
        {
            return null;
        }

        return EnvelopeRules.EnvelopeOf(map, snapshot.EnvelopeTrials ?? Array.Empty<StepTestTrial>());
    }

    private static bool TryPolicy(string text, out ProductEqBoostPolicy policy)
    {
        foreach (ProductEqBoostPolicy candidate in Enum.GetValues<ProductEqBoostPolicy>())
        {
            if (string.Equals(candidate.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                policy = candidate;
                return true;
            }
        }

        policy = ProductEqBoostPolicy.CutsOnly;
        return false;
    }

    private static bool TryBandType(string? text, out PeqBandType type)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            type = PeqBandType.Peaking;
            return true;
        }

        foreach (PeqBandType candidate in Enum.GetValues<PeqBandType>())
        {
            if (string.Equals(candidate.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                type = candidate;
                return true;
            }
        }

        type = PeqBandType.Peaking;
        return false;
    }

    // The pair's RMS difference, with or without the bands the two proposals ADD. The sources are the observations' own
    // levels, which already carry whatever chain each side plays, so adding the whole bank would count every locked slot
    // twice: only the added bands are applied.
    private static double PairDifference(
        ProductEqSource left,
        ProductEqSource right,
        ProductEqCapabilities leftCapabilities,
        ProductEqCapabilities rightCapabilities,
        DeclaredPeqBank leftAdded,
        DeclaredPeqBank rightAdded,
        bool applied)
    {
        double lo = Math.Max(left.MagnitudeDb[0].X, right.MagnitudeDb[0].X);
        double hi = Math.Min(left.MagnitudeDb[^1].X, right.MagnitudeDb[^1].X);
        lo = Math.Max(lo, Math.Max(leftCapabilities.MinFrequencyHz, rightCapabilities.MinFrequencyHz));
        hi = Math.Min(hi, Math.Min(leftCapabilities.MaxFrequencyHz, rightCapabilities.MaxFrequencyHz));
        if (!(hi > lo))
        {
            return double.NaN;
        }

        IReadOnlyList<double> grid = DisplayGrid(leftCapabilities, lo, hi);
        double[] l = Sample(left.MagnitudeDb, grid);
        double[] r = Sample(right.MagnitudeDb, grid);
        if (applied)
        {
            double[] lc = CascadeDb(leftAdded, grid, leftCapabilities.ProcessorSampleRateHz);
            double[] rc = CascadeDb(rightAdded, grid, rightCapabilities.ProcessorSampleRateHz);
            for (int i = 0; i < grid.Count; i++)
            {
                if (double.IsFinite(l[i]) && double.IsFinite(lc[i]))
                {
                    l[i] += lc[i];
                }

                if (double.IsFinite(r[i]) && double.IsFinite(rc[i]))
                {
                    r[i] += rc[i];
                }
            }
        }

        double sum = 0.0;
        int count = 0;
        for (int i = 0; i < grid.Count; i++)
        {
            if (!double.IsFinite(l[i]) || !double.IsFinite(r[i]))
            {
                continue;
            }

            double difference = l[i] - r[i];
            sum += difference * difference;
            count++;
        }

        return count > 0 ? Math.Sqrt(sum / count) : double.NaN;
    }

    private static double[] Sample(IReadOnlyList<SignalPoint> points, IReadOnlyList<double> grid)
    {
        var values = new double[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            values[i] = SampleAt(points, grid[i]);
        }

        return values;
    }

    private static double SampleAt(IReadOnlyList<SignalPoint> points, double frequencyHz)
    {
        int count = points.Count;
        if (count == 0 || frequencyHz < points[0].X || frequencyHz > points[count - 1].X)
        {
            return double.NaN;
        }

        int lo = 0;
        int hi = count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (points[mid].X <= frequencyHz)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        SignalPoint a = points[lo];
        SignalPoint b = points[hi];
        if (!double.IsFinite(a.Y) || !double.IsFinite(b.Y))
        {
            return double.NaN;
        }

        double span = Math.Log(b.X) - Math.Log(a.X);
        if (!(span > 0.0))
        {
            return a.Y;
        }

        return a.Y + (Math.Log(frequencyHz) - Math.Log(a.X)) / span * (b.Y - a.Y);
    }

    private static double[] CascadeDb(DeclaredPeqBank bank, IReadOnlyList<double> grid, int processorSampleRateHz)
    {
        var values = new double[grid.Count];
        if (bank.State == PeqDeclarationState.Unknown)
        {
            for (int i = 0; i < grid.Count; i++)
            {
                values[i] = double.NaN;
            }

            return values;
        }

        PeqBand[] bands = bank.ActiveBands();
        for (int i = 0; i < grid.Count; i++)
        {
            double total = 0.0;
            for (int b = 0; b < bands.Length; b++)
            {
                total += DigitalEqualizationResponse.MagnitudeDbAt(bands[b], grid[i], processorSampleRateHz);
            }

            values[i] = total;
        }

        return values;
    }

    private static IReadOnlyList<double> DisplayGrid(ProductEqCapabilities capabilities) =>
        DisplayGrid(capabilities, capabilities.MinFrequencyHz, capabilities.MaxFrequencyHz);

    private static IReadOnlyList<double> DisplayGrid(
        ProductEqCapabilities capabilities, double lowHz, double highHz)
    {
        double ratio = Math.Pow(2.0, 1.0 / ProductEqEngine.ReportPointsPerOctave);
        var grid = new List<double>(512);
        for (double value = lowHz; value <= highHz; value *= ratio)
        {
            grid.Add(value);
        }

        if (grid.Count == 0 || grid[^1] < highHz)
        {
            grid.Add(highHz);
        }

        return grid;
    }

    // Envelope verification grid: includes the display grid plus every active slot's exact center frequency, dense
    // local samples around each center (including bandwidth-scaled offsets for narrow high-Q bells), and geometric
    // midpoints between active slots so overlapping narrow peaks can never slip between display grid bins.
    private static IReadOnlyList<double> EnvelopeCheckGrid(
        IReadOnlyList<double> displayGrid, DeclaredPeqBank bank, ProductEqCapabilities capabilities)
    {
        double nyquist = capabilities.ProcessorSampleRateHz * 0.5;
        double minHz = Math.Max(1.0, capabilities.MinFrequencyHz);
        double maxHz = Math.Min(capabilities.MaxFrequencyHz, nyquist * 0.999);

        var points = new List<double>(displayGrid.Count + bank.Slots.Count * 16);
        points.AddRange(displayGrid);

        var activeCenters = new List<double>(bank.Slots.Count);
        double[] relativeOffsets = { -0.02, -0.01, -0.005, -0.0025, -0.001, 0.0, 0.001, 0.0025, 0.005, 0.01, 0.02 };

        foreach (DeclaredPeqSlot slot in bank.Slots)
        {
            if (slot.Bypassed || !double.IsFinite(slot.FrequencyHz) || slot.FrequencyHz <= 0.0)
            {
                continue;
            }

            double fc = Math.Clamp(slot.FrequencyHz, minHz, maxHz);
            activeCenters.Add(fc);
            points.Add(fc);

            double qScale = slot.Q > 1.0 && double.IsFinite(slot.Q) ? 1.0 / slot.Q : 1.0;
            foreach (double offset in relativeOffsets)
            {
                double f1 = fc * (1.0 + offset);
                if (f1 >= minHz && f1 <= maxHz)
                {
                    points.Add(f1);
                }

                double f2 = fc * (1.0 + offset * qScale);
                if (f2 >= minHz && f2 <= maxHz)
                {
                    points.Add(f2);
                }
            }
        }

        for (int i = 0; i < activeCenters.Count; i++)
        {
            for (int j = i + 1; j < activeCenters.Count; j++)
            {
                double mid = Math.Sqrt(activeCenters[i] * activeCenters[j]);
                if (mid >= minHz && mid <= maxHz)
                {
                    points.Add(mid);
                }
            }
        }

        points.Sort();
        return points;
    }

    // Finds the continuous peak of the bank's cascade by evaluating the dense check grid and numerically refining
    // every local maximum (as well as the interval between each adjacent pair of active band centers) with
    // golden-section search so ultra-narrow overlapping bells (e.g. Q=100) cannot exceed the ceiling between bins.
    private static double PeakCascadeDb(
        DeclaredPeqBank bank, IReadOnlyList<double> checkGrid, ProductEqCapabilities capabilities)
    {
        if (bank.State == PeqDeclarationState.Unknown || checkGrid.Count == 0)
        {
            return 0.0;
        }

        PeqBand[] bands = bank.ActiveBands();
        if (bands.Length == 0)
        {
            return 0.0;
        }

        int sampleRateHz = capabilities.ProcessorSampleRateHz;
        double[] values = CascadeDb(bank, checkGrid, sampleRateHz);
        double peak = 0.0;
        for (int i = 0; i < values.Length; i++)
        {
            if (double.IsFinite(values[i]) && values[i] > peak)
            {
                peak = values[i];
            }
        }

        // Refine every local maximum on the sorted check grid.
        for (int i = 0; i < values.Length; i++)
        {
            double current = values[i];
            if (!double.IsFinite(current) || current <= 0.0)
            {
                continue;
            }

            bool isLocalMax =
                (i == 0 || !double.IsFinite(values[i - 1]) || current >= values[i - 1]) &&
                (i == values.Length - 1 || !double.IsFinite(values[i + 1]) || current >= values[i + 1]);
            if (!isLocalMax)
            {
                continue;
            }

            double lo = checkGrid[Math.Max(0, i - 1)];
            double hi = checkGrid[Math.Min(values.Length - 1, i + 1)];
            if (hi > lo)
            {
                double refined = MaximizeCascadeOnBracket(bands, lo, hi, sampleRateHz);
                if (double.IsFinite(refined) && refined > peak)
                {
                    peak = refined;
                }
            }
        }

        // Also refine directly between each adjacent pair of active slot center frequencies.
        double nyquist = sampleRateHz * 0.5;
        double minHz = Math.Max(1.0, capabilities.MinFrequencyHz);
        double maxHz = Math.Min(capabilities.MaxFrequencyHz, nyquist * 0.999);
        var centers = new List<double>(bands.Length);
        foreach (PeqBand band in bands)
        {
            if (double.IsFinite(band.FrequencyHz) && band.FrequencyHz > 0.0)
            {
                centers.Add(Math.Clamp(band.FrequencyHz, minHz, maxHz));
            }
        }

        centers.Sort();
        for (int i = 0; i + 1 < centers.Count; i++)
        {
            if (centers[i + 1] > centers[i])
            {
                double refined = MaximizeCascadeOnBracket(bands, centers[i], centers[i + 1], sampleRateHz);
                if (double.IsFinite(refined) && refined > peak)
                {
                    peak = refined;
                }
            }
        }

        return peak;
    }

    private static double CascadeDbAt(PeqBand[] bands, double frequencyHz, int processorSampleRateHz)
    {
        double total = 0.0;
        for (int b = 0; b < bands.Length; b++)
        {
            total += DigitalEqualizationResponse.MagnitudeDbAt(bands[b], frequencyHz, processorSampleRateHz);
        }

        return total;
    }

    private static double MaximizeCascadeOnBracket(
        PeqBand[] bands, double loHz, double hiHz, int processorSampleRateHz)
    {
        const double invPhi = 0.6180339887498949; // (sqrt(5) - 1) / 2
        double a = loHz;
        double b = hiHz;
        double c = b - invPhi * (b - a);
        double d = a + invPhi * (b - a);
        double fc = CascadeDbAt(bands, c, processorSampleRateHz);
        double fd = CascadeDbAt(bands, d, processorSampleRateHz);

        for (int iter = 0; iter < 40; iter++)
        {
            if (fc < fd)
            {
                a = c;
                c = d;
                fc = fd;
                d = a + invPhi * (b - a);
                fd = CascadeDbAt(bands, d, processorSampleRateHz);
            }
            else
            {
                b = d;
                d = c;
                fd = fc;
                c = b - invPhi * (b - a);
                fc = CascadeDbAt(bands, c, processorSampleRateHz);
            }
        }

        double mid = 0.5 * (a + b);
        double fm = CascadeDbAt(bands, mid, processorSampleRateHz);
        return Math.Max(fm, Math.Max(fc, fd));
    }

    private static List<double?[]> ToPairs(IReadOnlyList<double> grid, double[] values)
    {
        var pairs = new List<double?[]>(grid.Count);
        for (int i = 0; i < grid.Count; i++)
        {
            pairs.Add([grid[i], double.IsFinite(values[i]) ? values[i] : null]);
        }

        return pairs;
    }

    private static List<double?[]> ToPairs(IReadOnlyList<SignalPoint> points)
    {
        var pairs = new List<double?[]>(points.Count);
        foreach (SignalPoint point in points)
        {
            pairs.Add([point.X, double.IsFinite(point.Y) ? point.Y : null]);
        }

        return pairs;
    }

    private static double? Fn(double value) => double.IsFinite(value) ? value : null;
}

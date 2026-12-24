using System.Numerics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Verification;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// The verification after the sheet is applied (Req. 23.1), end to end through the production routes: the sheet is
/// exported, the verification round is opened by the public action, the four sums are recorded in it, and the comparison
/// runs against the applied version.
/// </summary>
/// <remarks>
/// The setup is deliberately the one a user has: r0/v0 with its individual captures and NOTHING else. The test never calls
/// <c>state.AddRound</c> and never copies the individual captures into a second round, because both of those hid the
/// defect — the verification read its plants from whatever round it was given, so a project that recorded its sums in the
/// applied version's round had no cabin to predict from, and the report came back with every band unreadable.
/// </remarks>
[Collection(CaptureCollection.Name)]
public sealed class Onda3VerificationRoundTests
{
    private const int SampleRate = 48_000;
    private const int BandLength = 32_768;
    private const string Point = "p5";

    [Fact]
    public void TheAppliedVersionVerifiesAgainstItsOwnRound_WithoutTouchingTheRawOne()
    {
        // The acceptance case, in the order the user walks it: export the sheet through the production route, open the
        // verification round through the public action, record the four sums there, and compare.
        WizardSessionState state = RawProject();

        ExportSheetDto exported = ExportSheet(state);
        string applied = exported.ConfigVersionId;

        // The action is explicit and idempotent: repeating it reuses the round instead of opening a second one.
        VerificationRoundDto first = StartRound(state, applied);
        Assert.True(first.Created);
        Assert.Equal(applied, first.ConfigVersionId);
        // The exported version keeps the EQ the engine knew: without it no sum of this version could be predicted.
        Assert.All(state.GetSnapshot().ConfigVersions.Single(version => version.Id == applied).Channels,
            channel => Assert.Equal(PeqDeclarationState.ConfirmedEmpty, channel.PeqBank?.State));
        VerificationRoundDto again = StartRound(state, applied);
        Assert.False(again.Created);
        Assert.Equal(first.Round.Id, again.Round.Id);

        // The initial round stays where it was: r0/v0, with its individual captures, still acoustic.
        WizardSessionSnapshot afterRounds = state.GetSnapshot();
        RoundDocument raw = afterRounds.Rounds.Single(round => round.ConfigVersionId == "v0");
        Assert.All(
            ProjectMapper.ToCaptureDocuments(afterRounds.Captures).Where(capture => capture.RoundId == raw.Id),
            capture => Assert.Equal(CaptureKind.Acoustic, capture.Kind));
        Assert.All(
            ProjectMapper.ToCaptureDocuments(afterRounds.Captures)
                .Where(capture => capture.RoundId == first.Round.Id),
            capture => Assert.Equal(CaptureKind.VerificationSum, capture.Kind));

        // The four sums are recorded in the applied version's round, through the same handler the UI calls.
        foreach ((SumKind kind, string[] members) in FourSums())
        {
            IResult recorded = MeasureSum(state, first.Round, kind, members);
            Assert.IsType<Ok<MeasurementDisplayDto>>(recorded);
        }

        var result = VerificationEndpoints.Verify(new VerifyRequest(first.Round.Id, applied), state);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        Assert.Equal(first.Round.Id, dto.Context.RoundId);
        Assert.Equal(applied, dto.Context.RoundConfigVersionId);
        Assert.Equal(applied, dto.Context.AppliedConfigVersionId);

        // Every sum was compared: the plants came from r0 and the sums from r1, so no band is unreadable and the report is
        // the whole system's. The verdict itself is the measured car's — this fixture's captures are not the sheet's — but
        // the COMPARISON is complete, which is what a verification with no plant could not produce.
        Assert.True(dto.Sums.Count == 4, Describe(dto));
        Assert.All(dto.Sums, sum => Assert.True(sum.CoverageComplete, Describe(dto)));
        Assert.All(dto.Sums, sum => Assert.Empty(sum.UnreadableBands));
        Assert.All(dto.Sums, sum => Assert.All(sum.Bands, band => Assert.NotNull(band.RmsErrorDb)));
    }

    [Fact]
    public void WithoutAPlantRound_TheComparisonReportsInsufficientCoverage()
    {
        // The control of the rule above: the sums are the only captures of the applied version's round. A verification that
        // finds no cabin must say so — every band unreadable, passed=false — instead of predicting from nothing.
        WizardSessionState state = RawProject();
        ExportSheetDto exported = ExportSheet(state);
        VerificationRoundDto round = StartRound(state, exported.ConfigVersionId);

        foreach ((SumKind kind, string[] members) in FourSums())
        {
            MeasureSum(state, round.Round, kind, members);
        }

        // The project is stripped of its individual captures, which is what a project measured only after the sheet would
        // look like to the prediction.
        WizardSessionState withoutPlants = WithoutAcousticCaptures(state);

        var result = VerificationEndpoints.Verify(
            new VerifyRequest(round.Round.Id, exported.ConfigVersionId), withoutPlants);

        var dto = Assert.IsType<JsonHttpResult<VerifyDto>>(result.Result).Value!;
        Assert.False(dto.Passed);
        Assert.All(dto.Sums, sum => Assert.False(sum.CoverageComplete));
        Assert.All(dto.Sums, sum => Assert.NotEmpty(sum.UnreadableBands));
    }

    [Fact]
    public void ALeftBassSumThatNamesTheRightMidbass_IsRefusedBeforeTheSweep()
    {
        // The composition is the protocol's (Req. 23.1). [sub, mb-r] sent as the left bass sum used to be stored and
        // compared at a junction the engine never had.
        WizardSessionState state = RawProject();
        ExportSheetDto exported = ExportSheet(state);
        VerificationRoundDto round = StartRound(state, exported.ConfigVersionId);
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        MeasureRequest request = SumRequest(round.Round, SumKind.SubMidbassLeft, new[] { "sub", "mb-r" });
        IResult result = MeasureEndpoints.Measure(request, CancellationToken.None, service, state).GetAwaiter().GetResult();

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Equal(SumComposition.MismatchCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);

        // Nothing was played and nothing was stored: the round still holds only what it held before the call.
        Assert.Empty(backend.Runs);
        Assert.DoesNotContain(
            ProjectMapper.ToCaptureDocuments(state.GetSnapshot().Captures),
            capture => capture.Kind == CaptureKind.VerificationSum);
    }

    [Fact]
    public void ALeftBassSumWithItsOwnMembers_IsAccepted_AndTheSystemSumLeavesOutTheRear()
    {
        // The controls: the protocol's own composition is accepted, and a duplicated or unknown member is not.
        WizardSessionState state = RawProject(withRear: true);
        ExportSheetDto exported = ExportSheet(state);
        VerificationRoundDto round = StartRound(state, exported.ConfigVersionId);

        Assert.IsType<Ok<MeasurementDisplayDto>>(
            MeasureSum(state, round.Round, SumKind.SubMidbassLeft, new[] { "sub", "mb-l" }));

        // The System sum excludes the rear fill: the members the record is stored with are the topology's, not the client's.
        IResult system = MeasureSum(state, round.Round, SumKind.System, new[] { "sub", "mb-l", "mb-r", "tw-l" });
        Assert.IsType<Ok<MeasurementDisplayDto>>(system);

        CaptureDocument stored = ProjectMapper.ToCaptureDocuments(state.GetSnapshot().Captures)
            .Single(capture => capture.Sum == SumKind.System);
        Assert.DoesNotContain("rear-l", stored.MemberChannelIds);

        // A duplicated member and a channel the project does not have are both refused, with their own code.
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());
        foreach (string[] members in new[] { new[] { "sub", "sub" }, new[] { "sub", "ghost" } })
        {
            IResult refused = MeasureEndpoints.Measure(
                SumRequest(round.Round, SumKind.SubMidbassLeft, members), CancellationToken.None, service, state)
                .GetAwaiter().GetResult();
            ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(refused);
            Assert.Equal(SumComposition.MismatchCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        }

        Assert.Empty(backend.Runs);
    }

    [Fact]
    public void AGroupSumThatNamesTheSameMemberTwice_IsRefusedBeforeTheSweep()
    {
        // O item 6: a recusa de membro duplicado valia para as somas nomeadas; a soma por grupo usava uma lista e o
        // `Contains` ordinal, que também recusava — mas o ramo agora é um conjunto, e este teste prende a regra: um canal
        // nomeado duas vezes tocaria duas vezes na captura e uma só na previsão.
        WizardSessionState state = RawProject();
        ExportSheetDto exported = ExportSheet(state);
        VerificationRoundDto round = StartRound(state, exported.ConfigVersionId);
        var backend = new FakeAudioBackend();
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());

        MeasureRequest request = SumRequest(round.Round, SumKind.SubMidbassLeft, new[] { "sub", "mb-l" });
        request.Soma = null;
        request.Grupo = "grave";
        request.Membros = new[] { "sub", "mb-l", "mb-l" };

        IResult result = MeasureEndpoints.Measure(request, CancellationToken.None, service, state).GetAwaiter().GetResult();

        ProblemHttpResult problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        // A soma por grupo não é uma das quatro do protocolo, então o código é o de soma desconhecida — o que importa é
        // que a composição é recusada ANTES do sweep, com a razão certa.
        Assert.Equal(SumComposition.UnknownSumCode, problem.ProblemDetails.Extensions[ApiProblems.CodeKey]);
        Assert.Contains("mais de uma vez", problem.ProblemDetails.Detail, StringComparison.Ordinal);
        Assert.Empty(backend.Runs);

        // A composição sem repetição continua aceita, e a ordem que o cliente deu é a que fica gravada.
        request.Membros = new[] { "mb-l", "sub" };
        IResult accepted = MeasureEndpoints.Measure(request, CancellationToken.None, service, state).GetAwaiter().GetResult();
        Assert.IsType<Ok<MeasurementDisplayDto>>(accepted);
        CaptureDocument stored = ProjectMapper.ToCaptureDocuments(state.GetSnapshot().Captures)
            .Single(capture => capture.MemberChannelIds is { Count: 2 });
        Assert.Equal(new[] { "mb-l", "sub" }, stored.MemberChannelIds);
    }

    [Fact]
    public void AmongSeveralAcquisitionRounds_TheOneAtTheVerificationRateWins()
    {
        // O item 6: com mais de uma rodada de aquisição candidata, a que tem capturas na MESMA taxa da rodada de
        // verificação é a escolhida — as plantas são convoluídas com os impulsos das somas, e uma rodada medida em outra
        // taxa seria comparada na base de tempo errada. Sem candidata na taxa, a mais recente continua valendo.
        WizardSessionState state = RawProject();
        WizardSessionSnapshot before = state.GetSnapshot();

        // A rodada de verificação nasce na taxa do processador do perfil, então é essa a taxa que a aquisição tem de ter.
        int processorRate = before.Profile.Grid.ProcessorSampleRateHz;
        Assert.NotEqual(96_000, processorRate);

        // r0 passa a ser medida na taxa do processador, e uma rodada MAIS NOVA (r96) é medida a 96 kHz. Sem a regra da
        // taxa, a mais recente venceria e as plantas viriam de uma rodada medida em outra taxa.
        var rounds = new List<RoundDocument>
        {
            new("r0", "v0", processorRate, CaptureSource.Native, DateTimeOffset.UtcNow),
            new("r96", "v0", 96_000, CaptureSource.Native, DateTimeOffset.UtcNow.AddMinutes(1))
        };
        CaptureDocument[] captures =
        [
            ProjectMapper.ToCaptureDocument(Record("sub-r0", "sub", "r0", 8.0, 80.0, processorRate)),
            ProjectMapper.ToCaptureDocument(Record("mb-l-r0", "mb-l", "r0", 3.0, 2_000.0, processorRate)),
            ProjectMapper.ToCaptureDocument(Record("sub-r96", "sub", "r96", 8.0, 80.0, 96_000)),
            ProjectMapper.ToCaptureDocument(Record("mb-l-r96", "mb-l", "r96", 3.0, 2_000.0, 96_000))
        ];
        var project = new WizardSessionState(new InMemoryCaptureSession());
        project.LoadDocument(new ProjectDocument(
            ProjectDocument.CurrentFormatVersion, "onda3-rate", before.ProjectName,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, before.Car,
            ProjectMapper.ToProfileState(before.Profile), before.Target, before.ConfigVersions,
            Array.AsReadOnly(rounds.ToArray()), Array.AsReadOnly(captures), before.Variants));

        ExportSheetDto exported = ExportSheet(project);
        VerificationRoundDto round = StartRound(project, exported.ConfigVersionId);
        Assert.Equal(processorRate, round.Round.SampleRateHz);

        // r0 é a escolhida: é a candidata cujas capturas estão na taxa da rodada de verificação, mesmo sendo a mais velha.
        Assert.Equal("r0", VerificationEndpoints.AcquisitionRoundOf(project.GetSnapshot(), round.Round.Id));

        // Sem nenhuma captura na taxa da verificação, a mais recente é a escolhida — o comportamento de sempre.
        var only96 = new WizardSessionState(new InMemoryCaptureSession());
        only96.LoadDocument(new ProjectDocument(
            ProjectDocument.CurrentFormatVersion, "onda3-rate-96", before.ProjectName,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, before.Car,
            ProjectMapper.ToProfileState(before.Profile), before.Target, before.ConfigVersions,
            Array.AsReadOnly(rounds.ToArray()),
            Array.AsReadOnly(new[]
            {
                ProjectMapper.ToCaptureDocument(Record("sub-r96", "sub", "r96", 8.0, 80.0, 96_000)),
                ProjectMapper.ToCaptureDocument(Record("mb-l-r96", "mb-l", "r96", 3.0, 2_000.0, 96_000))
            }),
            before.Variants));
        Assert.Equal("r96", VerificationEndpoints.AcquisitionRoundOf(only96.GetSnapshot(), round.Round.Id));
    }

    // ---- The project and the routes -------------------------------------------------------------------------

    private static (SumKind Kind, string[] Members)[] FourSums() =>
    [
        (SumKind.SubMidbassLeft, new[] { "sub", "mb-l" }),
        (SumKind.SubMidbassRight, new[] { "sub", "mb-r" }),
        (SumKind.FrontLeftRight, new[] { "mb-l", "mb-r", "tw-l" }),
        (SumKind.System, new[] { "sub", "mb-l", "mb-r", "tw-l" })
    ];

    /// <summary>
    /// The project a user has after the first measurement round: r0/v0 with each channel's individual capture at p5 and
    /// nothing else. There is no second round and no copy of the individual captures anywhere.
    /// </summary>
    private static WizardSessionState RawProject(bool withRear = false)
    {
        var channels = new List<ChannelSetup>
        {
            new("sub", "Sub", 1, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
            new("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
            new("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0),
            new("tw-l", "TW L", 4, ChannelRole.Tweeter, ChannelSide.Left, 95.0)
        };
        if (withRear)
        {
            channels.Add(new ChannelSetup("rear-l", "Rear L", 5, ChannelRole.Rear, ChannelSide.Left, null));
        }

        var session = new InMemoryCaptureSession();
        var state = new WizardSessionState(session);
        state.SetCarSetup(new CarSetup(ListeningPosition.Driver, SteeringSide.Lhd, Array.AsReadOnly(channels.ToArray())));
        state.AppendConfigVersion(new ConfigVersion("v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, null, null,
            Array.AsReadOnly(channels.Select(channel => new ChannelConfig(
                channel.ChannelId, 0.0, false, 0.0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty)).ToArray())));
        state.AddRound(new RoundDocument("r0", "v0", SampleRate, CaptureSource.Native, DateTimeOffset.UtcNow));

        foreach ((string channelId, double arrivalMs, double cornerHz) in new (string, double, double)[]
        {
            ("sub", 8.0, 80.0), ("mb-l", 3.0, 2_000.0), ("mb-r", 3.2, 2_000.0), ("tw-l", 3.1, 8_000.0),
            ("rear-l", 3.4, 2_000.0)
        })
        {
            if (channels.Any(channel => channel.ChannelId == channelId))
            {
                session.AddOrUpdate(Record($"{channelId}-r0", channelId, "r0", arrivalMs, cornerHz));
            }
        }

        return state;
    }

    /// <summary>A copy of the project with its acoustic captures removed, so the prediction finds no plant.</summary>
    private static WizardSessionState WithoutAcousticCaptures(WizardSessionState state)
    {
        WizardSessionSnapshot snapshot = state.GetSnapshot();
        var stripped = new WizardSessionState(new InMemoryCaptureSession());
        stripped.LoadDocument(new ProjectDocument(
            ProjectDocument.CurrentFormatVersion,
            "onda3-verification-round",
            snapshot.ProjectName,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            snapshot.Car,
            ProjectMapper.ToProfileState(snapshot.Profile),
            snapshot.Target,
            snapshot.ConfigVersions,
            snapshot.Rounds,
            Array.AsReadOnly(ProjectMapper.ToCaptureDocuments(snapshot.Captures)
                .Where(capture => capture.Kind == CaptureKind.VerificationSum)
                .ToArray()),
            snapshot.Variants));
        return stripped;
    }

    private static ExportSheetDto ExportSheet(WizardSessionState state)
    {
        var result = WizardEndpoints.ExportSheet(new ExportSheetRequest(), state, ports: null, solve: CannedSolve);
        return Assert.IsType<JsonHttpResult<ExportSheetDto>>(result.Result).Value!;
    }

    private static VerificationRoundDto StartRound(WizardSessionState state, string versionId)
    {
        var result = VerificationRoundEndpoints.Start(new StartVerificationRoundRequest(versionId), state);
        return Assert.IsType<JsonHttpResult<VerificationRoundDto>>(result.Result).Value!;
    }

    private static IResult MeasureSum(
        WizardSessionState state, RoundDocument round, SumKind kind, string[] members)
    {
        var backend = new FakeAudioBackend(new FakeCaptureSpec(ArrivalMs: 4.0));
        var service = new NativeCaptureService(backend, FakeAudioDeviceProbe.TwoInTwoOut());
        return MeasureEndpoints.Measure(
            SumRequest(round, kind, members), CancellationToken.None, service, state).GetAwaiter().GetResult();
    }

    private static MeasureRequest SumRequest(RoundDocument round, SumKind kind, string[] members) => new()
    {
        InputDeviceId = 0,
        OutputDeviceId = 0,
        MicChannel = 0,
        LoopbackChannel = 1,
        OutputChannel = 0,
        SampleRate = round.SampleRateHz,
        SweepLength = round.SampleRateHz,
        SweepCount = 1,
        SweepLevelDbfs = -12.0,
        LowFrequencyHz = 20.0,
        HighFrequencyHz = 20_000.0,
        Name = $"soma {kind}",
        Canal = members[0],
        Ponto = Point,
        Rodada = round.Id,
        Kind = CaptureKind.VerificationSum,
        Soma = kind,
        Membros = members
    };

    private static StoredMeasurementRecord Record(
        string id, string channelId, string roundId, double arrivalMs, double cornerHz, int sampleRate = SampleRate)
    {
        double[] impulse = BandImpulse(arrivalMs, cornerHz, sampleRate);
        return new StoredMeasurementRecord(
            Id: id, Name: id, SampleRate: sampleRate, PeakIndex: PeakOf(impulse),
            ImpulseResponse: impulse, ComplexImpulseResponse: Array.ConvertAll(impulse, sample => new Complex(sample, 0.0)),
            Coherence: null, HasLoopbackReference: true, LowFrequencyHz: 20.0, HighFrequencyHz: 20_000.0,
            CreatedAtUtc: DateTime.UtcNow, SuggestedRole: "Subwoofer",
            MicPeakDbfs: -6.0, LoopbackPeakDbfs: -6.0, ClippingDetected: false,
            ChannelId: channelId, PointId: Point, RoundId: roundId,
            Quality: new QualityVerdict(CheckStatus.Passed, Array.Empty<QualityCheck>()),
            Kind: CaptureKind.Acoustic, Sum: null, MemberChannelIds: null);
    }

    private static string Describe(VerifyDto dto) =>
        string.Join(" | ", dto.Sums.Select(sum =>
            $"{sum.Kind}: passed={sum.Passed} coverage={sum.CoverageComplete} " +
            $"bands=[{string.Join(", ", sum.Bands.Select(band => $"{band.Junction}:{band.RmsErrorDb?.ToString("0.00") ?? "null"}"))}]")) +
        string.Join(" | ", (dto.Refusals ?? []).Select(refusal => $" {refusal.Key}: {refusal.Code} {refusal.Message}"));

    private static int PeakOf(double[] samples)
    {
        int peak = 0;
        double best = 0.0;
        for (int i = 0; i < samples.Length; i++)
        {
            double magnitude = Math.Abs(samples[i]);
            if (magnitude > best)
            {
                best = magnitude;
                peak = i;
            }
        }

        return peak;
    }

    /// <summary>A band-limited impulse at the arrival of one channel, so a sum of several has a real junction to cross.</summary>
    private static double[] BandImpulse(double arrivalMs, double cornerHz, int sampleRate = SampleRate)
    {
        int length = BandLength;
        int peakIndex = (int)Math.Round(arrivalMs * sampleRate / 1000.0);
        var spectrum = new Complex[length];
        double low = Math.Max(20.0, cornerHz / 4.0);
        double high = Math.Min(sampleRate / 2.0 * 0.95, cornerHz * 4.0);
        for (int bin = 1; bin < length / 2; bin++)
        {
            double hz = bin * (double)sampleRate / length;
            double weight = hz < low || hz > high ? 0.0 : 1.0;
            Complex value = weight * Complex.FromPolarCoordinates(1.0, -Math.Tau * hz * peakIndex / sampleRate);
            spectrum[bin] = value;
            spectrum[length - bin] = Complex.Conjugate(value);
        }

        MathNet.Numerics.IntegralTransforms.Fourier.Inverse(
            spectrum, MathNet.Numerics.IntegralTransforms.FourierOptions.Matlab);

        var impulse = new double[length];
        for (int i = 0; i < length; i++)
        {
            impulse[i] = spectrum[i].Real;
        }

        return impulse;
    }

    /// <summary>A canned solution, so the acceptance case pays no solver search: it is the sheet's content that matters.</summary>
    private static WizardSolution CannedSolve(
        WizardInputs inputs, IReadOnlyList<CaptureDocument> documents, PresetIntent intent,
        string? presetConfigVersionId, PlannerPorts? ports)
    {
        var score = new JunctionScore(0.25, 0.8, 0.9, -2.5, -1.5, -1.0, true, -20.0, 80.0, []);
        var preset = new Preset(
            PresetKind.Driver,
            Array.AsReadOnly(new[]
            {
                new SheetRow("sub", "Sub", 0.0, 0.0, true, null, null, null, null, -3.0, DeclaredPeqBank.ConfirmedEmpty),
                new SheetRow("mb-l", "MB L", 1.38, 47.36, false, null, null,
                    new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 80), null, -1.5, DeclaredPeqBank.ConfirmedEmpty),
                new SheetRow("mb-r", "MB R", 1.38, 47.36, false, null, null,
                    new FilterSetting(CrossoverFilterFamily.Butterworth, 24, 80), null, -1.5, DeclaredPeqBank.ConfirmedEmpty),
                new SheetRow("tw-l", "TW L", 2.05, 70.36, false, null, null,
                    new FilterSetting(CrossoverFilterFamily.LinkwitzRiley, 24, 3_150), null, -2.0, DeclaredPeqBank.ConfirmedEmpty)
            }),
            [new JunctionReport("sub-midbass", "Sub ↔ midbass", score, 80.0, 3, PowerSumDb: null)],
            null);

        return new WizardSolution(
            "sol-0123456789abcdef",
            SolveStatus.Solved,
            [preset],
            [],
            [],
            null,
            [],
            [],
            "Registro de decisões.",
            PresetIntent.NewTuning,
            null,
            inputs.RoundConfigVersionId);
    }
}
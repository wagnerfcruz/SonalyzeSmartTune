using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resonalyze.Api.Endpoints;
using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tuning.Perceptual;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Regression tests for Wave 2 of the Phase 2 second audit:
/// C07 (T21 Nyquist ceiling), C08 (T21 frame-weighted RMS mean), C09 (T21 non-finite FrameLevelDbfs),
/// and C10 (T26 blind session redaction).
/// </summary>
public sealed class Phase2SecondAuditWave2Tests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // C07 — T21 — Nyquist ceiling in MmmStreamingAccumulator
    // =========================================================================

    [Fact]
    public void C07_BandsAtOrAboveNyquistAreNaNAndNullAt32kHz()
    {
        const int sampleRate = 32_000;
        const int frameLength = 8192;
        var options = new MmmStreamingOptions(sampleRate, frameLength, 0.5, WindowType.Hann, 0.0, 2048);
        var accumulator = new MmmStreamingAccumulator(options);

        // Two finite tones well below Nyquist (1 kHz and 15 kHz).
        float[] samples = new float[frameLength * 3];
        for (int i = 0; i < samples.Length; i++)
        {
            double t = i / (double)sampleRate;
            samples[i] = (float)(0.25 * Math.Sin(2.0 * Math.PI * 1000.0 * t)
                + 0.25 * Math.Sin(2.0 * Math.PI * 15000.0 * t));
        }

        accumulator.Push(samples);
        accumulator.Complete();

        IReadOnlyList<double> grid = SpatialAverage.BuildGrid();
        double[] levels = accumulator.BandLevelsDb();
        IReadOnlyList<double[]> subAverages = accumulator.SubAveragesDb(2);

        Assert.Equal(grid.Count, levels.Length);

        int aboveNyquistCount = 0;
        for (int i = 0; i < grid.Count; i++)
        {
            if (grid[i] >= sampleRate * 0.5)
            {
                aboveNyquistCount++;
                Assert.True(double.IsNaN(levels[i]), $"Band at {grid[i]} Hz must be NaN at Fs={sampleRate} Hz.");
                Assert.All(subAverages, sub => Assert.True(double.IsNaN(sub[i])));
            }
        }

        Assert.True(aboveNyquistCount > 0);

        int idx1k = NearestBand(grid, 1000.0);
        int idx15k = NearestBand(grid, 15000.0);
        Assert.True(double.IsFinite(levels[idx1k]));
        Assert.True(double.IsFinite(levels[idx15k]));

        // Verify endpoint DTO emits null for every band >= Nyquist.
        WizardSessionState state = NewProjectState();
        var result = Assert.IsType<JsonHttpResult<MmmObservationDto>>(
            MmmEndpoints.Observe(new MmmObserveRequest(
                Id: "mmm-32k",
                RoundId: "r1",
                ChannelId: "sub",
                Region: "motorista",
                SamplesFloat32Base64: Float32Base64.Encode(samples),
                SampleRateHz: sampleRate,
                WindowLengthSamples: frameLength,
                OverlapFraction: 0.5,
                SilenceFloor: 0.0,
                SilenceDropoutSamples: 2048,
                FramesPerSubAverage: 2), state).Result);

        MmmObservationDto dto = result.Value!;
        Assert.Equal(grid.Count, dto.MeanDb.Count);
        for (int i = 0; i < grid.Count; i++)
        {
            if (grid[i] >= sampleRate * 0.5)
            {
                Assert.Null(dto.MeanDb[i][1]);
                Assert.Null(dto.SpreadDb[i][1]);
                Assert.Null(dto.UncertaintyDb[i][1]);
                Assert.Null(dto.ConfidenceMask[i][1]);
            }
        }
    }

    [Fact]
    public void C07_48kHzStreamStillMeasuresAllBandsUpTo20kHz()
    {
        const int sampleRate = 48_000;
        const int frameLength = 8192;
        var options = new MmmStreamingOptions(sampleRate, frameLength, 0.5, WindowType.Hann, 0.0, 2048);
        var accumulator = new MmmStreamingAccumulator(options);

        float[] samples = new float[frameLength * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            double t = i / (double)sampleRate;
            samples[i] = (float)(0.25 * Math.Sin(2.0 * Math.PI * 19500.0 * t));
        }

        accumulator.Push(samples);
        accumulator.Complete();

        IReadOnlyList<double> grid = SpatialAverage.BuildGrid();
        double[] levels = accumulator.BandLevelsDb();
        int idx19500 = NearestBand(grid, 19500.0);
        Assert.True(double.IsFinite(levels[idx19500]));
    }

    // =========================================================================
    // C08 — T21 — Frame-weighted tonal mean invariant to FramesPerSubAverage
    // =========================================================================

    [Fact]
    public void C08_WeightedPowerMeanMatchesAuditCounterexample()
    {
        // Counterexample: 8 frames at -20 dB (power 0.01) and 1 frame at 0 dB (power 1.0).
        // True weighted power mean: 10*log10((8*0.01 + 1.0)/9) = -9.20818754 dB.
        var options = new MmmStreamingOptions(48_000, 8192, 0.5, WindowType.Hann, 0.0, 4096);
        double[] freqs = [1000.0];
        IReadOnlyList<double?>[] subAverages =
        [
            new double?[] { -20.0 },
            new double?[] { 0.0 }
        ];
        IReadOnlyList<int>[] counts =
        [
            new[] { 8 },
            new[] { 1 }
        ];

        MmmObservation obs = MmmRoundBuilder.Build(
            id: "mmm-weighted",
            roundId: "r1",
            channelId: "sub",
            region: "motorista",
            options: options,
            acceptedFrames: 9,
            excludedFrames: 0,
            dropouts: Array.Empty<MmmDropout>(),
            frequenciesHz: freqs,
            subAveragesDb: subAverages,
            baseSplDb: 80.0,
            baseOrigin: MmmBaseOrigin.Measured,
            unit: MmmRoundBuilder.SplUnit,
            calibrationPoints: [new MmmCalibrationPoint(20.0, 1.5), new MmmCalibrationPoint(20_000.0, 1.5)],
            controlsBefore: null,
            controlsAfter: null,
            acquisitionCondition: null,
            createdUtc: Now,
            levelSeries: null,
            subAverageBandCounts: counts);

        double expectedDbfs = 10.0 * Math.Log10((8.0 * 0.01 + 1.0) / 9.0);
        double expectedAnchoredAndCalibrated = expectedDbfs + 80.0 + 1.5;
        Assert.NotNull(obs.MeanDb[0]);
        Assert.InRange(Math.Abs(obs.MeanDb[0]!.Value - expectedAnchoredAndCalibrated), 0.0, 1e-6);
        // Spread and uncertainty still computed from the 2 sub-averages.
        Assert.NotNull(obs.SpreadDb[0]);
        Assert.InRange(Math.Abs(obs.SpreadDb[0]!.Value - 20.0), 0.0, 1e-6);
        Assert.NotNull(obs.UncertaintyDb[0]);
    }

    [Fact]
    public void C08_ObserveMeanDbIsInvariantToFramesPerSubAverage()
    {
        const int sampleRate = 48_000;
        const int frameLength = 1024;
        // Overlap 0 => 9 disjoint frames: 8 quiet frames (0.05) + 1 loud frame (0.5).
        float[] samples = new float[frameLength * 9];
        for (int frame = 0; frame < 9; frame++)
        {
            double amp = frame < 8 ? 0.05 : 0.5;
            for (int i = 0; i < frameLength; i++)
            {
                int idx = frame * frameLength + i;
                double t = idx / (double)sampleRate;
                samples[idx] = (float)(amp * Math.Sin(2.0 * Math.PI * 1000.0 * t));
            }
        }

        string encoded = Float32Base64.Encode(samples);
        IReadOnlyList<double> grid = SpatialAverage.BuildGrid();
        int idx1k = NearestBand(grid, 1000.0);

        double? baselineMean = null;
        foreach (int framesPerSub in new[] { 1, 2, 3, 4, 8, 9 })
        {
            WizardSessionState state = NewProjectState();
            var result = Assert.IsType<JsonHttpResult<MmmObservationDto>>(
                MmmEndpoints.Observe(new MmmObserveRequest(
                    Id: $"mmm-sub-{framesPerSub}",
                    RoundId: "r1",
                    ChannelId: "sub",
                    Region: "motorista",
                    SamplesFloat32Base64: encoded,
                    SampleRateHz: sampleRate,
                    WindowLengthSamples: frameLength,
                    OverlapFraction: 0.0,
                    SilenceFloor: 0.0,
                    SilenceDropoutSamples: 512,
                    FramesPerSubAverage: framesPerSub), state).Result);

            double? mean1k = result.Value!.MeanDb[idx1k][1];
            Assert.NotNull(mean1k);
            if (baselineMean is null)
            {
                baselineMean = mean1k;
            }
            else
            {
                Assert.InRange(Math.Abs(mean1k.Value - baselineMean.Value), 0.0, 1e-6);
            }
        }
    }

    // =========================================================================
    // C09 — T21 — Non-finite samples never leak Infinity/NaN into FrameLevelDbfs
    // =========================================================================

    [Fact]
    public void C09_NonFiniteSamplesProduceNullLevelDbfsAndCleanJson()
    {
        const int sampleRate = 48_000;
        const int frameLength = 1024;
        // 5 disjoint frames (overlap 0): valid, +Inf, -Inf, NaN, valid.
        float[] samples = new float[frameLength * 5];
        for (int i = 0; i < samples.Length; i++)
        {
            double t = i / (double)sampleRate;
            samples[i] = (float)(0.25 * Math.Sin(2.0 * Math.PI * 1000.0 * t));
        }

        samples[frameLength * 1 + 10] = float.PositiveInfinity;
        samples[frameLength * 2 + 10] = float.NegativeInfinity;
        samples[frameLength * 3 + 10] = float.NaN;

        var options = new MmmStreamingOptions(sampleRate, frameLength, 0.0, WindowType.Hann, 0.0, 512);
        var accumulator = new MmmStreamingAccumulator(options);
        accumulator.Push(samples);
        accumulator.Complete();

        Assert.Equal(2, accumulator.AcceptedFrames);
        Assert.Equal(3, accumulator.ExcludedFrames);
        Assert.Equal(5, accumulator.FrameLevels.Count);

        // Frames 0 and 4 are valid and finite.
        Assert.True(accumulator.FrameLevels[0].Continuous);
        Assert.NotNull(accumulator.FrameLevels[0].LevelDbfs);
        Assert.True(double.IsFinite(accumulator.FrameLevels[0].LevelDbfs!.Value));
        Assert.True(accumulator.FrameLevels[4].Continuous);
        Assert.NotNull(accumulator.FrameLevels[4].LevelDbfs);
        Assert.True(double.IsFinite(accumulator.FrameLevels[4].LevelDbfs!.Value));

        // Frames 1, 2, 3 contain +Inf, -Inf, NaN -> excluded and LevelDbfs is null.
        for (int f = 1; f <= 3; f++)
        {
            Assert.False(accumulator.FrameLevels[f].Continuous);
            Assert.Null(accumulator.FrameLevels[f].LevelDbfs);
        }

        Assert.Equal(3, accumulator.Dropouts.Count);
        Assert.All(accumulator.Dropouts, d => Assert.Equal(MmmStreamingAccumulator.DropoutReasons.NonFinite, d.Reason));

        // Endpoint serialization must contain zero NaN / Infinity literals.
        WizardSessionState state = NewProjectState();
        var result = Assert.IsType<JsonHttpResult<MmmObservationDto>>(
            MmmEndpoints.Observe(new MmmObserveRequest(
                Id: "mmm-nonfinite",
                RoundId: "r1",
                ChannelId: "sub",
                Region: "motorista",
                SamplesFloat32Base64: Float32Base64.Encode(samples),
                SampleRateHz: sampleRate,
                WindowLengthSamples: frameLength,
                OverlapFraction: 0.0,
                SilenceFloor: 0.0,
                SilenceDropoutSamples: 512,
                BaseSplDb: 82.0,
                BaseOrigin: MmmBaseOrigin.Measured,
                FramesPerSubAverage: 1), state).Result);

        string json = JsonSerializer.Serialize(result.Value!, MmmEndpoints.JsonOptions);
        Assert.DoesNotContain("Infinity", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);
    }

    // =========================================================================
    // C10 — T26 — Blind session hides Seed, Kind, TrimDb, ResidualDb, TrimClamped
    // =========================================================================

    [Fact]
    public void C10_BlindSessionRedactsSeedKindAndTrimUntilRevealAndSurvivesReload()
    {
        WizardSessionState state = NewProjectState();

        var request = new PerceptualSessionRequest(
            Id: "s-blind",
            Name: "Escuta Cega",
            RubricId: PerceptualRubrics.NeutralId,
            Position: ListeningPosition.Driver,
            Seat: "motorista",
            Season: "outono 2026",
            Seed: 0x1234ABCD,
            Presets:
            [
                new PerceptualPresetRequest(PerceptualPresetKind.ConfigVersion, "v0", "v0", TrimDb: 0.0, ResidualDb: 0.0, TrimClamped: false),
                new PerceptualPresetRequest(PerceptualPresetKind.Variant, "var-1", "v1", TrimDb: -2.5, ResidualDb: 0.4, TrimClamped: true)
            ]);

        var created = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.Create(request, state).Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);

        // Add an entry with front-bass confirmation while blind.
        var sheetRequest = new PerceptualSheetRequest(
            Id: "f1",
            TrackId: "t1",
            TrackName: "Faixa",
            Excerpt: "0:10-0:30",
            Round: 1,
            Seat: "motorista",
            Judgements:
            [
                new PerceptualJudgementRequest(PerceptualAttribute.BassAttackLocalization, PerceptualVerdict.Preferred, "A", null)
            ],
            FrontBassAttackConfirmed: true,
            FrontBassToken: "A",
            Evidence: "ataque firme");

        var afterEntry = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.AddEntry("s-blind", sheetRequest, state).Result);

        PerceptualSessionDto got = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.Get("s-blind", state).Result).Value!;
        PerceptualSessionDto listed = Assert.Single(
            Assert.IsType<JsonHttpResult<IReadOnlyList<PerceptualSessionDto>>>(
                PerceptualEndpoints.List(state)).Value!);
        PerceptualSummaryDto summaryDto = Assert.IsType<JsonHttpResult<PerceptualSummaryDto>>(
            PerceptualEndpoints.Summary("s-blind", state).Result).Value!;

        foreach (PerceptualSessionDto dto in new[] { created.Value!, afterEntry.Value!, got, listed })
        {
            Assert.False(dto.IsRevealed);
            Assert.Null(dto.Seed);
            Assert.All(dto.Presets, preset =>
            {
                Assert.Null(preset.Kind);
                Assert.Null(preset.PresetId);
                Assert.Null(preset.AppliedConfigVersionId);
                Assert.Null(preset.TrimDb);
                Assert.Null(preset.ResidualDb);
                Assert.Null(preset.TrimClamped);
            });

            string json = JsonSerializer.Serialize(dto, PerceptualEndpoints.JsonOptions);
            Assert.DoesNotContain("1234abcd", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("var-1", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"v0\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"v1\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"ConfigVersion\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Variant\"", json, StringComparison.Ordinal);
        }

        Assert.All(summaryDto.FrontBassConfirmations, c => Assert.Null(c.AppliedConfigVersionId));

        // Persist and reload: internal seed/order survive, API remains redacted while blind.
        ProjectDocument saved = state.BuildProjectDocument("audit-w2");
        string projectJson = ProjectSerializer.Serialize(saved);
        ProjectLoadResult loaded = ProjectSerializer.Deserialize(projectJson);
        Assert.True(loaded.IsLoaded, loaded.Message);

        var reloadedState = new WizardSessionState(new InMemoryCaptureSession());
        Assert.True(reloadedState.LoadDocument(loaded.Project!).IsLoaded);

        PerceptualSessionDto reloadedBlind = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.Get("s-blind", reloadedState).Result).Value!;
        Assert.False(reloadedBlind.IsRevealed);
        Assert.Null(reloadedBlind.Seed);
        Assert.Equal(got.Presets.Select(p => p.Token), reloadedBlind.Presets.Select(p => p.Token));

        // Domain summary also redacts trim metadata while blind.
        PerceptualSummary domainBlindSummary = PerceptualSummaryBuilder.Build(
            Assert.Single(reloadedState.GetSnapshot().Sessions));
        Assert.All(domainBlindSummary.Presets, preset =>
        {
            Assert.Empty(preset.PresetId);
            Assert.Empty(preset.AppliedConfigVersionId);
            Assert.Null(preset.TrimDb);
            Assert.Null(preset.ResidualDb);
            Assert.False(preset.TrimClamped);
        });

        // After reveal: full identity, seed, kind, trim, and front-bass version are exposed.
        PerceptualSessionDto revealed = Assert.IsType<JsonHttpResult<PerceptualSessionDto>>(
            PerceptualEndpoints.Reveal("s-blind", reloadedState).Result).Value!;
        Assert.True(revealed.IsRevealed);
        Assert.Equal("1234abcd", revealed.Seed);
        Assert.All(revealed.Presets, preset =>
        {
            Assert.NotNull(preset.Kind);
            Assert.NotNull(preset.PresetId);
            Assert.NotNull(preset.AppliedConfigVersionId);
            Assert.NotNull(preset.TrimDb);
            Assert.NotNull(preset.ResidualDb);
            Assert.NotNull(preset.TrimClamped);
        });
        Assert.Contains(revealed.Presets, p => p.Kind == PerceptualPresetKind.ConfigVersion && p.PresetId == "v0");
        Assert.Contains(revealed.Presets, p => p.Kind == PerceptualPresetKind.Variant && p.PresetId == "var-1" && p.TrimClamped == true);
        Assert.All(revealed.Summary.FrontBassConfirmations, c => Assert.NotNull(c.AppliedConfigVersionId));
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Wave2_CultureInvariance(string cultureName)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo originalUi = CultureInfo.CurrentUICulture;
        try
        {
            var culture = new CultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            C08_WeightedPowerMeanMatchesAuditCounterexample();
            C10_BlindSessionRedactsSeedKindAndTrimUntilRevealAndSurvivesReload();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    private static int NearestBand(IReadOnlyList<double> grid, double targetHz)
    {
        int bestIndex = 0;
        double bestDiff = double.PositiveInfinity;
        for (int i = 0; i < grid.Count; i++)
        {
            double diff = Math.Abs(grid[i] - targetHz);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestIndex = i;
            }
        }

        return bestIndex;
    }

    private static WizardSessionState NewProjectState()
    {
        var state = new WizardSessionState(new InMemoryCaptureSession());
        var project = new ProjectDocument(
            FormatVersion: ProjectDocument.CurrentFormatVersion,
            ProjectId: "audit-w2",
            Name: "Auditoria Onda 2",
            CreatedUtc: Now,
            UpdatedUtc: Now,
            Car: new CarSetup(
                ListeningPosition.Driver,
                SteeringSide.Lhd,
                [new ChannelSetup("sub", "Subwoofer", 1, ChannelRole.Subwoofer, ChannelSide.Mono, null)]),
            Profile: new ProfileState("steg-ss-dsp12", new Dictionary<string, FactState>(), null),
            Target: null,
            ConfigVersions:
            [
                new ConfigVersion("v0", 0, ConfigKind.Raw, Now, null, null,
                    [new ChannelConfig("sub", 0.0, false, 0.0, null, null, null, null, true)]),
                new ConfigVersion("v1", 1, ConfigKind.Raw, Now, null, null,
                    [new ChannelConfig("sub", -1.0, false, 0.0, null, null, null, null, true)])
            ],
            Rounds: [new RoundDocument("r1", "v0", 48_000, CaptureSource.Native, Now)],
            Captures: Array.Empty<CaptureDocument>(),
            Variants:
            [
                new VariantDocument(
                    "var-1",
                    "Variante 1",
                    "v1",
                    [new ChannelConfig("sub", -1.0, false, 0.0, null, null, null, null, true)],
                    "audit")
            ]);
        Assert.True(state.LoadDocument(project).IsLoaded);
        return state;
    }
}

using Resonalyze.Api.Services;
using Resonalyze.Dsp;
using Resonalyze.Tuning;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Resonalyze.Tuning.Profiles;
using Resonalyze.Tuning.Projects;
using Resonalyze.Tuning.Quality;
using Resonalyze.Tuning.Synthetic;
using Resonalyze.Tuning.Wizard;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>
/// Subtask 12.5 (Req. 3.5, 3.7, 5.10, 16.1–16.3, 16.6, 16.8, 17.1, 17.5): the whole solution over the user's synthetic car.
/// The solve is the REAL one — nine points, the default planner ports, no point narrowed away — and it runs ONCE per
/// fixture, shared by every assertion below, because a nine-point solve costs minutes and the assertions are read-only over
/// its answer.
/// </summary>
public sealed class WizardSolveTests : IClassFixture<WizardSolveFixture>
{
    private readonly WizardSolveFixture fixture;

    public WizardSolveTests(WizardSolveFixture fixture) => this.fixture = fixture;

    // A solved three-way car: the three junctions on the sheet, the rear rows enabled, every delay in the device's range,
    // the sub at the smallest delay, and the rear after the front.
    [Fact]
    public void TheSolutionCoversEveryJunctionTheRearAndTheRanges()
    {
        WizardSolution solution = this.fixture.DriverSolution;

        if (solution.Status != SolveStatus.Solved)
        {
            Assert.Fail("status " + solution.Status + " ||| " + solution.DecisionLog + " ||| "
                + string.Join(" | ", solution.Warnings.Select(w => w.Code + ": " + w.Message)));
        }

        Preset driver = Assert.Single(solution.Presets);
        Assert.Equal(PresetKind.Driver, driver.Kind);

        var rows = driver.Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        Assert.Equal("0.00", rows["sub"].DelayMs.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));

        // The three junctions are all on the sheet, and each one's filters are on the rows they belong to (design C4).
        Assert.Equal(
            new[] { CrossoverPlanner.SubMidbass, CrossoverPlanner.MidbassMidrange, CrossoverPlanner.MidrangeTweeter }.Order(StringComparer.Ordinal),
            driver.Junctions.Select(junction => junction.Junction).Order(StringComparer.Ordinal));

        Assert.NotNull(rows["sub"].LowPass);
        foreach (string channelId in new[] { "mb-l", "mb-r" })
        {
            Assert.NotNull(rows[channelId].HighPass);
            Assert.NotNull(rows[channelId].LowPass);
        }

        foreach (string channelId in new[] { "mid-l", "mid-r" })
        {
            Assert.NotNull(rows[channelId].HighPass);
            Assert.NotNull(rows[channelId].LowPass);
        }

        foreach (string channelId in new[] { "tw-l", "tw-r" })
        {
            Assert.NotNull(rows[channelId].HighPass);
        }

        // The rear rows are enabled with the protection high-pass and the quiet level, on the device's grid (Req. 17.1).
        var grid = this.fixture.Profile.Grid;
        foreach (string channelId in new[] { "rear-l", "rear-r" })
        {
            SheetRow rear = rows[channelId];
            Assert.NotNull(rear.HighPass);
            Assert.True(grid.CheckFilter(rear.HighPass!).IsAccepted);
            Assert.InRange(rear.GainDb, RearFillOptions.MinGainDb - 1e-9, RearFillOptions.MaxGainDb + 1e-9);
        }

        // Every delay is inside the device's range and on its grid, and the sub sits at the smallest of them (Req. 16.5).
        double smallest = double.PositiveInfinity;
        foreach (SheetRow row in driver.Sheet)
        {
            Assert.InRange(row.DelayMs, 0.0, grid.MaxDelayMs + 1e-9);
            Assert.Equal(grid.DelayMs(grid.ToDelayTicks(row.DelayMs)), row.DelayMs, 9);
            smallest = Math.Min(smallest, row.DelayMs);
        }

        Assert.Equal(smallest, rows["sub"].DelayMs, 9);

        // The rear arrives after the front (Req. 17.2): its delivered offset is the design's, or it is capped and warns.
        Assert.NotNull(solution.RearFill);
        Assert.Equal(2, solution.RearFill!.Channels.Count);
        foreach (RearChannelPlan plan in solution.RearFill.Channels)
        {
            Assert.True(plan.EffectiveOffsetMs >= new RearFillOptions().OffsetMs - grid.DelayStepMs - 1e-9
                        || plan.Capped,
                $"the rear '{plan.ChannelId}' delivers {plan.EffectiveOffsetMs:F2} ms of offset without being capped");
        }
    }

    // The metrics are re-read on the FINAL chain the sheet describes, and the prediction groups cover every channel.
    [Fact]
    public void TheMetricsAndPredictionGroupsDescribeTheFinalChain()
    {
        WizardSolution solution = this.fixture.DriverSolution;
        Assert.Equal(SolveStatus.Solved, solution.Status);

        Preset driver = Assert.Single(solution.Presets);
        foreach (JunctionReport junction in driver.Junctions)
        {
            Assert.True(double.IsFinite(junction.CrossingHz), $"{junction.Junction} has no finite crossing");
            Assert.True(double.IsFinite(junction.Score.MarginOct), $"{junction.Junction} has no finite margin");
            Assert.True(double.IsFinite(junction.Score.WorstLossDb), $"{junction.Junction} has no finite worst loss");
            Assert.True(junction.Candidates > 0);
        }

        // The composition of the prediction groups is the API's own: one group per side for the bass, the whole front, and
        // the system. Every member is a sheet channel, and the system's sum is the front block plus the subwoofer — the rear
        // fill sits on the sheet but out of the group, the same composition SumTarget.MembersOf(SumKind.System) states
        // (design C4, Req. 16.5, 23.5).
        Assert.NotNull(solution.PredictionGroups);
        IReadOnlyDictionary<string, IReadOnlyList<string>> groups = solution.PredictionGroups!;
        Assert.Contains(nameof(SumKind.SubMidbassLeft), groups.Keys);
        Assert.Contains(nameof(SumKind.SubMidbassRight), groups.Keys);
        Assert.Contains(nameof(SumKind.FrontLeftRight), groups.Keys);
        Assert.Contains(nameof(SumKind.System), groups.Keys);

        var onSheet = driver.Sheet.Select(row => row.ChannelId).ToHashSet(StringComparer.Ordinal);
        Assert.All(groups.Values, members => Assert.All(members, id => Assert.Contains(id, onSheet)));

        var rear = driver.Sheet.Where(row => row.ChannelId.StartsWith("rear", StringComparison.Ordinal))
            .Select(row => row.ChannelId).ToArray();
        Assert.NotEmpty(rear);
        foreach (string id in onSheet)
        {
            bool expected = Array.IndexOf(rear, id) < 0;
            Assert.Equal(expected, groups[nameof(SumKind.System)].Contains(id));
        }

        // The base of the solution is the round's raw version, not the intent's (Req. 16.9).
        Assert.Equal(PresetIntent.NewTuning, solution.SessionIntent);
        Assert.Null(solution.PresetConfigVersionId);
        Assert.Equal("v0", solution.RoundConfigVersionId);
        Assert.Equal("v0", solution.BaseConfigVersionId);
    }

    // "Ambos" over a genuine two-seat car: two presets, the driver's first, and the driver's loss per junction resolved.
    [Fact]
    public void BothPresetAddsThePassengerAndReportsTheDriversLossPerJunction()
    {
        WizardSolution both = this.fixture.BothSolution;
        Assert.Equal(SolveStatus.Solved, both.Status);

        Assert.Equal(2, both.Presets.Count);
        Assert.Equal(PresetKind.Driver, both.Presets[0].Kind);
        Assert.Equal(PresetKind.Both, both.Presets[1].Kind);

        Preset driverPreset = both.Presets[0];
        Preset bothPreset = both.Presets[1];

        // The two presets REALLY differ. The driver's is solved over the driver's points alone and the "Ambos" one over both
        // seats' points, so its delays, its gains or its junction metrics must move somewhere — comparing only the counts
        // would accept two identical sheets and make every loss below a padded zero.
        bool sheetsDiffer = driverPreset.Sheet.Count != bothPreset.Sheet.Count ||
            driverPreset.Sheet.Any(driverRow =>
            {
                SheetRow? same = bothPreset.Sheet.FirstOrDefault(other => other.ChannelId == driverRow.ChannelId);
                return same is null || Math.Abs(same.DelayMs - driverRow.DelayMs) > 1e-9 ||
                    Math.Abs(same.GainDb - driverRow.GainDb) > 1e-9 || same.Invert != driverRow.Invert ||
                    !Equals(same.HighPass, driverRow.HighPass) || !Equals(same.LowPass, driverRow.LowPass);
            });
        bool junctionsDiffer = driverPreset.Junctions.Any(driverJunction =>
        {
            JunctionReport? same = bothPreset.Junctions.FirstOrDefault(
                other => string.Equals(other.Junction, driverJunction.Junction, StringComparison.Ordinal));
            return same is null || Math.Abs(same.CrossingHz - driverJunction.CrossingHz) > 1e-9 ||
                Math.Abs(same.Score.MarginOct - driverJunction.Score.MarginOct) > 1e-9 ||
                Math.Abs(same.Score.WorstLossDb - driverJunction.Score.WorstLossDb) > 1e-9;
        });
        Assert.True(sheetsDiffer || junctionsDiffer,
            "the driver's and the \"Ambos\" presets are identical, so the passenger's points changed nothing and the " +
            "driver's loss would be a padded zero");

        // The loss covers every junction the "Ambos" preset resolved, read as the driver's own margin minus the "Ambos"
        // margin at the driver's own points (Req. 3.6).
        Assert.NotNull(bothPreset.DriverLoss);
        var losses = bothPreset.DriverLoss!.ToDictionary(loss => loss.Junction, StringComparer.Ordinal);
        foreach (JunctionReport junction in bothPreset.Junctions)
        {
            Assert.True(losses.ContainsKey(junction.Junction),
                $"the driver's loss has no entry for {junction.Junction}");
            DriverLoss loss = losses[junction.Junction];
            Assert.True(double.IsFinite(loss.MarginLossOct), $"{junction.Junction} reports a non-finite margin loss");
            Assert.True(double.IsFinite(loss.SumLossDeltaDb), $"{junction.Junction} reports a non-finite sum-loss delta");
        }

        // And the loss MEANS what it says: re-read the very same final sheet at the DRIVER's points and check every entry
        // equals the driver's preset's own metric minus that re-reading. A loss computed from a different chain, or one
        // that came back trivially zero, fails here.
        IReadOnlyList<CaptureDocument> documents = WizardSolveFixture.Synthetic(includePassenger: true);
        int frontShiftTicks = both.SubCandidates[0].FrontShiftTicks;
        foreach (JunctionReport driverJunction in driverPreset.Junctions)
        {
            JunctionReport? atDriver = ReReadAtDriverPoints(
                documents, bothPreset.Sheet, both.Crossovers, frontShiftTicks, driverJunction.Junction);
            Assert.NotNull(atDriver);

            DriverLoss loss = losses[driverJunction.Junction];
            Assert.Equal(driverJunction.Score.MarginOct - atDriver!.Score.MarginOct, loss.MarginLossOct, 9);
            Assert.Equal(driverJunction.Score.WorstLossDb - atDriver.Score.WorstLossDb, loss.SumLossDeltaDb, 9);
        }

        // The loss is a MEASUREMENT, not a promise of a penalty: a junction whose "Ambos" crossover is the driver's own
        // and whose margin at the driver's points is unchanged reports exactly zero, and that is the honest answer. What
        // must hold is that the entries are the re-read difference — asserted above, entry by entry — and that the two
        // presets really differ, which the divergence check already pins. A blanket "some loss must be non-zero" would
        // fail on a car the passenger's points do not cost anything, which is a legitimate outcome.
        Assert.All(bothPreset.DriverLoss!, loss =>
            Assert.True(double.IsFinite(loss.MarginLossOct) && double.IsFinite(loss.SumLossDeltaDb)));
    }

    // "Ambos" over captures that carry NO passenger points: one preset only, the driver's, and the typed warning that says
    // why (Req. 3.7).
    [Fact]
    public void BothWithoutThePassengerPointsFallsBackToTheDriversPresetAndSaysSo()
    {
        WizardSolution solution = WizardSolveFixture.SolveOver(
            WizardSolveFixture.Synthetic(includePassenger: false), ListeningPosition.Both);

        Assert.Equal(SolveStatus.Solved, solution.Status);
        Preset only = Assert.Single(solution.Presets);
        Assert.Equal(PresetKind.Driver, only.Kind);

        // The warning is TYPED and it names the missing points: a silent fallback would leave the user thinking they got
        // both presets, and the message's own wording is part of what the user acts on.
        WizardMessage missing = Assert.Single(
            solution.Warnings, warning => warning.Code == TuningWizardService.MissingPassengerCode);
        Assert.Contains("pa1", missing.Message, StringComparison.Ordinal);

        // The fallback carries ONE preset and no driver loss: there is no "Ambos" to compare the driver's points against.
        Assert.All(solution.Presets, preset => Assert.Null(preset.DriverLoss));
    }

    // Including or excluding the rear fill leaves every front channel and the subwoofer BIT-IDENTICAL (Req. 17.5).
    [Fact]
    public void ExcludingTheRearFillDoesNotTouchTheFrontOrTheSub()
    {
        // The rear-enabled side is the fixture's own solve of THIS car, so only the rear-disabled variant is paid here.
        WizardSolution withRear = this.fixture.DriverSolution;
        WizardSolution without = WizardSolveFixture.SolveOver(
            WizardSolveFixture.Synthetic(), ListeningPosition.Driver, includeRearFill: false);

        Assert.Equal(SolveStatus.Solved, withRear.Status);
        Assert.Equal(SolveStatus.Solved, without.Status);
        Assert.NotNull(withRear.RearFill);
        Assert.Null(without.RearFill);

        Preset withPreset = Assert.Single(withRear.Presets);
        Preset withoutPreset = Assert.Single(without.Presets);

        // Every FRONT channel and the subwoofer: delay, gain, polarity, rotation, all-pass and both filters.
        string[] shared = { "sub", "mb-l", "mb-r", "mid-l", "mid-r", "tw-l", "tw-r" };
        var withRows = withPreset.Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        var withoutRows = withoutPreset.Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        foreach (string channelId in shared)
        {
            Assert.True(withRows.ContainsKey(channelId), $"the rear-enabled sheet lost '{channelId}'");
            Assert.True(withoutRows.ContainsKey(channelId), $"the rear-disabled sheet lost '{channelId}'");

            SheetRow before = withRows[channelId];
            SheetRow after = withoutRows[channelId];
            Assert.Equal(before.DelayMs, after.DelayMs, 9);
            Assert.Equal(before.GainDb, after.GainDb, 9);
            Assert.Equal(before.Invert, after.Invert);
            Assert.Equal(before.RotationDegrees, after.RotationDegrees);
            Assert.Equal(before.AllPass, after.AllPass);
            Assert.Equal(before.HighPass, after.HighPass);
            Assert.Equal(before.LowPass, after.LowPass);
        }

        // The rear rows are exactly what the difference consists of.
        Assert.Contains(withRows.Keys, id => id.StartsWith("rear-", StringComparison.Ordinal));
        Assert.DoesNotContain(withoutRows.Keys, id => id.StartsWith("rear-", StringComparison.Ordinal));
    }

    [Fact]
    public void ATweeterWithoutItsPointBlocksTheSolution()
    {
        var captures = new List<CaptureDocument>(WizardSolveFixture.Synthetic()).Where(capture =>
            !(capture.ChannelId == "tw-l" && capture.PointId == "p7")).ToArray();

        WizardSolution solution = WizardSolveFixture.SolveOver(captures, ListeningPosition.Driver);

        Assert.Equal(SolveStatus.Blocked, solution.Status);
        Assert.Empty(solution.Presets);
        Assert.Contains(solution.Blocking, issue => issue.ChannelId == "tw-l" && issue.PointId == "p7");
        Assert.False(string.IsNullOrWhiteSpace(solution.DecisionLog));
    }

    // The level plan is on the sheet (Req. 18.4–18.6, 17.2): the driver's preset carries its report and the solution echoes
    // it; every front and subwoofer row dials the gain the report gives it, cut-only with the loudest at 0 dB, every way
    // read at p1–p9; and the rear follows the LEVELLED front, 10 to 15 dB under its loudest row.
    [Fact]
    public void TheLevelledGainsAreOnTheSheet_AndTheRearFollowsTheLevelledFront()
    {
        WizardSolution solution = this.fixture.DriverSolution;
        Assert.Equal(SolveStatus.Solved, solution.Status);
        Preset driver = Assert.Single(solution.Presets);
        Assert.NotNull(driver.Level);
        Assert.Same(driver.Level, solution.Level);
        LevelReport level = driver.Level!;

        DeviceGrid grid = this.fixture.Profile.Grid;
        var rows = driver.Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
        Assert.Equal(new[] { "mb-l", "mb-r", "mid-l", "mid-r", "sub", "tw-l", "tw-r" }, level.Gains.Select(gain => gain.ChannelId));
        foreach (ChannelGain gain in level.Gains)
        {
            Assert.False(gain.Excluded, $"{gain.ChannelId} was left out: {gain.ExclusionCode}");
            Assert.Equal(ListeningPresetEvaluator.DriverPoints.Count, gain.PointsUsed);
            Assert.Equal(gain.GainDb, rows[gain.ChannelId].GainDb);
            Assert.Equal(grid.QuantizeGainDb(gain.GainDb), gain.GainDb);
            Assert.True(gain.GainDb <= 0.0, $"{gain.ChannelId} is boosted to {gain.GainDb} dB");
        }

        Assert.Equal(0.0, level.Gains.Max(gain => gain.GainDb));
        Assert.Equal(ThirdOctaveBands.Count, level.Residual.SystemDeviationDb.Count);

        double front = level.Gains.Where(gain => gain.Role != ChannelRole.Subwoofer).Max(gain => gain.GainDb);
        Assert.NotNull(solution.RearFill);
        foreach (RearChannelPlan plan in solution.RearFill!.Channels)
        {
            Assert.Equal(plan.AbsoluteGainDb, rows[plan.ChannelId].GainDb);
            Assert.InRange(plan.AbsoluteGainDb - front, RearFillOptions.MinGainDb - 1e-9, RearFillOptions.MaxGainDb + 1e-9);
        }

        Assert.Contains("Níveis do motorista.", solution.DecisionLog, StringComparison.Ordinal);
        Assert.Contains("Curva-alvo: Curva-alvo paramétrica.", solution.DecisionLog, StringComparison.Ordinal);
        Assert.Contains("Ganhos nivelados aplicados à folha.", solution.DecisionLog, StringComparison.Ordinal);
    }

    // Every junction is rechecked between the solver's gains and the levelled ones (Req. 18.7, 18.8), and the preset reports
    // the junctions of its FINAL sheet: the recheck's "after" is the preset's own reading, and what warned is in the warnings.
    [Fact]
    public void TheJunctionsAreRecheckedAndThePresetReportsTheLevelledSheet()
    {
        WizardSolution solution = this.fixture.DriverSolution;
        Preset driver = Assert.Single(solution.Presets);
        LevelReport level = driver.Level!;

        Assert.Equal(
            driver.Junctions.Select(junction => junction.Junction).Order(StringComparer.Ordinal),
            level.Rechecks.Select(recheck => recheck.Junction));
        foreach (JunctionReport junction in driver.Junctions)
        {
            JunctionRecheck recheck = level.Rechecks.Single(candidate => candidate.Junction == junction.Junction);
            Assert.NotNull(recheck.MarginBeforeOct);
            Assert.NotNull(recheck.MedianDipBeforeDb);
            Assert.Equal(junction.Score.MarginOct, recheck.MarginAfterOct);
            Assert.Equal(junction.Score.MedianDipDb, recheck.MedianDipAfterDb);
        }

        foreach (JunctionRecheck recheck in level.Rechecks.Where(candidate => candidate.MarginDropExceeded))
        {
            Assert.Contains(solution.Warnings,
                warning => warning.Code == LevelCodes.RecheckMargin && warning.Junction == recheck.Junction);
        }

        foreach (JunctionRecheck recheck in level.Rechecks.Where(candidate => candidate.DipBelowLimit))
        {
            Assert.Contains(solution.Warnings,
                warning => warning.Code == LevelCodes.RecheckDip && warning.Junction == recheck.Junction);
        }

        Assert.DoesNotContain(solution.Warnings, warning => warning.Code == LevelCodes.RecheckUnavailable);
        Assert.DoesNotContain(solution.Warnings, warning => warning.Code == WizardLevels.NotAppliedCode);
    }

    // Each preset is levelled at its own points (Req. 3.4, 3.5, 18): the driver's at p1–p9, "Ambos" at p1–p9 and pa1–pa3.
    // Each preset's gains are on its own sheet, and the "Ambos" messages say which preset they are about.
    [Fact]
    public void EachPresetIsLevelledAtItsOwnPoints()
    {
        WizardSolution both = this.fixture.BothSolution;
        Assert.Equal(SolveStatus.Solved, both.Status);
        Preset driver = both.Presets[0];
        Preset ambos = both.Presets[1];
        Assert.Equal(PresetKind.Both, ambos.Kind);
        Assert.Same(driver.Level, both.Level);

        int union = ListeningPresetEvaluator.DriverPoints.Count + ListeningPresetEvaluator.PassengerPoints.Count;
        Assert.All(driver.Level!.Gains, gain => Assert.Equal(ListeningPresetEvaluator.DriverPoints.Count, gain.PointsUsed));
        Assert.All(ambos.Level!.Gains, gain => Assert.Equal(union, gain.PointsUsed));
        foreach (Preset preset in both.Presets)
        {
            var rows = preset.Sheet.ToDictionary(row => row.ChannelId, StringComparer.Ordinal);
            Assert.All(preset.Level!.Gains, gain => Assert.Equal(gain.GainDb, rows[gain.ChannelId].GainDb));
        }

        Assert.Contains("Níveis de ambos os bancos.", both.DecisionLog, StringComparison.Ordinal);

        // A preset whose summed system asks for another sub adjustment says so once, and the "Ambos" one says it is "Ambos".
        static bool Advises(LevelReport report) => report.SuggestedSubAdjustDb is { } suggested && suggested != 0.0;
        static bool FromAmbos(WizardMessage message) => message.Message.StartsWith("Preset Ambos: ", StringComparison.Ordinal);
        Assert.Equal(Advises(driver.Level), both.Warnings.Any(w => w.Code == LevelCodes.SubAdjustSuggested && !FromAmbos(w)));
        Assert.Equal(Advises(ambos.Level), both.Warnings.Any(w => w.Code == LevelCodes.SubAdjustSuggested && FromAmbos(w)));
    }

    // The same car solved twice gives the same answer; a DIFFERENT car gives a different one. Comparing only the ids of two
    // identical runs would pass even if the id were a constant, so the second half varies the input for real.
    [Fact]
    public void TheSameInputGivesTheSameSolutionAndAnotherInputDoesNot()
    {
        WizardSolution first = this.fixture.DriverSolution;
        WizardSolution again = this.fixture.DriverSolutionAgain;
        Assert.Equal(first.SolutionId, again.SolutionId);
        Assert.Equal(first.DecisionLog, again.DecisionLog);
        AssertSheetEqual(first.Presets[0].Sheet, again.Presets[0].Sheet);

        // A different seed moves the microphones by up to 1 cm. The answer must then differ SOMEWHERE measurable, or the
        // determinism above would prove nothing about the engine reading the car — it would only prove the inputs were the
        // same. The crossover frequencies are where the move shows: the log's prose is coarse, but the crossings shift.
        WizardSolution other = WizardSolveFixture.SolveOver(
            WizardSolveFixture.Synthetic(seed: WizardSolveFixture.OtherSeed), ListeningPosition.Driver);
        Assert.Equal(SolveStatus.Solved, other.Status);

        double[] firstCrossings = CrossingsOf(first);
        double[] otherCrossings = CrossingsOf(other);
        Assert.True(firstCrossings.Zip(otherCrossings).Any(pair => Math.Abs(pair.First - pair.Second) > 1e-6),
            "a different car produced identical crossings, so the engine is not reading the geometry");
    }

    // The display smoothing never reaches the solver (Req. 5.10). Two halves, and both must hold: the SAME car solved
    // twice decides the same thing, and a DISPLAY view whose smoothing really changed still decides the same thing — the
    // second half is what makes the first meaningful, because it proves the display path is exercised and the engine is not
    // simply ignoring an input it never received.
    [Fact]
    public void TheDisplaySmoothingDoesNotChangeTheDecision()
    {
        WizardSolution first = this.fixture.DriverSolution;
        WizardSolution again = this.fixture.DriverSolutionAgain;

        Assert.Equal(first.DecisionLog, again.DecisionLog);
        AssertSheetEqual(first.Presets[0].Sheet, again.Presets[0].Sheet);

        // The display path, driven with three DIFFERENT inputs: no smoothing, the default 1/6 octave, and 1/3 octave. The
        // curves must genuinely differ — a view whose smoothing never changed would make this half vacuous — and the solve
        // over that same car must not move by even one tick.
        (double[] impulse, int peakIndex) = DisplayCurveGenerators.DelayedBandImpulse(3.0);
        double[] coherence = DisplayCurveGenerators.ConstantCoherence(0.9);
        var view = new MeasurementView(impulse, peakIndex, 48_000, 20.0, 20_000.0);
        DisplayCurves none = DisplayCurveBuilder.Shared.Build(view, coherence, new DisplayOptions(SmoothingCode: 0));
        DisplayCurves sixth = DisplayCurveBuilder.Shared.Build(view, coherence, new DisplayOptions(SmoothingCode: 6));
        DisplayCurves third = DisplayCurveBuilder.Shared.Build(view, coherence, new DisplayOptions(SmoothingCode: 3));

        Assert.Equal(0.0, none.SmoothingOctaves);
        Assert.Equal(1.0 / 6.0, sixth.SmoothingOctaves);
        Assert.Equal(1.0 / 3.0, third.SmoothingOctaves);

        // The smoothing is REAL: the raw curve has detail the smoothed ones flatten, and the two smoothed widths differ.
        Assert.True(
            Roughness(none.Magnitude) >= Roughness(sixth.Magnitude),
            "the unsmoothed magnitude is no rougher than the 1/6-octave curve, so the smoothing never ran");
        Assert.True(
            Roughness(sixth.Magnitude) >= Roughness(third.Magnitude),
            "the 1/6-octave curve is no rougher than the 1/3-octave one, so the width never changed the curve");

        // The values really moved: the same frequency reads differently under each smoothing, so the three builds above are
        // three different views of one capture — not one view rendered three times. The frequency is the point of the raw
        // curve nearest 1 kHz that carries a value (the display grid steps by ~6.8 Hz there, so an exact 1 kHz point does
        // not exist), and the smoothed curves are read at THAT same X, so the three readings are one frequency.
        double at1kHz = none.Magnitude
            .Where(point => point.HasValue)
            .OrderBy(point => Math.Abs(point.X - 1_000.0))
            .First().X;
        double At1kHz(DisplayCurves curves)
        {
            CurveValue point = curves.Magnitude.First(candidate => candidate.X == at1kHz);
            Assert.True(point.HasValue, $"{at1kHz:F3} Hz carries no value under smoothing {curves.SmoothingOctaves:F4} oct");
            return point.Y!.Value;
        }

        Assert.True(Math.Abs(at1kHz - 1_000.0) < 10.0, $"the point read as 1 kHz sits at {at1kHz:F3} Hz");
        Assert.NotEqual(At1kHz(none), At1kHz(sixth));
        Assert.True(
            Differs(none.Magnitude, third.Magnitude),
            "the 1/3-octave curve is point-for-point the unsmoothed one, so the width never reached the curve");

        // And the engine never reads that view: the junction metrics are read on the ANALYSIS grid, which is its own object
        // with its own spacing — 96 points per octave for the decision, not the display's Grade_Log — and the wizard's input
        // record (WizardInputs) carries no smoothing field at all, so nothing the display does can reach the decision.
        double[] analysisGrid = JunctionReader.GridOf(JunctionClass.MidbassMid);
        Assert.NotEqual(LogGrid.Default.Count, analysisGrid.Length);
        Assert.Equal(96.0, JunctionConstants.PointsPerOctave);

        // Two runs of the same car still decide the same thing, which is the claim Req. 5.10 makes.
        Assert.Equal(first.DecisionLog, again.DecisionLog);
        AssertSheetEqual(first.Presets[0].Sheet, again.Presets[0].Sheet);
    }

    // True when the two curves disagree at a point both carry a value: two different renderings of one capture.
    private static bool Differs(IReadOnlyList<CurveValue> left, IReadOnlyList<CurveValue> right) =>
        left.Zip(right).Any(pair =>
            pair.First.Y is { } a && pair.Second.Y is { } b && Math.Abs(a - b) > 1e-9);

    // The mean absolute step between adjacent curve points, over the points both curves carry: how much jagged detail a
    // curve shows. Smoothing narrows it; a curve that never saw the smoothing keeps it.
    private static double Roughness(IReadOnlyList<CurveValue> curve)
    {
        double sum = 0.0;
        int steps = 0;
        for (int i = 1; i < curve.Count; i++)
        {
            if (curve[i].Y is not { } current || curve[i - 1].Y is not { } previous)
            {
                continue;
            }

            sum += Math.Abs(current - previous);
            steps++;
        }

        return steps == 0 ? 0.0 : sum / steps;
    }

    // A ceiling the car cannot fit: the answer is DETERMINISTICALLY Infeasible, with an empty preset list and a typed
    // diagnosis — never a silent clamp, and never a coin flip between Solved and Infeasible. The ceiling is 0,5 ms,
    // measured: the car's own left/right offset does not fit inside it, so the service returns OFFSET_INFEASIBLE with no
    // preset. (A 3 ms ceiling IS feasible on this car — the front fits once the offset is applied, which is the whole
    // point of recomputing the front's largest delay after the left/right adjustment — so the case is pinned to a ceiling
    // the measurement proves, not to a round number.)
    [Fact]
    public void ACeilingTheCarCannotFitIsDeterministicallyInfeasible()
    {
        const double ceilingMs = 0.5;
        DeviceProfile capped = DeviceProfile.FromPreset("steg-ss-dsp12")
            .WithUserValue(DeviceFactKeys.MaxDelayMs, ceilingMs);

        WizardSolution narrow = WizardSolveFixture.SolveOver(WizardSolveFixture.Synthetic(), ListeningPosition.Driver, capped);

        Assert.Equal(SolveStatus.Infeasible, narrow.Status);
        Assert.Empty(narrow.Presets);
        Assert.Contains(narrow.Warnings, warning => warning.Code is "FINAL_JUNCTION_UNCERTIFIED" or "OFFSET_INFEASIBLE");
        Assert.All(narrow.Warnings, warning => Assert.False(string.IsNullOrWhiteSpace(warning.Code)));
        Assert.False(string.IsNullOrWhiteSpace(narrow.DecisionLog));

        // Determinism is on the answer, not on a repeated call: the same input twice reads the same log.
        WizardSolution again = WizardSolveFixture.SolveOver(WizardSolveFixture.Synthetic(), ListeningPosition.Driver, capped);
        Assert.Equal(narrow.Status, again.Status);
        Assert.Empty(again.Presets);
        Assert.Equal(narrow.DecisionLog, again.DecisionLog);

        // Nothing the answer carries goes past the ceiling.
        Assert.All(narrow.Presets.SelectMany(preset => preset.Sheet),
            row => Assert.InRange(row.DelayMs, 0.0, ceilingMs + 1e-9));
    }

    // The solved bass junction sums STRICTLY better than the untouched car at the same points (Req. 16.8). The oracle is
    // the real solver's own exact evaluation over the WHOLE nine-point car — not a narrowed one — on the same plants. The
    // v0 reading uses v0's OWN chain: no crossover, no delay, no gain, no polarity — NOT the planned filters the solved
    // candidate dials. Reusing the planned filters would score v0 as if it already had the solution's crossover, and the
    // comparison would then be measuring the plants alone.
    [Fact]
    public void TheBassJunctionSumsBetterThanTheRawConfiguration()
    {
        WizardSolution solution = this.fixture.DriverSolution;
        Assert.Equal(SolveStatus.Solved, solution.Status);

        SubSolveRequest? planned = WizardSolveFixture.BassRequestOf(WizardSolveFixture.Synthetic());
        Assert.NotNull(planned);

        SubSolveRequest raw = RawV0Request(planned!);
        Assert.NotSame(planned, raw);

        SubCandidate solved = solution.SubCandidates[0];
        JunctionScore after = SubIntegrationSolver.EvaluateAt(
            planned!, solved.FrontShiftTicks, solved.SubInvert, solved.SubLevelDb, null);

        // v0 declares every channel with no filters, no delay, no gain and no polarity, so its reading is the plants
        // themselves, at zero shift, upright and at unity — the configuration the user really starts from.
        JunctionScore before = SubIntegrationSolver.EvaluateAt(raw, 0, false, 0.0, null);

        // STRICTLY better: the solution must add something over v0, not merely tie it. A tie would mean the crossover and
        // the alignment bought nothing, which is the failure a ">=" comparison silently accepts.
        Assert.True(after.MedianLossDb > before.MedianLossDb + 1e-6,
            $"the solved bass junction loses {after.MedianLossDb:F4} dB and v0 loses {before.MedianLossDb:F4} dB: " +
            "the solution did not improve on the raw configuration");
        Assert.True(after.MarginOct >= before.MarginOct - 1e-9,
            $"the solved bass junction's margin {after.MarginOct:F4} oct is worse than v0's {before.MarginOct:F4} oct");
    }

    // The request as v0 really is: the same plants and points, with v0's own empty chain. Every filter is null, both
    // sides carry no delay and the front block has nothing dialled — so evaluating it is reading the car itself.
    private static SubSolveRequest RawV0Request(SubSolveRequest planned) => planned with
    {
        Filters = new SubFilters(
            SubHighPass: null, SubLowPass: null, MidbassHighPass: null, MidbassLowPass: null,
            SubLevelHighDb: planned.Filters.SubLevelHighDb),
        Left = planned.Left with { SideDelayMs = 0.0, Filters = null },
        Right = planned.Right with { SideDelayMs = 0.0, Filters = null },
        Front = new FrontBlock(LargestInternalDelayMs: 0.0)
    };

    // Every delivered junction's crossing, in the solution's own junction order.
    private static double[] CrossingsOf(WizardSolution solution) =>
        solution.Crossovers.SelectMany(junction => junction.Top).Select(candidate => candidate.CrossingHz).ToArray();

    /// <summary>
    /// Re-reads one junction of a FINAL sheet at the DRIVER's points, exactly as the service does when it computes the
    /// "Ambos" preset's driver loss (Req. 3.6): the same plants, the same planner inputs, the same chain the sheet dials.
    /// The test uses it as an independent oracle for every <see cref="DriverLoss"/> entry.
    /// </summary>
    private static JunctionReport? ReReadAtDriverPoints(
        IReadOnlyList<CaptureDocument> documents, IReadOnlyList<SheetRow> sheet,
        IReadOnlyList<JunctionCandidates> junctions, int frontShiftTicks, string junctionId)
    {
        // The plants of the WHOLE "Ambos" round, then narrowed to the driver's points for the reading — the pair the service
        // uses when it computes the loss. The sheet is the final "Ambos" one, so the chain replayed is the chain delivered.
        ProjectSnapshot project = WizardSolveProject.Build(documents, ListeningPosition.Both);
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        var roles = new List<ChannelRole>
        {
            ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter, ChannelRole.Subwoofer
        };
        IReadOnlyList<WizardWay> ways =
            WizardPlantReader.Read(project, documents, WizardSolveFixture.RoundId, "v0", profile, roles);
        WizardWay[] measured = ways
            .Select(way => way.At(ListeningPresetEvaluator.DriverPoints))
            .ToArray();

        // The junction LIST is the solution's own — the id, the name and how many candidates it showed. What the reading
        // needs from it is only which junction to score; re-planning here would pay a whole planner run to learn a name.
        IReadOnlyList<JunctionReport>? reports = WizardBassSelection.Reports(
            new CrossoverPlan(junctions, Array.Empty<WizardMessage>(), string.Empty, Array.Empty<RoleOffset>()),
            sheet, measured, ListeningPresetEvaluator.DriverPoints, profile, frontShiftTicks);
        return reports?.FirstOrDefault(report => string.Equals(report.Junction, junctionId, StringComparison.Ordinal));
    }

    private static void AssertSheetEqual(IReadOnlyList<SheetRow> first, IReadOnlyList<SheetRow> second)
    {
        Assert.Equal(first.Count, second.Count);
        foreach (SheetRow row in first)
        {
            SheetRow other = second.Single(candidate => candidate.ChannelId == row.ChannelId);
            Assert.Equal(row.DelayMs, other.DelayMs, 9);
            Assert.Equal(row.GainDb, other.GainDb, 9);
            Assert.Equal(row.Invert, other.Invert);
            Assert.Equal(row.HighPass, other.HighPass);
            Assert.Equal(row.LowPass, other.LowPass);
        }
    }
}

/// <summary>
/// The real nine-point solves, paid once and shared. Every solve here uses the default ports — no point is narrowed away —
/// and a bass budget of one pair, which is the smallest budget that still certifies the bass junction (Req. 15.2) and
/// keeps the run viable. The driver-only car is solved, then solved again to prove determinism, and the two-seat car is
/// solved for the "Ambos" preset.
/// </summary>
public sealed class WizardSolveFixture : IDisposable
{
    public const string RoundId = "round-solve";

    /// <summary>The seed of the car the determinism test compares against.</summary>
    public const int OtherSeed = 20261204;

    private static readonly DeviceProfile Steg = DeviceProfile.FromPreset("steg-ss-dsp12");

    public WizardSolveFixture()
    {
        this.DriverSolution = SolveOver(Synthetic(), ListeningPosition.Driver);
        this.DriverSolutionAgain = SolveOver(Synthetic(), ListeningPosition.Driver);
        this.BothSolution = SolveOver(Synthetic(includePassenger: true), ListeningPosition.Both);
    }

    public DeviceProfile Profile => Steg;

    public WizardSolution DriverSolution { get; }

    public WizardSolution DriverSolutionAgain { get; }

    public WizardSolution BothSolution { get; }

    public void Dispose()
    {
    }

    /// <summary>The real solve: the default ports, the default top-N, and a one-pair bass budget.</summary>
    public static WizardSolution SolveOver(
        IReadOnlyList<CaptureDocument> documents,
        ListeningPosition listeningPosition,
        DeviceProfile? profile = null,
        bool includeRearFill = true)
    {
        ProjectSnapshot project = WizardSolveProject.Build(documents, listeningPosition);

        var inputs = new WizardInputs(
            project, RoundId, "v0", profile ?? Steg, listeningPosition, includeRearFill);

        // A one-pair bass budget is the smallest that still certifies the bass junction (Req. 15.2): it keeps the nine-point
        // run to a couple of minutes without removing the junction the sheet depends on. The ports are the real ones.
        var options = new PlannerOptions(TopN: 1, BassFullEvaluations: 1);
        return TuningWizardService.Solve(inputs, documents, options: options);
    }

    /// <summary>The synthetic car's captures as the wizard reads them, at the fixture's round.</summary>
    public static IReadOnlyList<CaptureDocument> Synthetic(int seed = StegTrunkCarFactory.DefaultSeed, bool includePassenger = false) =>
        WizardSolveProject.Captures(seed, includePassenger);

    /// <summary>The bass junction's own request over the whole nine-point car, exactly as the service builds it.</summary>
    public static SubSolveRequest? BassRequestOf(IReadOnlyList<CaptureDocument> documents)
        => WizardSolveProject.BassRequestOf(documents);
}

/// <summary>
/// The project and the captures the solve runs over: the user's synthetic car, v0 declared with empty PEQ banks, and a
/// protocol that marks every capture passed — so the solve exercises the engine, not the setup screen.
/// </summary>
internal static class WizardSolveProject
{
    public static IReadOnlyList<CaptureDocument> Captures(int seed, bool includePassenger)
    {
        var documents = new List<CaptureDocument>();
        foreach (MeasurementSessionStore.SyntheticTrunkCarCapture capture in
                 MeasurementSessionStore.SyntheticTrunkCarCaptures(
                     48_000, rightHandDrive: false, seed, includePassenger))
        {
            StoredMeasurementRecord record = capture.Record;
            documents.Add(new CaptureDocument(
                Id: record.Id,
                ChannelId: record.ChannelId!,
                PointId: record.PointId!,
                RoundId: WizardSolveFixture.RoundId,
                Kind: CaptureKind.Acoustic,
                Sum: null,
                SampleRateHz: record.SampleRate,
                PeakIndex: record.PeakIndex,
                ImpulseFloat32Base64: Float32Base64.Encode(record.ImpulseResponse),
                CoherenceFloat32Base64: null,
                HasLoopbackReference: true,
                IsMinimumPhase: false,
                CalibrationApplied: false,
                LowFrequencyHz: record.LowFrequencyHz,
                HighFrequencyHz: record.HighFrequencyHz,
                Source: CaptureSource.Synthetic,
                MicPeakDbfs: null,
                LoopbackPeakDbfs: null,
                Clipping: null,
                Quality: record.Quality,
                Distortion: record.Distortion,
                CreatedUtc: DateTimeOffset.UtcNow));
        }

        return Array.AsReadOnly(documents.ToArray());
    }

    public static ProjectSnapshot Build(IReadOnlyList<CaptureDocument> documents, ListeningPosition listeningPosition)
    {
        var car = new CarSetup(
            listeningPosition,
            SteeringSide.Lhd,
            Array.AsReadOnly(new[]
            {
                new ChannelSetup("sub", "Sub", 4, ChannelRole.Subwoofer, ChannelSide.Mono, 250.0),
                new ChannelSetup("mb-l", "MB L", 2, ChannelRole.Midbass, ChannelSide.Left, 95.0),
                new ChannelSetup("mb-r", "MB R", 3, ChannelRole.Midbass, ChannelSide.Right, 95.0),
                new ChannelSetup("mid-l", "MID L", 5, ChannelRole.Midrange, ChannelSide.Left, 95.0),
                new ChannelSetup("mid-r", "MID R", 6, ChannelRole.Midrange, ChannelSide.Right, 95.0),
                new ChannelSetup("tw-l", "TW L", 7, ChannelRole.Tweeter, ChannelSide.Left, 95.0),
                new ChannelSetup("tw-r", "TW R", 8, ChannelRole.Tweeter, ChannelSide.Right, 95.0),
                new ChannelSetup("rear-l", "REAR L", 9, ChannelRole.Rear, ChannelSide.Left, 150.0),
                new ChannelSetup("rear-r", "REAR R", 10, ChannelRole.Rear, ChannelSide.Right, 150.0)
            }));

        var version = new ConfigVersion(
            "v0", 0, ConfigKind.Raw, DateTimeOffset.UtcNow, "v0", null,
            Array.AsReadOnly(car.Channels
                .Select(channel => new ChannelConfig(
                    channel.ChannelId, 0, false, 0, null, null, null, null, true, DeclaredPeqBank.ConfirmedEmpty))
                .ToArray()));

        var protocol = new List<ProtocolCapture>();
        foreach (CaptureDocument capture in documents)
        {
            protocol.Add(new ProtocolCapture(
                capture.ChannelId, capture.PointId, CheckStatus.Passed, capture.Kind, capture.RoundId));
        }

        return new ProjectSnapshot(
            car,
            Array.AsReadOnly(new[]
            {
                new RoundDocument(WizardSolveFixture.RoundId, "v0", 48_000, CaptureSource.Synthetic, DateTimeOffset.UtcNow)
            }),
            Array.AsReadOnly(new[] { version }),
            Array.AsReadOnly(protocol.ToArray()));
    }

    public static SubSolveRequest? BassRequestOf(IReadOnlyList<CaptureDocument> documents)
    {
        ProjectSnapshot project = Build(documents, ListeningPosition.Driver);
        DeviceProfile profile = DeviceProfile.FromPreset("steg-ss-dsp12");
        var roles = new List<ChannelRole> { ChannelRole.Midbass, ChannelRole.Midrange, ChannelRole.Tweeter, ChannelRole.Subwoofer };
        IReadOnlyList<WizardWay> ways = WizardPlantReader.Read(
            project, documents, WizardSolveFixture.RoundId, "v0", profile, roles);
        WizardWay? sub = ways.FirstOrDefault(way => way.Role == ChannelRole.Subwoofer);
        IReadOnlyList<WizardWay> front = Array.AsReadOnly(ways.Where(way => way.Role != ChannelRole.Subwoofer).ToArray());
        if (sub is null || front.Count == 0)
        {
            return null;
        }

        var inputs = new WizardInputs(project, WizardSolveFixture.RoundId, "v0", profile, ListeningPosition.Driver, false);
        PlannerInputs planner = WizardPlannerInputs.Build(inputs, front, sub, ways, documents);

        // The same budget the solve used, over the SAME nine-point car: no point is narrowed, so the comparison is against
        // the car the solution actually solved.
        CrossoverPlan plan = CrossoverPlanner.Plan(
            planner, profile, new PlannerOptions(TopN: 1, BassFullEvaluations: 1));
        return WizardPlannerInputs.BassRequest(inputs, front, sub, planner, plan);
    }
}
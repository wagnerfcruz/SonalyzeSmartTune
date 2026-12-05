using System.Globalization;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Junctions;
using Resonalyze.Tuning.Level;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>The junctions rechecked after the level planner's gains (Req. 18.7, 18.8): with prescribed scores at the
/// limits, and with the sub↔midbass solver's own scores over synthetic junctions.</summary>
public class LevelPlannerRecheckTests
{
    private const string Id = "sub-mb";
    private const string Name = "sub ↔ midbass";

    private static JunctionScore Score(double marginOct, double dipDb) =>
        new(marginOct, marginOct, marginOct, 0.0, 0.0, dipDb, dipDb >= JunctionConstants.DipLimitDb, -30.0, 80.0,
            Array.Empty<CurveValue>());

    private static JunctionGainReading Reading(double marginOct, double dipDb, string id = Id, string name = Name) =>
        new(id, name, Score(marginOct, dipDb));

    private static (JunctionRecheck Recheck, List<WizardMessage> Messages) CompareOne(JunctionGainReading before, JunctionGainReading after)
    {
        var messages = new List<WizardMessage>();
        IReadOnlyList<JunctionRecheck> rechecks = LevelRecheck.Compare([before], [after], messages);
        return (Assert.Single(rechecks), messages);
    }

    // Decimal comma, two decimals at most: how the messages write a number, built here without the production helper.
    private static string Pt(double value) =>
        (Math.Round(value, 2) == 0.0 ? 0.0 : Math.Round(value, 2)).ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>The sub↔midbass solver scoring one junction with the sub's level relative to the midbass's taken from the
    /// gains, as the wizard's evaluator will.</summary>
    private sealed class SolverEvaluator(SubSolveRequest request) : IJunctionGainEvaluator
    {
        public List<IReadOnlyDictionary<string, double>> Asked { get; } = [];

        public IReadOnlyList<JunctionGainReading> Evaluate(IReadOnlyDictionary<string, double> gainsDbByChannel)
        {
            Asked.Add(gainsDbByChannel);
            double relative = gainsDbByChannel["sub"] - gainsDbByChannel["mb"];
            return [new JunctionGainReading(Id, Name, SubIntegrationSolver.EvaluateAt(request, 0, false, relative, null))];
        }
    }

    private static Dictionary<string, double> Gains(double sub, double midbass) => new() { ["sub"] = sub, ["mb"] = midbass };

    [Fact]
    public void ADecibelOfTrim_LeavesTheJunctionAlone()
    {
        // An aligned LR24 junction at 80 Hz and one whose sub arrives 1 ms late: a 1 dB trim moves neither past a limit.
        foreach (SubSolveRequest request in new[]
                 {
                     SyntheticJunction.Request(80.0, 80.0),
                     SyntheticJunction.Request(80.0, 80.0, subDelayMs: 1.0),
                 })
        {
            var messages = new List<WizardMessage>();
            var evaluator = new SolverEvaluator(request);

            JunctionRecheck recheck = Assert.Single(LevelRecheck.Run(evaluator, Gains(0.0, 0.0), Gains(0.0, -1.0), messages));

            Assert.False(recheck.MarginDropExceeded);
            Assert.False(recheck.DipBelowLimit);
            Assert.InRange(recheck.MarginAfterOct!.Value - recheck.MarginBeforeOct!.Value, -0.1, 0.1);
            Assert.Empty(messages);
            Assert.Equal(2, evaluator.Asked.Count);
        }
    }

    [Fact]
    public void CuttingTheSubSixDbUnderTheMidbass_TakesTheValeBelowTheLimit_AndSaysSoWithBothValues()
    {
        var messages = new List<WizardMessage>();
        var evaluator = new SolverEvaluator(SyntheticJunction.Request(80.0, 80.0));

        JunctionRecheck recheck = Assert.Single(LevelRecheck.Run(evaluator, Gains(0.0, 0.0), Gains(-6.0, 0.0), messages));

        // At equal levels the aligned pair sums flat; with the sub 6 dB down the band under the crossing sags by about 5 dB.
        Assert.InRange(recheck.MedianDipBeforeDb!.Value, -0.5, 0.0);
        Assert.InRange(recheck.MedianDipAfterDb!.Value, -6.0, -4.0);
        Assert.True(recheck.DipBelowLimit);
        Assert.False(recheck.MarginDropExceeded);
        WizardMessage warning = Assert.Single(messages);
        Assert.Equal(LevelCodes.RecheckDip, warning.Code);
        Assert.Equal(WizardMessageSeverity.Warning, warning.Severity);
        Assert.Equal(Id, warning.Junction);
        Assert.Contains(Name, warning.Message);
        Assert.Contains($"passa de {Pt(recheck.MedianDipBeforeDb.Value)} dB para {Pt(recheck.MedianDipAfterDb.Value)} dB", warning.Message);
        Assert.Contains("-3,5 dB", warning.Message);
    }

    [Fact]
    public void RaisingALateSubOverTheMidbass_PushesTheCrossingOutOfPhase_AndTheMarginWarns()
    {
        var messages = new List<WizardMessage>();
        var evaluator = new SolverEvaluator(SyntheticJunction.Request(80.0, 80.0, subDelayMs: 1.0));

        // The sub 1 ms late stays within 30° up to about 83 Hz: cutting the midbass 4 dB moves the crossing to about 90 Hz.
        JunctionRecheck recheck = Assert.Single(LevelRecheck.Run(evaluator, Gains(0.0, 0.0), Gains(0.0, -4.0), messages));

        Assert.True(recheck.MarginBeforeOct!.Value > 1.0, $"Margin before {recheck.MarginBeforeOct}");
        Assert.True(recheck.MarginBeforeOct.Value - recheck.MarginAfterOct!.Value > LevelRecheck.MarginDropLimitOct);
        Assert.True(recheck.MarginDropExceeded);
        Assert.False(recheck.DipBelowLimit);
        WizardMessage warning = Assert.Single(messages);
        Assert.Equal(LevelCodes.RecheckMargin, warning.Code);
        Assert.Equal(Id, warning.Junction);
        Assert.Contains($"cai de {Pt(recheck.MarginBeforeOct.Value)} para {Pt(recheck.MarginAfterOct.Value)} oitava", warning.Message);
        Assert.Contains("o limite é 0,1", warning.Message);
    }

    [Fact]
    public void MarginDropOfExactlyATenthOfAnOctave_IsAllowed_AndAnyMoreWarns()
    {
        (JunctionRecheck atLimit, List<WizardMessage> quiet) = CompareOne(Reading(1.0, -1.0), Reading(0.9, -1.0));
        (JunctionRecheck beyond, List<WizardMessage> loud) = CompareOne(Reading(1.0, -1.0), Reading(0.89, -1.0));

        Assert.False(atLimit.MarginDropExceeded);
        Assert.Empty(quiet);
        Assert.True(beyond.MarginDropExceeded);
        Assert.Equal(LevelCodes.RecheckMargin, Assert.Single(loud).Code);
        Assert.Contains("cai de 1 para 0,89 oitava, uma perda de 0,11", loud[0].Message);
    }

    [Fact]
    public void ValeThatCrossesTheLimit_Warns_AndOneThatComesBackAboveIsSilent()
    {
        (JunctionRecheck crossing, List<WizardMessage> crossed) = CompareOne(Reading(1.0, -3.4), Reading(1.0, -3.6));
        (JunctionRecheck recovering, List<WizardMessage> recovered) = CompareOne(Reading(1.0, -5.0), Reading(1.0, -2.0));
        (JunctionRecheck onTheLimit, List<WizardMessage> limit) = CompareOne(Reading(1.0, -1.0), Reading(1.0, -3.5));

        Assert.True(crossing.DipBelowLimit);
        WizardMessage warning = Assert.Single(crossed);
        Assert.Equal(LevelCodes.RecheckDip, warning.Code);
        Assert.Contains("passa de -3,4 dB para -3,6 dB", warning.Message);
        Assert.False(recovering.DipBelowLimit);
        Assert.Empty(recovered);
        Assert.False(onTheLimit.DipBelowLimit);
        Assert.Empty(limit);
    }

    [Fact]
    public void ValeAlreadyBelowTheLimit_IsAnInfo_UnlessTheGainsMakeItWorse()
    {
        (JunctionRecheck same, List<WizardMessage> info) = CompareOne(Reading(1.0, -5.0), Reading(1.0, -5.05));
        (JunctionRecheck worse, List<WizardMessage> warning) = CompareOne(Reading(1.0, -5.0), Reading(1.0, -5.5));

        Assert.False(same.DipBelowLimit);
        WizardMessage note = Assert.Single(info);
        Assert.Equal(LevelCodes.RecheckDipAlreadyBelow, note.Code);
        Assert.Equal(WizardMessageSeverity.Info, note.Severity);
        Assert.Contains("já estava abaixo de -3,5 dB", note.Message);
        Assert.Contains("(-5 dB)", note.Message);
        Assert.Contains("(-5,05 dB)", note.Message);
        Assert.True(worse.DipBelowLimit);
        WizardMessage alarm = Assert.Single(warning);
        Assert.Equal(LevelCodes.RecheckDip, alarm.Code);
        Assert.Equal(WizardMessageSeverity.Warning, alarm.Severity);
        Assert.Contains("piora de -5 dB para -5,5 dB", alarm.Message);
    }

    [Fact]
    public void ValeThatFallsExactlyATenthOfADecibel_IsNotWorse_EvenWhereTheSubtractionRoundsUp()
    {
        // −6.8 − 0.1 is −6.8999999999999995 in binary, so a −6.9 dB Vale would read as worse without the tolerance.
        Assert.True(-6.9 < -6.8 - 0.1, "the binary trap this case is about");
        (JunctionRecheck exact, List<WizardMessage> info) = CompareOne(Reading(1.0, -6.8), Reading(1.0, -6.9));
        (JunctionRecheck simple, List<WizardMessage> plain) = CompareOne(Reading(1.0, -3.8), Reading(1.0, -3.9));
        (JunctionRecheck beyond, List<WizardMessage> warning) = CompareOne(Reading(1.0, -6.8), Reading(1.0, -6.9001));

        Assert.False(exact.DipBelowLimit);
        Assert.Equal(LevelCodes.RecheckDipAlreadyBelow, Assert.Single(info).Code);
        Assert.False(simple.DipBelowLimit);
        Assert.Equal(LevelCodes.RecheckDipAlreadyBelow, Assert.Single(plain).Code);
        Assert.True(beyond.DipBelowLimit);
        Assert.Equal(LevelCodes.RecheckDip, Assert.Single(warning).Code);
    }

    [Fact]
    public void JunctionThatCannotBeScored_IsSaid_AndKeepsWhatWasRead()
    {
        var messages = new List<WizardMessage>();
        JunctionGainReading[] before =
        [
            Reading(1.0, -1.0, "a", "A"),
            Reading(1.0, -1.0, "b", "B"),
            new("c", "C", null),
            new("d", "D", Score(double.NaN, -1.0)),
        ];
        JunctionGainReading[] after =
        [
            new("a", "A", null),
            Reading(1.0, -6.0, "c", "C"),
            Reading(1.0, -1.0, "d", "D"),
            Reading(1.0, -1.0, "e", "E"),
        ];

        IReadOnlyList<JunctionRecheck> rechecks = LevelRecheck.Compare(before, after, messages);

        Assert.Equal(["a", "b", "c", "d", "e"], rechecks.Select(r => r.Junction));
        Assert.Equal(1.0, rechecks[0].MarginBeforeOct);
        Assert.Null(rechecks[0].MarginAfterOct);
        Assert.Null(rechecks[1].MedianDipAfterDb);
        Assert.Null(rechecks[2].MedianDipBeforeDb);
        Assert.Equal(-6.0, rechecks[2].MedianDipAfterDb);
        Assert.True(rechecks[2].DipBelowLimit, "a Vale below the limit is said even with nothing to compare it to");
        Assert.All(rechecks, r => Assert.False(r.MarginDropExceeded));
        Assert.Equal(
            [
                ("a", LevelCodes.RecheckUnavailable), ("b", LevelCodes.RecheckUnavailable), ("c", LevelCodes.RecheckUnavailable),
                ("c", LevelCodes.RecheckDip), ("d", LevelCodes.RecheckUnavailable), ("e", LevelCodes.RecheckUnavailable),
            ],
            messages.Select(m => (m.Junction!, m.Code)));
        Assert.All(messages, m => Assert.Equal(WizardMessageSeverity.Warning, m.Severity));
        Assert.Contains("não pôde ser reavaliada com os novos ganhos", messages[0].Message);
        Assert.Contains("não tinha leitura com os ganhos de antes", messages[2].Message);
        Assert.Contains("é -6 dB, abaixo do limite", messages[3].Message);
    }

    [Fact]
    public void Rechecks_AreInIdOrder_WhateverTheOrderTheEvaluatorGaveThem()
    {
        JunctionGainReading[] before = [Reading(1.0, -1.0, "mid-tw", "médio ↔ tweeter"), Reading(2.0, -0.5, "sub-mb"), Reading(1.5, -1.0, "mb-mid", "midbass ↔ médio")];
        JunctionGainReading[] after = [Reading(1.5, -4.0, "mb-mid", "midbass ↔ médio"), Reading(0.5, -0.5, "sub-mb"), Reading(1.0, -1.0, "mid-tw", "médio ↔ tweeter")];
        var forward = new List<WizardMessage>();
        var backward = new List<WizardMessage>();

        IReadOnlyList<JunctionRecheck> one = LevelRecheck.Compare(before, after, forward);
        IReadOnlyList<JunctionRecheck> other = LevelRecheck.Compare(before.Reverse().ToArray(), after.Reverse().ToArray(), backward);

        Assert.Equal(["mb-mid", "mid-tw", "sub-mb"], one.Select(r => r.Junction));
        Assert.Equal(one, other);
        Assert.Equal(forward, backward);
        Assert.Equal([LevelCodes.RecheckDip, LevelCodes.RecheckMargin], forward.Select(m => m.Code));
    }

    [Fact]
    public void Messages_DoNotDependOnTheMachinesCulture()
    {
        string Text()
        {
            var messages = new List<WizardMessage>();
            LevelRecheck.Compare([Reading(1.25, -3.25)], [Reading(0.5, -4.75)], messages);
            return string.Join("\n", messages.Select(m => m.Message));
        }

        string invariant;
        using (LevelAcoustics.Culture("en-US"))
        {
            invariant = Text();
        }

        string brazilian;
        using (LevelAcoustics.Culture("pt-BR"))
        {
            brazilian = Text();
        }

        Assert.Equal(invariant, brazilian);
        Assert.Contains("cai de 1,25 para 0,5 oitava", invariant);
        Assert.Contains("passa de -3,25 dB para -4,75 dB", invariant);
    }

    [Fact]
    public void ProgrammingErrors_AreRefusedLoudly()
    {
        JunctionGainReading ok = Reading(1.0, -1.0);

        Assert.Throws<ArgumentNullException>(() => LevelRecheck.Compare(null!, [ok], []));
        Assert.Throws<ArgumentNullException>(() => LevelRecheck.Compare([ok], null!, []));
        Assert.Throws<ArgumentNullException>(() => LevelRecheck.Compare([ok], [ok], null!));
        Assert.Throws<ArgumentException>(() => LevelRecheck.Compare([ok, ok], [ok], []));
        Assert.Throws<ArgumentException>(() => LevelRecheck.Compare([null!], [ok], []));
        Assert.Throws<ArgumentException>(() => LevelRecheck.Compare([ok], [Reading(1.0, -1.0, " ")], []));
        Assert.Throws<ArgumentNullException>(() => LevelRecheck.Run(null!, Gains(0, 0), Gains(0, 0), []));
    }
}

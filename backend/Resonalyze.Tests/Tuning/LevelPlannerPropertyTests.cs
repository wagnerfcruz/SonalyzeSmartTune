using FsCheck.Xunit;
using Resonalyze.Tests.Generators;
using Resonalyze.Tuning.Curves;
using Resonalyze.Tuning.Level;
using Xunit;

namespace Resonalyze.Tests.Tuning;

/// <summary>Properties 34–36 of the level planner and the target curve. Every expected value is derived from the generated
/// case by an independent oracle (<see cref="LevelAcoustics"/>); no property returns early.</summary>
public class LevelPlannerPropertyTests
{
    // Feature: car-audio-alignment-wizard, Property 35: Curva-alvo paramétrica e texto do REW
    // **Validates: Requirements 18.1, 18.3, 18.10, 18.12**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(LevelGenerators) })]
    public void TargetCurve_IsAnchoredAt1kHz_FollowsItsPhysics_AndSurvivesTheRewRoundTrip(TargetCase sample)
    {
        TargetCurveResult built = sample.Parametric
            ? TargetCurve.CreateParametric(sample.BoostDb, sample.TiltDbPerDecade, 100.0, sample.Name)
            : TargetCurve.FromRewText(LevelAcoustics.RewText(sample.PointsHz, sample.PointsDb), sample.Name);
        Assert.True(built.IsSuccess, built.Message);
        TargetCurve curve = built.Curve!;

        // The anchor: every target is 0 dB at 1 kHz.
        Assert.InRange(curve.LevelAt(1_000.0)!.Value, -1e-9, 1e-9);

        if (sample.Parametric)
        {
            // Above 2 kHz the shelf has died out: the tilt alone shapes the curve.
            double rise = curve.LevelAt(sample.HighF2Hz)!.Value - curve.LevelAt(sample.HighF1Hz)!.Value;
            double expected = sample.TiltDbPerDecade * Math.Log10(sample.HighF2Hz / sample.HighF1Hz);
            Assert.InRange(rise - expected, -0.05, 0.05);

            // At 20 Hz the shelf has reached its plateau: boost plus the tilt over 1.7 decades.
            double plateau = sample.BoostDb + (sample.TiltDbPerDecade * Math.Log10(20.0 / 1_000.0));
            Assert.InRange(curve.LevelAt(20.0)!.Value - plateau, -1.0, 1.0);
        }
        else
        {
            // Import fidelity: the file interpolated in ln f, less its own value at 1 kHz; nothing outside its span.
            double anchor = LevelAcoustics.InterpolateLogF(sample.PointsHz, sample.PointsDb, 1_000.0)!.Value;
            foreach (CurveValue point in curve.OnLogGrid())
            {
                double? raw = LevelAcoustics.InterpolateLogF(sample.PointsHz, sample.PointsDb, point.X);
                if (raw is { } value)
                {
                    Assert.InRange(point.Y!.Value - (value - anchor), -1e-9, 1e-9);
                }
                else
                {
                    Assert.Null(point.Y);
                }
            }
        }

        // The REW round trip, written and read under a decimal-comma culture.
        TargetCurveResult back;
        using (LevelAcoustics.Culture("pt-BR"))
        {
            back = TargetCurve.FromRewText(curve.ToRewText());
        }

        Assert.True(back.IsSuccess, back.Message);
        Assert.Equal(curve.Name, back.Curve!.Name);
        IReadOnlyList<CurveValue> before = curve.OnLogGrid();
        IReadOnlyList<CurveValue> after = back.Curve.OnLogGrid();
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Equal(before[i].HasValue, after[i].HasValue);
            if (before[i].Y is { } original)
            {
                Assert.InRange(after[i].Y!.Value - original, -0.01, 0.01);
            }
        }
    }
}

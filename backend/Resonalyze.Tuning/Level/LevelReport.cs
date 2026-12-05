namespace Resonalyze.Tuning.Level;

/// <summary>The stable codes of the level planner's messages (Req. 18); the text the user reads is in Portuguese.</summary>
public static class LevelCodes
{
    public const string SubAdjustClamped = "SUB_ADJUST_CLAMPED";
    public const string CutBeyondRange = "LEVEL_CUT_BEYOND_RANGE";
    public const string ChannelDead = "LEVEL_CHANNEL_DEAD";
    public const string NoData = "LEVEL_NO_DATA";
    public const string NoSignal = "LEVEL_NO_SIGNAL";
    public const string BandNarrow = "LEVEL_BAND_NARROW";
    public const string PeakDominated = "LEVEL_PEAK_DOMINATED";
    public const string RearExcluded = "LEVEL_REAR_EXCLUDED";
    public const string Unpaired = "LEVEL_UNPAIRED";
    public const string SystemLayout = "LEVEL_SYSTEM_LAYOUT";
    public const string SystemNoCommonPoint = "LEVEL_SYSTEM_NO_COMMON_POINT";
    public const string RateMismatch = "LEVEL_RATE_MISMATCH";
    public const string InvalidImpulse = "LEVEL_INVALID_IMPULSE";
    public const string ChainUnsimulable = "LEVEL_CHAIN_UNSIMULABLE";
    public const string NoChain = "LEVEL_NO_CHAIN";
    public const string RecheckMargin = "LEVEL_RECHECK_MARGIN";
    public const string RecheckDip = "LEVEL_RECHECK_DIP";
    public const string RecheckDipAlreadyBelow = "LEVEL_RECHECK_DIP_ALREADY";
    public const string RecheckUnavailable = "LEVEL_RECHECK_UNAVAILABLE";
}

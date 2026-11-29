namespace Resonalyze.Tuning.Junctions;

/// <summary>
/// The protocol's physical microphone points (Req. 3.3): p1–p9 for the front drivers and pa1–pa3 for the passenger's
/// optional points. A capture's point id may carry a channel prefix ("mb-l-p5"), so the canonical point is the whole id
/// when it already is one, otherwise its last dash-separated segment when that segment is one. Anything else is not a
/// canonical point — two different physical places must never collapse onto one.
/// </summary>
public static class WizardPoints
{
    /// <summary>The canonical physical point of a capture's point id, or false when the id names none.</summary>
    /// <param name="pointId">The capture's point id.</param>
    /// <param name="canonical">The canonical point, when the id names one.</param>
    public static bool TryCanonical(string? pointId, out string canonical) =>
        TryCanonical(pointId, channelId: null, out canonical);

    /// <summary>
    /// The canonical physical point of <paramref name="pointId"/> for a capture of <paramref name="channelId"/>: the whole
    /// id when it is a protocol point, otherwise its suffix when that suffix is a protocol point AND the prefix before the
    /// last dash names this same channel. A suffix that follows another channel's prefix is refused, so two different
    /// physical places never collapse onto one (Req. 3.3, 13.15).
    /// </summary>
    /// <param name="pointId">The capture's point id.</param>
    /// <param name="channelId">The channel the capture belongs to; null reads a suffix without proving the prefix.</param>
    /// <param name="canonical">The canonical point, when the id names one.</param>
    public static bool TryCanonical(string? pointId, string? channelId, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(pointId))
        {
            return false;
        }

        if (IsProtocolPoint(pointId))
        {
            canonical = pointId;
            return true;
        }

        int dash = pointId.LastIndexOf('-');
        if (dash < 0 || dash + 1 >= pointId.Length)
        {
            return false;
        }

        string suffix = pointId[(dash + 1)..];
        if (!IsProtocolPoint(suffix))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(channelId) &&
            !string.Equals(pointId[..dash], channelId, StringComparison.Ordinal))
        {
            return false;
        }

        canonical = suffix;
        return true;
    }

    /// <summary>True when <paramref name="value"/> is p1…p9 or pa1…pa3 — the protocol's own points, and nothing else.</summary>
    public static bool IsProtocolPoint(string value) =>
        (value.Length == 2 && value[0] == 'p' && value[1] is >= '1' and <= '9') ||
        (value.Length == 3 && value[0] == 'p' && value[1] == 'a' && value[2] is >= '1' and <= '3');

    /// <summary>The ear group a canonical point belongs to (Req. 13.11): left (p2–p4), right (p6–p8) or central (p1, p5,
    /// p9); null for a point outside those three groups, such as the passenger's pa1–pa3.</summary>
    public static string? EarGroupOf(string canonical) => canonical switch
    {
        "p2" or "p3" or "p4" => "esquerdo",
        "p6" or "p7" or "p8" => "direito",
        "p1" or "p5" or "p9" => "central",
        _ => null
    };
}

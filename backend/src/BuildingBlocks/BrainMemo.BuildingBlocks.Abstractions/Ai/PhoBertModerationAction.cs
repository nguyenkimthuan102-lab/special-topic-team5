namespace BrainMemo.BuildingBlocks.Abstractions.Ai;

/// <summary>
/// Advisory moderation action recommended by the PhoBERT AI service.
/// AI recommendations never automatically hide or delete comments; Backend and Admin own final enforcement.
/// </summary>
public enum PhoBertModerationAction
{
    /// <summary>
    /// Comment is classified as clean / non-violating.
    /// </summary>
    Keep = 1,

    /// <summary>
    /// Suspected violation or veiled toxic attitude recommended for Admin moderation review.
    /// </summary>
    ReportAdmin = 2,

    /// <summary>
    /// High-confidence violation recommendation from the model.
    /// Advisory only: Backend MUST NOT auto-hide or delete comments solely from this value.
    /// </summary>
    AutoHideNoAdmin = 3,
}

/// <summary>
/// Strict wire-format mapping helpers for <see cref="PhoBertModerationAction"/>.
/// Unknown wire values are never silently coerced to <see cref="PhoBertModerationAction.Keep"/>.
/// </summary>
public static class PhoBertModerationActionParser
{
    public const string KeepWireValue = "KEEP";
    public const string ReportAdminWireValue = "REPORT_ADMIN";
    public const string AutoHideNoAdminWireValue = "AUTO_HIDE_NO_ADMIN";

    public static bool TryParseStrict(string? rawValue, out PhoBertModerationAction action)
    {
        switch (rawValue)
        {
            case KeepWireValue:
                action = PhoBertModerationAction.Keep;
                return true;
            case ReportAdminWireValue:
                action = PhoBertModerationAction.ReportAdmin;
                return true;
            case AutoHideNoAdminWireValue:
                action = PhoBertModerationAction.AutoHideNoAdmin;
                return true;
            default:
                action = default;
                return false;
        }
    }

    public static string ToWireValue(PhoBertModerationAction action) => action switch
    {
        PhoBertModerationAction.Keep => KeepWireValue,
        PhoBertModerationAction.ReportAdmin => ReportAdminWireValue,
        PhoBertModerationAction.AutoHideNoAdmin => AutoHideNoAdminWireValue,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported PhoBERT moderation action."),
    };
}

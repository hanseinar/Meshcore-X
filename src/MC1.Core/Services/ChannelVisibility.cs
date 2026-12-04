namespace MC1.Core.Services;

/// <summary>
/// Rules for channels hidden from the chat list. A hidden channel stays active on the radio: it receives, stores and
/// notifies as before. It is only left out of the list until a message arrives after it was hidden; then it shows
/// again until it is hidden once more.
/// </summary>
public static class ChannelVisibility
{
    /// <summary>
    /// Whether a channel hidden at <paramref name="hiddenAtMs"/> (0: not hidden) is still hidden, given the local
    /// time (ms) of its latest message. A message in the same millisecond as the hide does not show it again.
    /// </summary>
    public static bool IsHidden(long hiddenAtMs, long latestMessageMs) => hiddenAtMs > 0 && latestMessageMs <= hiddenAtMs;
}

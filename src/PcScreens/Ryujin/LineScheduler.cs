namespace PcScreens.Ryujin;

/// <summary>
/// Sends a line only when its text or color changed, and never faster than the minimum interval:
/// whether the firmware persists wallpaper text in flash is unknown, so writes are kept scarce.
/// </summary>
internal sealed class LineScheduler(TimeSpan minInterval)
{
    private readonly Dictionary<int, (LineContent Content, DateTime At)> _sent = [];

    public long Writes { get; private set; }

    public IReadOnlyList<int> Due(IReadOnlyDictionary<int, LineContent> next, DateTime now) =>
        next.Where(pair => !_sent.TryGetValue(pair.Key, out var last)
                           || (last.Content != pair.Value && now - last.At >= minInterval))
            .Select(pair => pair.Key)
            .Order()
            .ToList();

    public void MarkSent(int line, LineContent content, DateTime now)
    {
        _sent[line] = (content, now);
        Writes++;
    }

    public void Reset() => _sent.Clear();
}

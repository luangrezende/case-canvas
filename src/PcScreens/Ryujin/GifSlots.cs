namespace PcScreens.Ryujin;

/// <summary>
/// GIF slots this app may write: Armoury Crate keeps its own in 0..9 and the device has 16. More animations than slots
/// rotate through them, replacing the one shown longest ago.
/// </summary>
internal static class GifSlots
{
    public const byte First = 10, Last = 15;

    public static (byte Slot, bool Write) Choose(IReadOnlyDictionary<int, string> hashes, IReadOnlyDictionary<int, long> lastShown,
        Storage storage, string hash)
    {
        var slots = Enumerable.Range(First, Last - First + 1).ToList();
        var stored = slots.FirstOrDefault(s => hashes.GetValueOrDefault(s) == hash && storage.GifUsed(s), -1);
        if (stored >= 0) return ((byte)stored, false);
        var free = slots.FirstOrDefault(s => !storage.GifUsed(s) || !hashes.ContainsKey(s), -1);
        if (free >= 0) return ((byte)free, true);
        return ((byte)slots.MinBy(s => lastShown.GetValueOrDefault(s)), true);
    }
}

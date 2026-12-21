using System.Drawing;
using System.Text.RegularExpressions;

namespace PcScreens.App;

internal sealed record UserGif(string Id, string Name, string Path);

/// <summary>The owner's GIFs, copied into the app folder so the originals can move or disappear.</summary>
internal sealed partial class GifLibrary(string folder)
{
    public const long MaxFileBytes = 30L * 1024 * 1024;

    public static GifLibrary Default { get; } = new(System.IO.Path.Combine(Storage.Folder, "gifs"));

    public string Folder { get; } = folder;

    public IReadOnlyList<UserGif> Items()
    {
        if (!Directory.Exists(Folder)) return [];
        return new DirectoryInfo(Folder).GetFiles("*.gif")
            .OrderBy(f => f.CreationTimeUtc)
            .Select(f => FromFile(f.FullName))
            .OfType<UserGif>()
            .ToList();
    }

    public UserGif? Find(string? id) => id is null ? null : Items().FirstOrDefault(g => g.Id == id);

    /// <exception cref="InvalidDataException">The file is too big or is not a GIF Windows can read.</exception>
    public UserGif Add(string source)
    {
        var info = new FileInfo(source);
        if (info.Length > MaxFileBytes) throw new InvalidDataException($"O GIF passa de {MaxFileBytes / 1024 / 1024} MB.");
        try
        {
            using var image = Image.FromFile(source);
            if (!image.RawFormat.Equals(System.Drawing.Imaging.ImageFormat.Gif)) throw new InvalidDataException("O arquivo não é um GIF.");
        }
        catch (Exception ex) when (ex is OutOfMemoryException or System.Runtime.InteropServices.ExternalException or ArgumentException)
        {
            throw new InvalidDataException("O Windows não conseguiu ler este GIF.");
        }

        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source)))[..8].ToLowerInvariant();
        var name = Unsafe().Replace(System.IO.Path.GetFileNameWithoutExtension(source), "_").Trim();
        if (name.Length == 0) name = "gif";
        Directory.CreateDirectory(Folder);
        var target = System.IO.Path.Combine(Folder, $"{hash}-{name}.gif");
        if (!File.Exists(target)) File.Copy(source, target);
        return FromFile(target)!;
    }

    public void Remove(UserGif gif) => File.Delete(gif.Path);

    private static UserGif? FromFile(string path)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(path);
        var dash = stem.IndexOf('-');
        return dash == 8 ? new UserGif("gif-" + stem[..8], stem[9..], path) : null;
    }

    [GeneratedRegex(@"[^\p{L}\p{N} _.()-]")]
    private static partial Regex Unsafe();
}

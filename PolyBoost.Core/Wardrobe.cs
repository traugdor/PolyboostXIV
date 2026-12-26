using System.Text.RegularExpressions;

namespace PolyBoost.Core;

public enum PieceKind { Unworn, Modded, Excluded, Original, Smoothed }

/// <summary>A clothing model on the character: the game path asked for, and the file that actually served it.</summary>
public sealed record WornPiece(string Slot, string Item, string GamePath, string Source, PieceKind Kind);

/// <summary>The rules for what gets smoothed and when the character has to be redrawn. No game access.</summary>
public static partial class Wardrobe
{
    /// <summary>Raise whenever the smoother's output changes, so saved models are rebuilt.</summary>
    public const int SmootherVersion = 2;

    public static readonly string[] Slots = ["met", "top", "glv", "dwn", "sho"];

    [GeneratedRegex(@"^chara/equipment/e(?<set>\d{4})/model/c\d{4}e\d{4}_(?<slot>met|top|glv|dwn|sho)\.mdl$")]
    private static partial Regex GearModel();

    /// <summary>Null for anything that is not a clothing model.</summary>
    public static WornPiece? Read(string source, string gamePath, string cacheFolder, IReadOnlySet<string> excluded)
    {
        if (GearModel().Match(gamePath) is not { Success: true } match)
            return null;
        var set = match.Groups["set"].Value;
        var slot = match.Groups["slot"].Value;
        var item = $"e{set}_{slot}";
        var actual = source.Replace('\\', '/');
        var cache = cacheFolder.Replace('\\', '/').TrimEnd('/') + "/";
        var ours = actual.Contains(cache, StringComparison.OrdinalIgnoreCase);
        var kind = set == "0000" ? PieceKind.Unworn
            : !ours && !actual.Equals(gamePath, StringComparison.OrdinalIgnoreCase) ? PieceKind.Modded
            : excluded.Contains(item) ? PieceKind.Excluded
            : ours ? PieceKind.Smoothed : PieceKind.Original;
        return new WornPiece(slot, item, gamePath, source, kind);
    }

    /// <summary>
    /// The redirects to have in place. Ones already there are kept, so putting an item back on needs no redraw.
    /// Excluded items are dropped. Returns null when nothing has to change.
    /// </summary>
    public static Dictionary<string, string>? NewRedirects(IReadOnlyDictionary<string, string> active,
        IReadOnlyDictionary<string, string> wanted, IReadOnlySet<string> excluded)
    {
        var next = active.Where(p => GearModel().Match(p.Key) is { Success: true } m
                && !excluded.Contains($"e{m.Groups["set"].Value}_{m.Groups["slot"].Value}"))
            .ToDictionary(p => p.Key, p => p.Value);
        var changed = next.Count != active.Count;
        foreach (var (gamePath, file) in wanted)
            if (!next.TryGetValue(gamePath, out var now) || now != file)
            {
                next[gamePath] = file;
                changed = true;
            }
        return changed ? next : null;
    }

    /// <summary>The folder name for saved models. The game remembers files by path, so anything that changes a model changes this.</summary>
    public static string CacheKey(string gameVersion, BoostOptions options)
        => FormattableString.Invariant(
            $"v{SmootherVersion}-{string.Concat(gameVersion.Where(char.IsAsciiLetterOrDigit))}-s{(int)MathF.Round(options.Strength * 100)}-c{(int)MathF.Round(options.CreaseDegrees)}");
}

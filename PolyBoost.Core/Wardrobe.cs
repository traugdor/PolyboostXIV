using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PolyBoost.Core;

public enum PieceKind { Unworn, Modded, Excluded, Original, Smoothed }

/// <summary>A clothing or accessory model on the character: the game path asked for, and the file that actually served it.</summary>
public sealed record WornPiece(string Slot, string Item, string GamePath, string Source, PieceKind Kind, bool FromInclusions = false);

/// <summary>The rules for what gets smoothed and when the character has to be redrawn. No game access.</summary>
public static partial class Wardrobe
{
    /// <summary>Raise whenever the smoother's output changes, so saved models are rebuilt.</summary>
    public const int SmootherVersion = 2;

    /// <summary>In the order the game keeps a character's models.</summary>
    public static readonly string[] Slots = ["met", "top", "glv", "dwn", "sho", "ear", "nek", "wrs", "rir", "ril"];

    [GeneratedRegex(@"^chara/(equipment/e(?<set>\d{4})/model/c\d{4}e\d{4}_(?<slot>met|top|glv|dwn|sho)|accessory/a(?<set>\d{4})/model/c\d{4}a\d{4}_(?<slot>ear|nek|wrs|rir|ril))\.mdl$")]
    private static partial Regex GearModel();

    public static bool IsAccessory(string slot) => Array.IndexOf(Slots, slot) >= 5;

    /// <summary>The key settings are kept under, such as e0051_top. Both ring fingers share one.</summary>
    public static string ItemKey(int set, string slot)
        => FormattableString.Invariant($"{(IsAccessory(slot) ? 'a' : 'e')}{set:D4}_{(slot is "rir" or "ril" ? "rin" : slot)}");

    /// <summary>Null for anything that is not a clothing or accessory model.</summary>
    public static (string Slot, string Item, int Set)? Parse(string gamePath)
    {
        if (GearModel().Match(gamePath) is not { Success: true } match)
            return null;
        var slot = match.Groups["slot"].Value;
        var set = int.Parse(match.Groups["set"].Value, CultureInfo.InvariantCulture);
        return (slot, ItemKey(set, slot), set);
    }

    /// <summary>Null for anything that is not a clothing or accessory model.</summary>
    public static WornPiece? Read(string source, string gamePath, string modFolder, string inclusionsFolder, IReadOnlySet<string> excluded)
    {
        if (Parse(gamePath) is not var (slot, item, set))
            return null;
        var included = Inside(source, inclusionsFolder);
        var ours = included || Inside(source, modFolder);
        var kind = set == 0 ? PieceKind.Unworn
            : !ours && !source.Replace('\\', '/').Equals(gamePath, StringComparison.OrdinalIgnoreCase) ? PieceKind.Modded
            : excluded.Contains(item) ? PieceKind.Excluded
            : ours ? PieceKind.Smoothed : PieceKind.Original;
        return new WornPiece(slot, item, gamePath, source, kind, included);
    }

    private static bool Inside(string file, string folder)
        => file.Replace('\\', '/').Contains(folder.Replace('\\', '/').TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The redirects to have in place. Ones already there are kept, so putting an item back on needs no redraw, unless
    /// <paramref name="drop"/> says they no longer apply. Returns null when nothing has to change.
    /// </summary>
    public static Dictionary<string, string>? NewRedirects(IReadOnlyDictionary<string, string> active,
        IReadOnlyDictionary<string, string> wanted, Func<string, string, bool> drop)
    {
        var next = active.Where(p => !drop(p.Key, p.Value)).ToDictionary(p => p.Key, p => p.Value);
        var changed = next.Count != active.Count;
        foreach (var (gamePath, file) in wanted)
            if (!next.TryGetValue(gamePath, out var now) || now != file)
            {
                next[gamePath] = file;
                changed = true;
            }
        return changed ? next : null;
    }

    /// <summary>A short mark for one version of a modded model file, so an updated file is smoothed afresh.</summary>
    public static string SourceStamp(string path, long length, long written)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{path}|{length}|{written}"))))[..12];

    /// <summary>The folder name for saved models. The game remembers files by path, so anything that changes a model changes this.</summary>
    public static string CacheKey(string gameVersion, BoostOptions options)
        => FormattableString.Invariant(
            $"v{SmootherVersion}-{string.Concat(gameVersion.Where(char.IsAsciiLetterOrDigit))}-s{(int)MathF.Round(options.Strength * 100)}-c{(int)MathF.Round(options.CreaseDegrees)}");
}

using Dalamud.Configuration;

namespace PolyBoostXIV;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public float Strength { get; set; } = 1f;
    public float CreaseDegrees { get; set; } = 50f;
    public bool WaitForCombat { get; set; } = true;

    /// <summary>Collections the mod has been turned on in.</summary>
    public HashSet<Guid> EnabledIn { get; set; } = [];

    /// <summary>Set while the mod is turned off by the plugin, so it gets turned back on.</summary>
    public bool Suspended { get; set; }

    /// <summary>Raised to rebuild models under new paths, which the game has not cached.</summary>
    public int Generation { get; set; }

    /// <summary>Item key (like e0051_top) to the name shown in the list.</summary>
    public Dictionary<string, string> Excluded { get; set; } = [];
}

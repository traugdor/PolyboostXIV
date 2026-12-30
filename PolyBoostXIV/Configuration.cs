using Dalamud.Configuration;

namespace PolyBoostXIV;

/// <summary>One item's own slider values.</summary>
public sealed class ItemSettings
{
    public float Strength { get; set; } = 1f;
    public float CreaseDegrees { get; set; } = 50f;
}

/// <summary>A modded item the user chose to have smoothed.</summary>
public sealed class Inclusion
{
    public string Name { get; set; } = "";
    public string Slot { get; set; } = "";
    public string Mod { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public float Strength { get; set; } = 1f;
    public float CreaseDegrees { get; set; } = 50f;
    public bool WaitForCombat { get; set; } = true;
    public bool Accessories { get; set; } = true;

    /// <summary>Collections the mod has been turned on in.</summary>
    public HashSet<Guid> EnabledIn { get; set; } = [];

    /// <summary>Collections the inclusions mod has been turned on in.</summary>
    public HashSet<Guid> IncludedIn { get; set; } = [];

    /// <summary>Set while the mods are turned off by the plugin, so they get turned back on.</summary>
    public bool Suspended { get; set; }

    /// <summary>Raised to rebuild models under new paths, which the game has not cached.</summary>
    public int Generation { get; set; }

    /// <summary>Item key (like e0051_top) to the name shown in the list.</summary>
    public Dictionary<string, string> Excluded { get; set; } = [];

    /// <summary>Item key to its own settings. Items not listed use the global ones.</summary>
    public Dictionary<string, ItemSettings> Items { get; set; } = [];

    /// <summary>Item key to a modded item to smooth.</summary>
    public Dictionary<string, Inclusion> Included { get; set; } = [];
}

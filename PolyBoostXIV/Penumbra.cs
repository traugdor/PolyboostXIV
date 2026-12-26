using Dalamud.Plugin;

namespace PolyBoostXIV;

/// <summary>The few Penumbra IPC calls needed. Call these on the framework thread.</summary>
internal sealed class Penumbra(IDalamudPluginInterface pi)
{
    /// <summary>Low, so any mod of the user's that replaces the same model wins.</summary>
    private const int Priority = -99;

    public bool ModsEnabled() => pi.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc();

    public Dictionary<string, HashSet<string>>? PlayerResources()
        => pi.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5")
            .InvokeFunc([0]) is [{ } found, ..] ? found : null;

    public Guid PlayerCollection()
        => pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0).Item3.Item1;

    public string ModDirectory() => pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();

    /// <summary>Has Penumbra read the mod folder again, adding it first if it is new.</summary>
    public void Load(string folderName)
    {
        if (pi.GetIpcSubscriber<string, string, int>("Penumbra.ReloadMod.V5").InvokeFunc(folderName, "") is 0 or 1)
            return;
        var code = pi.GetIpcSubscriber<string, int>("Penumbra.AddMod.V5").InvokeFunc(folderName);
        if (code is not (0 or 1))
            throw new InvalidOperationException($"Penumbra could not add the mod (code {code}).");
    }

    public void SetEnabled(Guid collection, string folderName, bool enabled)
    {
        var code = pi.GetIpcSubscriber<Guid, string, string, bool, int>("Penumbra.TrySetMod.V5").InvokeFunc(collection, folderName, "", enabled);
        if (code is not (0 or 1))
            throw new InvalidOperationException($"Penumbra could not turn the mod {(enabled ? "on" : "off")} (code {code}).");
        if (enabled)
            pi.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.TrySetModPriority.V5").InvokeFunc(collection, folderName, "", Priority);
    }

    public void RedrawPlayer()
        => pi.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5").InvokeAction(0, 0);
}

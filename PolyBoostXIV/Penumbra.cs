using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace PolyBoostXIV;

/// <summary>The few Penumbra IPC calls needed. Call these on the framework thread.</summary>
internal sealed class Penumbra : IDisposable
{
    private readonly IDalamudPluginInterface pi;
    private readonly ICallGateSubscriber<int, Guid, string, bool, object?> settingChanged;

    public Penumbra(IDalamudPluginInterface pi)
    {
        this.pi = pi;
        settingChanged = pi.GetIpcSubscriber<int, Guid, string, bool, object?>("Penumbra.ModSettingChanged.V5");
        settingChanged.Subscribe(OnSettingChanged);
    }

    /// <summary>Kind of change, collection and mod folder name. The kinds are Penumbra's ModSettingChange.</summary>
    public event Action<int, Guid, string>? SettingChanged;

    private void OnSettingChanged(int change, Guid collection, string mod, bool inherited) => SettingChanged?.Invoke(change, collection, mod);

    public void Dispose() => settingChanged.Unsubscribe(OnSettingChanged);

    public bool ModsEnabled() => pi.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc();

    public Dictionary<string, HashSet<string>>? PlayerResources()
        => pi.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5")
            .InvokeFunc([0]) is [{ } found, ..] ? found : null;

    public Guid PlayerCollection()
        => pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0).Item3.Item1;

    /// <summary>
    /// The enabled mods of a collection with their priorities and chosen options, leaving out <paramref name="ignore"/>,
    /// as one string. It differs only when what the mods supply may differ.
    /// </summary>
    public string SettingsMark(Guid collection, params string[] ignore)
    {
        var (_, mods) = pi.GetIpcSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool, int, Dictionary<string, List<string>>, bool, bool)>?)>(
            "Penumbra.GetAllModSettings").InvokeFunc(collection, false, false, 0);
        if (mods == null)
            return "";
        return string.Join('\n', mods.Where(m => m.Value.Item1 && !ignore.Contains(m.Key)).OrderBy(m => m.Key, StringComparer.Ordinal)
            .Select(m => $"{m.Key}|{m.Value.Item2}|" + string.Join(';', m.Value.Item3.OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => $"{g.Key}={string.Join(',', g.Value)}"))));
    }

    public string ModDirectory() => pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();

    /// <summary>Has Penumbra read the mod folder again, adding it first if it is new.</summary>
    public void Load(string folderName)
    {
        try
        {
            if (pi.GetIpcSubscriber<string, string, int>("Penumbra.ReloadMod.V5").InvokeFunc(folderName, "") is 0 or 1)
                return;
        }
        catch (Exception e)
        {
            throw new InvalidOperationException(
                $"Penumbra failed while reloading {folderName}. Delete that mod in Penumbra, then press Smooth again.", e);
        }
        var code = pi.GetIpcSubscriber<string, int>("Penumbra.AddMod.V5").InvokeFunc(folderName);
        if (code is not (0 or 1))
            throw new InvalidOperationException($"Penumbra could not add the mod (code {code}).");
    }

    public void SetEnabled(Guid collection, string folderName, bool enabled, int priority)
    {
        var code = pi.GetIpcSubscriber<Guid, string, string, bool, int>("Penumbra.TrySetMod.V5").InvokeFunc(collection, folderName, "", enabled);
        if (code is not (0 or 1))
            throw new InvalidOperationException($"Penumbra could not turn the mod {(enabled ? "on" : "off")} (code {code}).");
        if (enabled)
            pi.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.TrySetModPriority.V5").InvokeFunc(collection, folderName, "", priority);
    }

    public void RedrawPlayer()
        => pi.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5").InvokeAction(0, 0);
}

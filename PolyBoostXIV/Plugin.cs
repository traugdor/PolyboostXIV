using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace PolyBoostXIV;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/polyboost";

    [PluginService] private static IDalamudPluginInterface PluginInterface { get; set; } = null!;
    [PluginService] private static ICommandManager Commands { get; set; } = null!;
    [PluginService] private static IChatGui Chat { get; set; } = null!;
    [PluginService] private static IDataManager Data { get; set; } = null!;
    [PluginService] private static IFramework Framework { get; set; } = null!;
    [PluginService] private static ICondition Condition { get; set; } = null!;
    [PluginService] private static IObjectTable Objects { get; set; } = null!;
    [PluginService] private static ITextureProvider Textures { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;

    private readonly Configuration config;
    private readonly Penumbra penumbra;
    private readonly Engine engine;
    private readonly WindowSystem windows = new("PolyBoostXIV");
    private readonly MainWindow window;

    public Plugin()
    {
        config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        penumbra = new Penumbra(PluginInterface);
        engine = new Engine(config, penumbra, Data, Framework, Condition, Objects, Log, Save);
        window = new MainWindow(config, engine, PluginInterface.UiBuilder, Textures, Save, () => Commands.ProcessCommand("/penumbra"));
        windows.AddWindow(window);

        Commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open PolyBoostXIV. Also: on, off, compare (switch between original and smoothed).",
        });
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += Open;
        PluginInterface.UiBuilder.OpenConfigUi += Open;
    }

    private void Save() => PluginInterface.SavePluginConfig(config);

    private void Open() => window.IsOpen = true;

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "":
                Open();
                break;
            case "on" or "off":
                config.Enabled = arguments.Trim().Equals("on", StringComparison.OrdinalIgnoreCase);
                Save();
                engine.SetShowOriginal(false);
                break;
            case "compare":
                if (config.Enabled)
                    engine.SetShowOriginal(!engine.ShowOriginal);
                else
                    Chat.Print("PolyBoostXIV is off. Turn it on with /polyboost on.");
                break;
            default:
                Chat.Print("Use /polyboost, /polyboost on, /polyboost off or /polyboost compare.");
                break;
        }
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= Open;
        PluginInterface.UiBuilder.OpenConfigUi -= Open;
        Commands.RemoveHandler(Command);
        windows.RemoveAllWindows();
        engine.Dispose();
        penumbra.Dispose();
    }
}

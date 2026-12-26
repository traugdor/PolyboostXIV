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
    [PluginService] private static IDataManager Data { get; set; } = null!;
    [PluginService] private static IFramework Framework { get; set; } = null!;
    [PluginService] private static ICondition Condition { get; set; } = null!;
    [PluginService] private static IObjectTable Objects { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;

    private readonly Engine engine;
    private readonly WindowSystem windows = new("PolyBoostXIV");
    private readonly MainWindow window;

    public Plugin()
    {
        var config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        engine = new Engine(config, new Penumbra(PluginInterface), Data, Framework, Condition, Objects, Log,
            () => PluginInterface.SavePluginConfig(config));
        window = new MainWindow(config, engine, () => PluginInterface.SavePluginConfig(config),
            () => Commands.ProcessCommand("/penumbra"));
        windows.AddWindow(window);

        Commands.AddHandler(Command, new CommandInfo((_, _) => Open()) { HelpMessage = "Open PolyBoostXIV." });
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += Open;
        PluginInterface.UiBuilder.OpenConfigUi += Open;
    }

    private void Open() => window.IsOpen = true;

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= Open;
        PluginInterface.UiBuilder.OpenConfigUi -= Open;
        Commands.RemoveHandler(Command);
        windows.RemoveAllWindows();
        engine.Dispose();
    }
}

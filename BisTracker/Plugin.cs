using BisTracker.Services;
using BisTracker.Windows;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace BisTracker;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/bis";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IGameInventory GameInventory { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    public Configuration Configuration { get; }
    public GearService Gear { get; } = new();
    public FlagSync Flags { get; }

    public readonly WindowSystem WindowSystem = new("BisTracker");
    public MainWindow MainWindow { get; }
    public ImportPanel ImportPanel { get; }

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Configuration.CombineDuplicateJobs())
            Configuration.Save();
        Gear.Upgrades.StartBuilding();
        Flags = new FlagSync(this, new GlamourSnapshotIpc());

        MainWindow = new MainWindow(this);
        ImportPanel = new ImportPanel(this);
        WindowSystem.AddWindow(MainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle the BiS Tracker window. \"/bis import\" opens the import window.",
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += MainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += MainWindow.Toggle;
    }

    public void Dispose()
    {
        Flags.Dispose();
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= MainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= MainWindow.Toggle;

        WindowSystem.RemoveAllWindows();
        CommandManager.RemoveHandler(CommandName);
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("import", System.StringComparison.OrdinalIgnoreCase))
            ImportPanel.Open(string.Empty);
        else
            MainWindow.Toggle();
    }
}

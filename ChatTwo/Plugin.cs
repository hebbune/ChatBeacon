using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using ChatTwo.Http;
using ChatTwo.Ipc;
using ChatTwo.Resources;
using ChatTwo.Ui;
using ChatTwo.Ui.ChatLog;
using ChatTwo.Util;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using FFXIVClientStructs.FFXIV.Client.Enums;

namespace ChatTwo;

// ReSharper disable once ClassNeverInstantiated.Global
public sealed class Plugin : IDalamudPlugin
{
    public const string PluginName = "ChatBeacon";
    internal readonly BeaconSocial Social = new();
    internal readonly BeaconPerformance Performance = new();

    [PluginService] public static IPluginLog Log { get; private set; } = null!;
    [PluginService] public static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] public static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static ICondition Condition { get; private set; } = null!;
    [PluginService] public static IDataManager DataManager { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IKeyState KeyState { get; private set; } = null!;
    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] public static IPartyList PartyList { get; private set; } = null!;
    [PluginService] public static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] public static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider GameInteropProvider { get; private set; } = null!;
    [PluginService] public static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] public static INotificationManager Notification { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] public static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] public static ISeStringEvaluator Evaluator { get; private set; } = null!;

    public static Configuration Config = null!;
    public static FileDialogManager FileDialogManager { get; private set; } = null!;

    public readonly WindowSystem WindowSystem = new(PluginName);
    public SettingsWindow SettingsWindow { get; }
    internal BeaconSearch Search { get; }
    internal BeaconArchiveWindow Archive { get; }
    public ChatLog ChatLog { get; }
    public DbViewer DbViewer { get; }
    public InputPreview InputPreview { get; }
    public CommandHelpWindow CommandHelpWindow { get; }
    public SeStringDebugger SeStringDebugger { get; }
    public DebuggerWindow DebuggerWindow { get; }

    public Commands Commands { get; }
    public GameFunctions.GameFunctions Functions { get; }
    public MessageManager MessageManager { get; }
    public IpcManager Ipc { get; }
    public ExtraChat ExtraChat { get; }
    public TypingIpc TypingIpc { get; }
    public FontManager FontManager { get; }

    public readonly ServerCore ServerCore;

    public int DeferredSaveFrames = -1;
    private bool initialized;

    public DateTime GameStarted { get; }

    public Vector4 DefaultText = Vector4.Zero;

    // Tab management needs to happen outside the chatlog window class for access reasons
    public int LastTab { get; set; }
    public int? WantedTab { get; set; }
    public Tab CurrentTab
    {
        get
        {
            var i = LastTab;
            return i > -1 && i < Config.Tabs.Count ? Config.Tabs[i] : new Tab();
        }
    }

    public Plugin()
    {
        try
        {
            GameStarted = Process.GetCurrentProcess().StartTime.ToUniversalTime();

            Config = Interface.GetPluginConfig() as Configuration ?? new Configuration();

            if (!Config.BeaconInlineLayoutMigrated)
            {
                Config.BeaconStacked = false;
                Config.BeaconInlineLayoutMigrated = true;
                DeferredSaveFrames = 60;
            }

            if (!Config.BeaconHistoryDefaultsMigrated)
            {
                Config.LoadPreviousSession = true;
                Config.FilterIncludePreviousSessions = true;
                Config.BeaconHistoryDefaultsMigrated = true;
                DeferredSaveFrames = 60;
            }

            if (Config.Tabs.Count == 0)
                BeaconSocial.CreateDefaultTabs(Config);

            if (!Config.BeaconGroupInputDefaultsMigrated)
            {
                BeaconSocial.MigrateGroupInputDefaults(Config);
                Config.BeaconGroupInputDefaultsMigrated = true;
                DeferredSaveFrames = 60;
            }

            LanguageChanged(Interface.UiLanguage);
            ImGuiUtil.Initialize(this);

            FileDialogManager = new FileDialogManager();

            // This is called by followup functions if the player is already logged in
            ServerCore = new ServerCore(this);

            Commands = new Commands();
            Functions = new GameFunctions.GameFunctions(this);
            Ipc = new IpcManager();
            TypingIpc = new TypingIpc(this);
            ExtraChat = new ExtraChat();
            FontManager = new FontManager();

            MessageManager = new MessageManager(this); // Does it require UI?

            ChatLog = new ChatLog(this);
            SettingsWindow = new SettingsWindow(this);
            Search = new BeaconSearch(this) { Size = new Vector2(560, 430), SizeCondition = ImGuiCond.FirstUseEver };
            Commands.Register("/cbsearch", "Search current chat tab.").Execute += (_, _) => Search.Toggle();
            Archive = new BeaconArchiveWindow(this) { Size = new Vector2(760, 520), SizeCondition = ImGuiCond.FirstUseEver };
            Commands.Register("/cbconversations", "Search saved private conversations.").Execute += (_, _) => Archive.Toggle();
            DbViewer = new DbViewer(this);
            InputPreview = new InputPreview(ChatLog.InputHandler);
            CommandHelpWindow = new CommandHelpWindow(ChatLog);
            SeStringDebugger = new SeStringDebugger(this);
            DebuggerWindow = new DebuggerWindow(this);

            WindowSystem.AddWindow(ChatLog);
            WindowSystem.AddWindow(SettingsWindow);
            WindowSystem.AddWindow(Search);
            WindowSystem.AddWindow(Archive);
            WindowSystem.AddWindow(DbViewer);
            WindowSystem.AddWindow(InputPreview);
            WindowSystem.AddWindow(CommandHelpWindow);
            WindowSystem.AddWindow(SeStringDebugger);
            WindowSystem.AddWindow(DebuggerWindow);

            FontManager.BuildFonts();

            Interface.UiBuilder.DisableCutsceneUiHide = true;
            Interface.UiBuilder.DisableGposeUiHide = true;
            // Handle the per-plugin game UI setting ourselves, independent of Dalamud's global preference.
            Interface.UiBuilder.DisableUserUiHide = true;

            // let all the other components register, then initialize commands
            Commands.Initialise();

            // MessageManager restores history on the first logged-in framework update with a valid receiver ID.

            Framework.Update += FrameworkUpdate;
            Interface.UiBuilder.Draw += Draw;
            Interface.UiBuilder.OpenMainUi += OpenMainUi;
            Interface.LanguageChanged += LanguageChanged;

            if (Config.ShowEmotes)
                Task.Run(EmoteCache.LoadData);

            #if !DEBUG
            // Avoid 300ms hitch when sending first message by preloading the
            // auto-translate cache. Don't do this in debug because it makes
            // profiling difficult.
            AutoTranslate.PreloadCache();
            #endif

            initialized = true;
            // Automatically start the webserver if requested
            if (Config is { WebinterfaceEnabled: true, WebinterfaceAutoStart: true })
            {
                Task.Run(() =>
                {
                    ServerCore.Start();
                    ServerCore.Run();
                });
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Plugin load threw an error, turning off plugin");
            Dispose();

            // Re-throw the exception to fail the plugin load.
            throw;
        }
    }

    // Suppressing this warning because Dispose() is called in Plugin() if the
    // load fails, so some values may not be initialized.
    [SuppressMessage("ReSharper", "ConditionalAccessQualifierIsNonNullableAccordingToAPIContract")]
    public void Dispose()
    {
        Interface.LanguageChanged -= LanguageChanged;
        Interface.UiBuilder.Draw -= Draw;
        Interface.UiBuilder.OpenMainUi -= OpenMainUi;
        Framework.Update -= FrameworkUpdate;
        if (initialized && DeferredSaveFrames >= 0)
            FlushDeferredConfigSave();
        Social.Dispose();
        GameFunctions.GameFunctions.SetChatInteractable(true);

        WindowSystem?.RemoveAllWindows();
        Archive?.Dispose();
        ChatLog?.Dispose();
        DbViewer?.Dispose();
        InputPreview?.Dispose();
        SettingsWindow?.Dispose();
        DebuggerWindow?.Dispose();
        SeStringDebugger?.Dispose();

        TypingIpc?.Dispose();
        ExtraChat?.Dispose();
        Ipc?.Dispose();
        MessageManager?.DisposeAsync().AsTask().Wait();
        Functions?.Dispose();
        Commands?.Dispose();

        EmoteCache.Dispose();
        ServerCore?.DisposeAsync().AsTask().Wait();
    }

    private void OpenMainUi()
    {
        ChatLog.IsOpen = true;
        // Undo only a manual hide; normal combat/cutscene/loading rules still apply.
        if (ChatLog.CurrentHideState == ChatTwo.GameFunctions.Types.HideState.User)
            ChatLog.CurrentHideState = ChatTwo.GameFunctions.Types.HideState.None;
    }

    private long lastSlowDrawReport;

    private void Draw()
    {
        long drawStart = Stopwatch.GetTimestamp();
        Performance.Context.BeginDraw(drawStart);
        EmoteCache.Maintain();
        FontManager.RebuildIfRequested();
        ChatLog.BeginFrame();
        long fontEnd = Stopwatch.GetTimestamp();
        long prepEnd = fontEnd;
        long windowEnd = fontEnd;

        if ((Config.HideWhenUiHidden && GameGui.GameUiHidden) ||
            (Config.HideInLoadingScreens && Condition[ConditionFlag.BetweenAreas]))
        {
            ChatLog.FinalizeFrame();
            TypingIpc.Update();
            return;
        }

        ChatLog.IsHidden = HideStateHelper.HideStateCheck(ChatLog, Config.HideInBattle, Config.HideDuringCutscenes, Config.HideWhenNotLoggedIn, ChatLog.InputHandler.Activate);

        DefaultText = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];

        using (FontManager.InterfaceFont.Push())
            {
                using var theme = new BeaconTheme(Config);
                try { MessageManager.DrainTellPopouts(); }
                catch (Exception ex) { Log.Error(ex, "Could not open automatic tell window"); }
                ChatLog.AddPopOutsToDraw();
                prepEnd = Stopwatch.GetTimestamp();
                WindowSystem.Draw();
                windowEnd = Stopwatch.GetTimestamp();
            }

        ChatLog.FinalizeFrame();
        TypingIpc.Update();

        FileDialogManager.Draw();
        long drawEnd = Stopwatch.GetTimestamp();
        Performance.Context.EndDraw(drawStart, drawEnd);
        double totalMs = Stopwatch.GetElapsedTime(drawStart, drawEnd).TotalMilliseconds;
        if (Performance.IsCapturing)
            Performance.Record(drawStart, fontEnd, prepEnd, windowEnd, totalMs);
        long now = Environment.TickCount64;
        if (totalMs >= 100 && (lastSlowDrawReport == 0 || now - lastSlowDrawReport >= 10000))
        {
            lastSlowDrawReport = now;
            Log.Warning($"ChatBeacon slow draw: total={totalMs:F1}ms, fonts={Stopwatch.GetElapsedTime(drawStart, fontEnd).TotalMilliseconds:F1}ms, preparation={Stopwatch.GetElapsedTime(fontEnd, prepEnd).TotalMilliseconds:F1}ms, windows={Stopwatch.GetElapsedTime(prepEnd, windowEnd).TotalMilliseconds:F1}ms");
        }
    }

    public void SaveConfig()
    {
        Interface.SavePluginConfig(Config);
    }

    private void FlushDeferredConfigSave()
    {
        DeferredSaveFrames = -1;
        long start = Stopwatch.GetTimestamp();
        try { SaveConfig(); }
        catch (Exception ex) { Log.Error(ex, "Could not save deferred ChatBeacon configuration."); }
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (elapsed >= 8)
            Log.Warning($"ChatBeacon deferred configuration save took {elapsed:F2} ms.");
    }

    public void LanguageChanged(string langCode)
    {
        var info = Config.LanguageOverride is LanguageOverride.None
            ? new CultureInfo(langCode)
            : new CultureInfo(Config.LanguageOverride.Code());

        Language.Culture = info;
    }

    private static readonly string[] ChatAddonNames =
    [
        "ChatLog",
        "ChatLogPanel_0",
        "ChatLogPanel_1",
        "ChatLogPanel_2",
        "ChatLogPanel_3",
    ];

    private void FrameworkUpdate(IFramework framework)
    {
        Functions.Chat.EnsureInitialChannel();
        Social.Update();
        if (DeferredSaveFrames >= 0 && DeferredSaveFrames-- == 0)
            FlushDeferredConfigSave();

        if (!Config.HideChat)
            return;

        foreach (var name in ChatAddonNames)
            if (GameFunctions.GameFunctions.IsAddonInteractable(name))
                GameFunctions.GameFunctions.SetAddonInteractable(name, false);
    }

    public static bool InBattle => Condition[ConditionFlag.InCombat];
    public static bool GposeActive => Condition[ConditionFlag.WatchingCutscene];
    public static bool CutsceneActive => Condition[ConditionFlag.OccupiedInCutSceneEvent] || Condition[ConditionFlag.WatchingCutscene78];
    public static bool InKeyboundBrawler => Sheets.TerritorySheet.TryGetRow(ClientState.TerritoryType, out var territoryType) && territoryType.TerritoryIntendedUse.RowId == (uint)TerritoryIntendedUse.KeyboundBrawler;
}

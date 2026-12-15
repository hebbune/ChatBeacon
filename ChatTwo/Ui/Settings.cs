using System.Numerics;
using ChatTwo.Resources;
using ChatTwo.Ui.SettingsTabs;
using ChatTwo.Util;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using Dalamud.Bindings.ImGui;

namespace ChatTwo.Ui;

public sealed class SettingsWindow : Window
{
    private readonly Plugin Plugin;

    private Configuration Mutable { get; }
    private List<ISettingsTab> Tabs { get; }
    private int CurrentTab;
    private string SectionSearch = "";
    private float? SplitMouseX;

    public SettingsWindow(Plugin plugin) : base($"{Language.Settings_Title.Format(Plugin.PluginName)}###chatbeacon-settings")
    {
        Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(620, 520),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        Size = new Vector2(900, 670);
        Plugin = plugin;
        Mutable = new Configuration();

        Tabs =
        [
            new BeaconPage(Mutable, Plugin, 0),
            new BeaconPage(Mutable, Plugin, 1),
            new BeaconPage(Mutable, Plugin, 3),
            new BeaconPage(Mutable, Plugin, 4),
            new BeaconPage(Mutable, Plugin, 5),
            new BeaconPage(Mutable, Plugin, 6),
            new BeaconPage(Mutable, Plugin, 7),
            new BeaconPage(Mutable, Plugin, 8),
            new BeaconPage(Mutable, Plugin, 2),
            new BeaconPage(Mutable, Plugin, 9),
            new BeaconPage(Mutable, Plugin, 10),
            new Display(Mutable),
            new ChatLogConfig(Plugin, Mutable),
            new Emote(Plugin, Mutable),
            new Preview(Mutable),
            new Fonts(Mutable),
            new ChatColours(Plugin, Mutable),
            new Tabs(Plugin, Mutable),
            new Database(Plugin, Mutable),
            new Webinterface(Plugin, Mutable),
            new Miscellaneous(Mutable),
            new PerformancePage(Plugin),
            new Changelog(Mutable),
            new About()
        ];

        RespectCloseHotkey = false;
        DisableWindowSounds = true;

        Initialise();

        Plugin.Commands.Register("/chatbeacon", "Open ChatBeacon settings.").Execute += Command;
        Plugin.Interface.UiBuilder.OpenConfigUi += Toggle;
    }

    public void Dispose()
    {
        Plugin.Interface.UiBuilder.OpenConfigUi -= Toggle;
        Plugin.Commands.Register("/chatbeacon").Execute -= Command;
    }

    private void Command(string command, string args)
    {
        if (string.IsNullOrWhiteSpace(args))
            Toggle();
    }

    private void Initialise()
    {
        Mutable.UpdateFrom(Plugin.Config, false);
    }

    // A quick toggle can be used while the settings editor is open.
    // Update only this field so saving cannot undo it or discard other edits.
    internal void SyncChatMovement(bool canMove)
    {
        if (IsOpen) Mutable.CanMove = canMove;
    }

    // Invoked on the UI thread before drawing windows. Preserve unrelated
    // unsaved settings, including tab edits and ordering.
    internal void SyncLiveTabWindow(Tab live, bool created)
    {
        if (!IsOpen || !Plugin.Config.Tabs.Contains(live)) return;
        var editable = Mutable.Tabs.FirstOrDefault(t => t.Identifier == live.Identifier);
        if (editable == null)
        {
            // Existing tabs removed explicitly in the editor stay removed.
            if (created) Mutable.Tabs.Add(live.Clone());
            return;
        }
        // A live open/dock/close action wins for window state only.
        editable.PopOut = live.PopOut;
        if (live.BeaconConversation)
        {
            editable.BeaconKeepConversationDocked = live.BeaconKeepConversationDocked;
            if (live.PopOut && live.SupportsInput) editable.SupportsInput = true;
        }
    }

    public override void Draw()
    {
        if (ImGui.IsWindowAppearing())
        {
            SplitMouseX = null;
            Initialise();
        }

        ImGui.TextColored(Mutable.BeaconAccent, $"CHATBEACON   /   {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "unknown"}");
        ImGui.TextDisabled("Professional yapper equipment.");
        ImGui.Separator();
        var scale = Math.Max(0.5f, ImGuiHelpers.GlobalScale);
        var available = ImGui.GetContentRegionAvail();
        var splitter = 10f * scale;
        var height = Math.Max(50f, available.Y - ImGui.GetFrameHeightWithSpacing() - 16f * scale);
        // Preserve space for the settings pane when the parent window is narrow.
        var maxWidth = Math.Max(1f, Math.Min(600f * scale,
            available.X - splitter - Math.Min(320f * scale, available.X * .55f)));
        var minWidth = Math.Min(135f * scale, maxWidth);
        var preferred = float.IsFinite(Mutable.BeaconSettingsSidebarWidth) ? Mutable.BeaconSettingsSidebarWidth : 225f;
        var navWidth = Math.Clamp(preferred * scale, minWidth, maxWidth);
        var changed = false;
        using (var nav = ImRaii.Child("##beacon-nav", new Vector2(navWidth, height)))
        {
            if (nav.Success)
            {
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##page-search", "Find a section...", ref SectionSearch, 80);
                ImGui.Separator();
                string? lastGroup = null;
                var search = SectionSearch.Trim();
                for (var i = 0; i < Tabs.Count; i++)
                {
                    var name = Tabs[i].Name.Split("###")[0];
                    if (search.Length > 0 && !name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                        !(Tabs[i] is BeaconPage beacon && beacon.SearchKeywords.Contains(search, StringComparison.OrdinalIgnoreCase)) &&
                        !(Tabs[i] is PerformancePage && PerformancePage.SearchKeywords.Contains(search, StringComparison.OrdinalIgnoreCase))) continue;
                    string group = i switch
                    {
                        0 => "BEACON",
                        <= 6 => "APPEARANCE",
                        <= 10 => "MESSAGING & ALERTS",
                        <= 17 => "ADVANCED CHAT",
                        <= 21 => "STORAGE & TOOLS",
                        _ => "ABOUT"
                    };
                    if (group != lastGroup)
                    {
                        ImGui.Spacing();
                        ImGui.TextDisabled(group);
                        lastGroup = group;
                    }
                    var fits = ImGui.CalcTextSize(name).X <= ImGui.GetContentRegionAvail().X;
                    if (ImGui.Selectable($"{name}###beacon-page-{i}", CurrentTab == i))
                    { CurrentTab = i; changed = true; }
                    if (!fits && ImGui.IsItemHovered()) ImGuiUtil.Tooltip(name);
                }
            }
        }
        ImGui.SameLine(0, 0);
        ImGui.InvisibleButton("##beacon-settings-splitter", new Vector2(splitter, height));
        var active = ImGui.IsItemActive();
        var hovered = ImGui.IsItemHovered();
        var lo = ImGui.GetItemRectMin();
        var hi = ImGui.GetItemRectMax();
        var x = (lo.X + hi.X) * .5f;
        var accent = Mutable.BeaconAccent with { W = active || hovered ? 1f : .35f };
        ImGui.GetWindowDrawList().AddLine(new Vector2(x, lo.Y + 2), new Vector2(x, hi.Y - 2),
            ImGui.ColorConvertFloat4ToU32(accent), active || hovered ? 2f : 1f);
        // The divider already highlights on hover and remains draggable without a cursor override.
        if (hovered && !active) ImGuiUtil.Tooltip("Drag left or right to resize the settings sidebar. Its width is saved automatically.");
        if (active)
        {
            var mouse = ImGui.GetMousePos().X;
            if (SplitMouseX is { } previous && float.IsFinite(mouse) && mouse != previous)
            {
                var width = Math.Clamp(navWidth + mouse - previous, minWidth, maxWidth) / scale;
                Mutable.BeaconSettingsSidebarWidth = Plugin.Config.BeaconSettingsSidebarWidth = width;
                Plugin.DeferredSaveFrames = 60;
            }
            SplitMouseX = mouse;
        }
        else SplitMouseX = null;

        ImGui.SameLine(0, 0);
        using (var child = ImRaii.Child("##beacon-settings-content", new Vector2(-1, height)))
        {
            if (child.Success)
            {
                if (changed) ImGui.SetScrollY(0f);
                ImGui.TextColored(Mutable.BeaconAccent, Tabs[CurrentTab].Name.Split("###")[0]);
                ImGui.Separator();
                ImGui.Spacing();
                Tabs[CurrentTab].Draw(changed);
            }
        }

        ImGui.Separator();

        var save = ImGui.Button(Language.Settings_Save);

        ImGui.SameLine();

        if (ImGui.Button(Language.Settings_SaveAndClose)) {
            save = true;
            IsOpen = false;
        }

        ImGui.SameLine();

        if (ImGui.Button(Language.Settings_Discard)) {
            IsOpen = false;
        }

        if (!save)
            return;

        // calculate all conditions before updating config
        var hideChanged = !Mutable.HideChat && Mutable.HideChat != Plugin.Config.HideChat;
        var languageChanged = Mutable.LanguageOverride != Plugin.Config.LanguageOverride;
        var fontChanged = Mutable.GlobalFontV2 != Plugin.Config.GlobalFontV2
                          || Mutable.JapaneseFontV2 != Plugin.Config.JapaneseFontV2
                          || Mutable.ItalicFontV2 != Plugin.Config.ItalicFontV2
                          || Mutable.ExtraGlyphRanges != Plugin.Config.ExtraGlyphRanges;
        var fontSizeChanged = Math.Abs(Mutable.SymbolsFontSizeV2 - Plugin.Config.SymbolsFontSizeV2) > 0.001
                          || Math.Abs(Mutable.FontSizeV2 - Plugin.Config.FontSizeV2) > 0.001
                          || Math.Abs(Mutable.BeaconInterfaceFontSize - Plugin.Config.BeaconInterfaceFontSize) > 0.001
                          || Math.Abs(Mutable.BeaconPmFontSize - Plugin.Config.BeaconPmFontSize) > 0.001
                          || Mutable.BeaconMessengerHeaderPercent != Plugin.Config.BeaconMessengerHeaderPercent
                          || Mutable.BeaconMessengerNamesAbove != Plugin.Config.BeaconMessengerNamesAbove
                          || Mutable.BeaconSeparatePmFontSize != Plugin.Config.BeaconSeparatePmFontSize
                          || Mutable.FontsEnabled != Plugin.Config.FontsEnabled;
        var italicStateChanged = Mutable.ItalicEnabled != Plugin.Config.ItalicEnabled;

        Plugin.Config.UpdateFrom(Mutable, true);

        // save after 60 frames have passed, which should hopefully not
        // commit any changes that cause a crash
        Plugin.DeferredSaveFrames = 60;
        Plugin.MessageManager.ClearAllTabs();
        Plugin.MessageManager.FilterAllTabsAsync();

        if (fontChanged || fontSizeChanged || italicStateChanged)
            Plugin.FontManager.RebuildPending = true;

        if (languageChanged)
            Plugin.LanguageChanged(Plugin.Interface.UiLanguage);

        if (hideChanged)
            GameFunctions.GameFunctions.SetChatInteractable(true);

        if (Plugin.Config.ShowEmotes)
            Task.Run(EmoteCache.LoadData);

        Initialise();
    }
}

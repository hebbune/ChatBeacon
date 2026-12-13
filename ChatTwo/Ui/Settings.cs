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
    private int LastDrawnPage = -1;
    private string SectionSearch = "";
    private float? SplitMouseX;
    private readonly QuickSettings Quick;
    private readonly SettingsMotion Motion = new();
    private readonly HashSet<string> ExpandedGroups = new(StringComparer.Ordinal) { "Appearance" };

    private static readonly (string Name, int[] Pages)[] Groups =
    [
        ("Appearance", [1, 2, 4, 5, 15, 16]),
        ("Private messages", [7]),
        ("Notifications & sounds", [8, 9, 10]),
        ("Social features", [6]),
        ("Emotes", [13]),
        ("History & privacy", [18, 11]),
        ("Advanced", [3, 12, 14, 17, 19, 20, 21]),
        ("About", [22, 23, 24])
    ];

    internal static string PageLabel(int page) => page switch
    {
        0 => "Quick Setup", 1 => "Chat layout", 2 => "Sender names & worlds",
        3 => "Channel layouts", 4 => "Message bubbles", 5 => "Themes & colors",
        6 => "Friend & sync tags", 7 => "Private messages", 8 => "Alerts & unread highlights",
        9 => "Channel sounds", 10 => "Personal sounds", 11 => "Visibility & privacy",
        12 => "Chat log", 13 => "Emotes", 14 => "Input preview", 15 => "Fonts & sizes",
        16 => "Chat colors", 17 => "Tabs & filters", 18 => "Message storage",
        19 => "Web interface", 20 => "Miscellaneous & keybinds", 21 => "Performance diagnostics",
        22 => "What's new", 23 => "About ChatBeacon", 24 => "Credits & links",
        _ => "Settings"
    };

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
        Quick = new QuickSettings(Mutable, Motion);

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
            new About(),
            new BeaconPage(Mutable, Plugin, 0)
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
    internal void SyncAutomaticConversation(Tab live, bool created)
    {
        if (!IsOpen || !Plugin.Config.Tabs.Contains(live)) return;
        var editable = Mutable.Tabs.FirstOrDefault(t => t.Identifier == live.Identifier);
        if (editable == null)
        {
            // Existing tabs removed explicitly in the editor stay removed.
            if (created) Mutable.Tabs.Add(live.Clone());
            return;
        }
        editable.PopOut = live.PopOut;
        editable.BeaconKeepConversationDocked = live.BeaconKeepConversationDocked;
        if (live.PopOut && live.BeaconConversation) editable.SupportsInput = live.SupportsInput;
    }

    // Native Selectable owns mouse/keyboard interaction. Only the paint is custom,
    // and only while the settings window is open.
    internal static bool DrawSettingsRow(Configuration config, SettingsMotion motion, string id, string label,
        bool selected = false, bool? expanded = null)
    {
        float scale = Math.Max(.5f, ImGuiHelpers.GlobalScale);
        float width = Math.Max(1f, ImGui.GetContentRegionAvail().X);
        float height = ImGui.GetTextLineHeight() + 8f * scale;
        var textColor = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var accent = config.BeaconAccent;
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Header, Vector4.Zero))
        using (ImRaii.PushColor(ImGuiCol.HeaderHovered, Vector4.Zero))
        using (ImRaii.PushColor(ImGuiCol.HeaderActive, Vector4.Zero))
        using (ImRaii.PushColor(ImGuiCol.Text, Vector4.Zero))
            clicked = ImGui.Selectable(label + "###" + id, selected, ImGuiSelectableFlags.None,
                new Vector2(width, height));
        if (!ImGui.IsItemVisible()) return clicked;

        bool hovered = ImGui.IsItemHovered();
        float hover = motion.To(id, SettingsMotion.Track.Hover, hovered ? 1f : 0f, config.BeaconSettingsAnimations, 120, 0f);
        float selection = motion.To(id, SettingsMotion.Track.Selected, selected ? 1f : 0f, config.BeaconSettingsAnimations, 160, 0f);
        float alpha = ImGui.GetStyle().Alpha;
        uint Paint(Vector4 color) => ImGui.ColorConvertFloat4ToU32(color with { W = color.W * alpha });
        var min = ImGui.GetItemRectMin() + new Vector2(1f * scale);
        var max = ImGui.GetItemRectMax() - new Vector2(1f * scale);
        if (max.X <= min.X || max.Y <= min.Y) return clicked;
        var draw = ImGui.GetWindowDrawList();
        float radius = 5f * scale;
        if (selection > 0f || hover > 0f)
        {
            var bg = Vector4.Lerp(accent, Vector4.Lerp(config.BeaconTabColor, accent, .12f), selection)
                with { W = .10f * hover * (1f - selection) + .72f * selection };
            draw.AddRectFilled(min, max, Paint(bg), radius);
        }
        if (selection > 0f)
            draw.AddRectFilled(min + new Vector2(1f, 4f * scale),
                new Vector2(Math.Min(min.X + 3f * scale, max.X), max.Y - 4f * scale),
                Paint(accent with { W = .95f * selection }), 2f * scale);
        if (ImGui.IsItemFocused())
            draw.AddRect(min, max, Paint(accent with { W = .55f }), radius);

        float reserve = expanded.HasValue ? 25f * scale : 8f * scale;
        float textRight = max.X - reserve;
        var textPos = new Vector2(min.X + 9f * scale, (min.Y + max.Y - ImGui.GetTextLineHeight()) * .5f);
        if (textRight > textPos.X)
        {
            draw.PushClipRect(min, new Vector2(textRight, max.Y), true);
            try
            {
                draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), textPos,
                    Paint(Vector4.Lerp(textColor, accent, selection)), label);
            }
            finally { draw.PopClipRect(); }
        }
        if (expanded is bool open && max.X - min.X > 25f * scale)
        {
            var center = new Vector2(max.X - 12f * scale, (min.Y + max.Y) * .5f);
            float d = 3.5f * scale;
            float turn = motion.To(id, SettingsMotion.Track.Chevron, open ? 1f : 0f, config.BeaconSettingsAnimations, 180);
            float angle = turn * MathF.PI * .5f;
            float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            Vector2 Rotate(float x, float y) => center + new Vector2(x * cos - y * sin, x * sin + y * cos);
            uint color = Paint(accent with { W = .65f + .35f * Math.Max(turn, hover) });
            Vector2 p1 = Rotate(-d * .5f, -d);
            Vector2 p2 = Rotate(d * .5f, 0f);
            Vector2 p3 = Rotate(-d * .5f, d);
            draw.AddLine(p1, p2, color, 1.6f * scale);
            draw.AddLine(p2, p3, color, 1.6f * scale);
        }
        if (hovered && ImGui.CalcTextSize(label).X > textRight - textPos.X)
            ImGuiUtil.Tooltip(label);
        return clicked;
    }

    public override void Draw()
    {
        if (ImGui.IsWindowAppearing())
        {
            SplitMouseX = null;
            Initialise();
            Quick.Begin();
            Motion.Clear();
            LastDrawnPage = -1;
            CurrentTab = 0;
            SectionSearch = "";
        }

        // Scoped to Settings only; never change live chat or pop-out styles.
        float uiScale = Math.Max(.5f, ImGuiHelpers.GlobalScale);
        using var frameRounding = ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 5f * uiScale);
        using var popupRounding = ImRaii.PushStyle(ImGuiStyleVar.PopupRounding, 6f * uiScale);
        using var grabRounding = ImRaii.PushStyle(ImGuiStyleVar.GrabRounding, 4f * uiScale);
        using var framePadding = ImRaii.PushStyle(ImGuiStyleVar.FramePadding,
            new Vector2(8f * uiScale, 4f * uiScale));
        using var popupPadding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding,
            new Vector2(8f * uiScale, 8f * uiScale));
        using var dropdownHover = ImRaii.PushColor(ImGuiCol.ButtonHovered, Mutable.BeaconAccent with { W = .22f });
        using var dropdownActive = ImRaii.PushColor(ImGuiCol.ButtonActive, Mutable.BeaconAccent with { W = .34f });
        using var selectionHover = ImRaii.PushColor(ImGuiCol.HeaderHovered, Mutable.BeaconAccent with { W = .20f });
        using var selectionActive = ImRaii.PushColor(ImGuiCol.HeaderActive, Mutable.BeaconAccent with { W = .32f });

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
                if (ImGui.InputTextWithHint("##page-search", "Find a setting...", ref SectionSearch, 120))
                    changed = true;
                ImGui.Separator();
                var search = SectionSearch.Trim();
                void DrawPage(int i)
                {
                    var name = PageLabel(i);
                    if (DrawSettingsRow(Mutable, Motion, "beacon-page-" + i, name, CurrentTab == i && search.Length == 0))
                    {
                        CurrentTab = i;
                        SectionSearch = "";
                        changed = true;
                    }
                }
                DrawPage(0);
                if (search.Length > 0)
                {
                    ImGui.TextDisabled("Full sections");
                    for (int i = 1; i < Tabs.Count; i++)
                    {
                        var keywords = PageLabel(i) + " " + Tabs[i].Name.Split("###")[0];
                        if (Tabs[i] is BeaconPage beacon) keywords += " " + beacon.SearchKeywords;
                        if (Tabs[i] is PerformancePage) keywords += " " + PerformancePage.SearchKeywords + " lag fps stutter";
                        if (i == 7) keywords += " whisper dm popout";
                        if (i == 15) keywords += " font size text";
                        if (search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => keywords.Contains(word, StringComparison.OrdinalIgnoreCase)))
                            DrawPage(i);
                    }
                }
                else
                {
                    foreach (var group in Groups)
                    {
                        ImGui.Spacing();
                        bool expanded = ExpandedGroups.Contains(group.Name);
                        if (DrawSettingsRow(Mutable, Motion, "group-" + group.Name, group.Name, expanded: expanded))
                        {
                            if (expanded) ExpandedGroups.Remove(group.Name);
                            else ExpandedGroups.Add(group.Name);
                            expanded = !expanded;
                        }
                        float reveal = Motion.To(group.Name, SettingsMotion.Track.Reveal, expanded ? 1f : 0f,
                            Mutable.BeaconSettingsAnimations, 190);
                        if (!expanded) continue;
                        float indent = (12f - 5f * (1f - reveal)) * scale;
                        ImGui.Indent(indent);
                        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * (.45f + .55f * reveal)))
                            foreach (int i in group.Pages) DrawPage(i);
                        ImGui.Unindent(indent);
                    }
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
                Quick.Capture();
                void OpenPage(int i)
                {
                    CurrentTab = i;
                    SectionSearch = "";
                    foreach (var group in Groups)
                        if (group.Pages.Contains(i)) ExpandedGroups.Add(group.Name);
                    ImGui.SetScrollY(0f);
                }
                var search = SectionSearch.Trim();
                int drawnPage = search.Length > 0 ? -1 : CurrentTab;
                if (LastDrawnPage != drawnPage)
                {
                    changed = true;
                    Motion.Restart("content", SettingsMotion.Track.Page);
                }
                LastDrawnPage = drawnPage;
                if (changed) ImGui.SetScrollY(0f);
                float fade = Motion.To("content", SettingsMotion.Track.Page, 1f, Mutable.BeaconSettingsAnimations, 170);
                using var pageAlpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * (.58f + .42f * fade));
                ImGui.TextColored(Mutable.BeaconAccent, search.Length > 0 ? "Search results" : PageLabel(CurrentTab));
                ImGui.Separator();
                ImGui.Spacing();
                if (search.Length > 0) Quick.DrawSearch(search, OpenPage);
                else if (CurrentTab == 0) Quick.DrawHome(OpenPage);
                else
                {
                    Quick.DrawPageTools(CurrentTab);
                    Tabs[CurrentTab].Draw(changed);
                }
                Quick.Capture();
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
                          || Mutable.BeaconSeparateSidebarFontSize != Plugin.Config.BeaconSeparateSidebarFontSize
                          || Math.Abs(Mutable.BeaconSidebarFontSize - Plugin.Config.BeaconSidebarFontSize) > 0.001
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
        Quick.Rebase();
    }
}

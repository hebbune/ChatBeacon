using System.Numerics;
using System.Reflection;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace ChatTwo.Ui;

// Settings-only registry. Deliberately limited to value-like configuration options:
// no database, tab, credentials, font objects, sound files or mutable collections.
internal sealed class QuickSettings(Configuration config, SettingsMotion motion)
{
    private sealed record Option(int Page, string Key, string Label, string Keywords,
        Func<Configuration, object> Read, Action<Configuration, object> Write, float Min = 0, float Max = 0);
    private sealed record Change(Option Setting, object Before, object After);
    private static Option Field(int page, string key, string label, string keywords, float min = 0, float max = 0)
    {
        var field = typeof(Configuration).GetField(key, BindingFlags.Instance | BindingFlags.Public)
            ?? throw new InvalidOperationException("Unknown quick setting: " + key);
        return new(page, key, label, keywords, c => field.GetValue(c)!, (c, v) => field.SetValue(c, v), min, max);
    }
    private static Option Layout() => new(1, "ChatStyle", "Chat style", "classic inline stacked messenger discord bubbles",
        c => c.BeaconMessengerAllChats ? 2 : c.BeaconStacked ? 1 : 0,
        (c, v) => { int mode = (int)v; c.BeaconMessengerAllChats = mode == 2; c.BeaconStacked = mode == 1; }, 0, 2);

    private static readonly Option[] Options =
    [
        Field(1, nameof(Configuration.SidebarTabView), "Sidebar tabs", "left navigation horizontal tabs"),
        Layout(),
        Field(1, nameof(Configuration.BeaconCompactMessenger), "Compact Messenger", "density roomy space"),
        Field(1, nameof(Configuration.BeaconShowMessageLength), "Message length bar", "draft limit bytes"),
        Field(1, nameof(Configuration.BeaconInlineMessengerTimes), "Inline timestamps", "time date"),
        Field(1, nameof(Configuration.BeaconCompactChannelLabels), "Channel labels in mixed tabs", "channel names"),
        Field(2, nameof(Configuration.BeaconMessengerNamesAbove), "Sender names above bubbles", "header"),
        Field(2, nameof(Configuration.BeaconMessengerGroupMessages), "Group consecutive messages", "discord repeat"),
        Field(2, nameof(Configuration.BeaconMessengerRememberSide), "Remember last sender on each side", "group messages"),
        Field(2, nameof(Configuration.BeaconConversationWorlds), "Show other players' worlds", "server names"),
        Field(2, nameof(Configuration.BeaconOwnWorld), "Show my own world", "server names"),
        Field(4, nameof(Configuration.BeaconCustomBubbleColors), "Custom message bubble colors", "appearance"),
        Field(4, nameof(Configuration.BeaconIncomingBubbleColor), "Incoming bubble color", "appearance"),
        Field(4, nameof(Configuration.BeaconOutgoingBubbleColor), "Outgoing bubble color", "appearance"),
        Field(4, nameof(Configuration.BeaconBubbleRounding), "Bubble roundness", "corners", 0f, 18f),
        Field(5, nameof(Configuration.BeaconSettingsAnimations), "Smooth settings animations", "motion transitions fade reduced motion"),
        Field(5, nameof(Configuration.BeaconThemeEnabled), "ChatBeacon theme", "skin"),
        Field(5, nameof(Configuration.BeaconAccent), "Accent / headings", "theme color"),
        Field(5, nameof(Configuration.BeaconTabColor), "Selected tab color", "theme"),
        Field(5, nameof(Configuration.BeaconControlColor), "Input boxes & buttons color", "theme"),
        Field(5, nameof(Configuration.BeaconGlowColor), "Glow / outline color", "theme"),
        Field(5, nameof(Configuration.BeaconGlowStrength), "Selected tab glow intensity", "outline", 0f, 1f),
        Field(5, nameof(Configuration.BeaconBackground), "Chat background color", "theme"),
        Field(5, nameof(Configuration.WindowAlpha), "Chat background opacity", "transparency", 0f, 100f),
        Field(5, nameof(Configuration.BeaconSeparatePrivateColor), "Separate PM window color", "private theme"),
        Field(5, nameof(Configuration.BeaconPrivateColor), "PM window background", "private theme"),
        Field(6, nameof(Configuration.BeaconFriends), "Friend hearts", "social heart icon"),
        Field(6, nameof(Configuration.BeaconFriendColor), "Friend heart color", "social"),
        Field(6, nameof(Configuration.BeaconSync), "Sync service tags", "lightless playersync psync snowcloak"),
        Field(6, nameof(Configuration.BeaconLightlessColor), "Lightless tag color", "sync"),
        Field(6, nameof(Configuration.BeaconPlayerSyncColor), "PlayerSync tag color", "sync"),
        Field(6, nameof(Configuration.BeaconSnowcloakColor), "Snowcloak tag color", "sync"),
        Field(7, nameof(Configuration.BeaconConversationList), "Separate conversation list", "whisper tell dm private"),
        Field(7, nameof(Configuration.BeaconAutoTellPopouts), "Automatically pop out incoming tells", "whisper dm private windows popout"),
        Field(7, nameof(Configuration.BeaconAutoOutgoingTellPopouts), "Automatically pop out outgoing tells", "whisper dm private windows popout"),
        Field(7, nameof(Configuration.BeaconReopenTellPopouts), "Reopen closed conversations on a new tell", "whisper dm private windows popout"),
        Field(7, nameof(Configuration.BeaconKeepPrivateInputAfterSend), "Keep typing after sending a PM", "focus keyboard enter"),
        Field(7, nameof(Configuration.BeaconPreferPrivateInput), "Enter returns to last active PM", "focus keyboard enter"),
        Field(7, nameof(Configuration.BeaconLongPrivateDraftPreview), "Preview long PM drafts", "tooltip input"),
        Field(7, nameof(Configuration.BeaconMessengerPrivateLayout), "Messenger-style PM windows", "discord bubbles"),
        Field(8, nameof(Configuration.BeaconUnreadTabGlow), "Highlight unread tabs", "notification glow new messages"),
        Field(8, nameof(Configuration.BeaconUnreadTabPulse), "Gently pulse on new messages", "animation flashing strobe glow"),
        Field(8, nameof(Configuration.BeaconMentions), "Mention marker", "ping alerts"),
        Field(8, nameof(Configuration.BeaconQuiet), "Quiet mode", "mute silence notifications"),
        Field(8, nameof(Configuration.BeaconTellSound), "Incoming tell sound", "whisper pm alert"),
        Field(8, nameof(Configuration.BeaconMentionSound), "Mention sound", "ping alert"),
        Field(8, nameof(Configuration.BeaconFriendSound), "Friend message sound", "alert"),
        Field(8, nameof(Configuration.BeaconPartySound), "Party chat sound", "alert"),
        Field(13, nameof(Configuration.ShowEmotes), "Show emotes", "emoji gif images"),
        Field(13, nameof(Configuration.BeaconLegacyBareEmotes), "Recognize bare emote names", "emoji shortcode compatibility"),
        Field(13, nameof(Configuration.BeaconSearchUnknownEmotes), "Search unknown emotes online", "bttv remote shortcode"),
        Field(15, nameof(Configuration.BeaconSeparateSidebarFontSize), "Separate main chat sidebar font", "sidebar channel conversation names text size scale"),
        Field(15, nameof(Configuration.BeaconSidebarFontSize), "Main chat sidebar font size", "sidebar channel conversation names text size scale", 9f, 28f),
        Field(15, nameof(Configuration.BeaconInterfaceFontSize), "Interface font size", "text scale tabs buttons", 9f, 22f),
        Field(15, nameof(Configuration.BeaconSeparatePmFontSize), "Separate PM font size", "text scale whisper"),
        Field(15, nameof(Configuration.BeaconPmFontSize), "PM font size", "text scale whisper", 9f, 28f),
        Field(15, nameof(Configuration.FontsEnabled), "Custom message fonts", "font family typography"),
        Field(12, nameof(Configuration.MaxLinesToRender), "Maximum displayed messages", "lag fps performance scroll", 1f, 10000f),
        Field(18, nameof(Configuration.LoadPreviousSession), "Load previous session", "history storage"),
        Field(18, nameof(Configuration.FilterIncludePreviousSessions), "Include previous sessions in filters", "history storage"),
        Field(18, nameof(Configuration.DatabaseBattleMessages), "Store battle messages", "history database"),
        Field(18, nameof(Configuration.DatabaseGatherCraftMessages), "Store crafting and gathering messages", "history database"),
        Field(11, nameof(Configuration.HideWhenUiHidden), "Hide chat when game UI is hidden", "privacy screenshot"),
        Field(11, nameof(Configuration.HideDuringCutscenes), "Hide during cutscenes", "visibility"),
        Field(11, nameof(Configuration.HideInBattle), "Hide during battle", "visibility raiding"),
        Field(11, nameof(Configuration.HideWhenInactive), "Hide when inactive", "visibility idle"),
        Field(11, nameof(Configuration.ShowPopOutTitleBar), "Show pop-out title bar", "window title"),
    ];
    private static readonly Dictionary<string, Option> ByKey = Options.ToDictionary(o => o.Key, StringComparer.Ordinal);
    private readonly Dictionary<string, object> baseline = new(StringComparer.Ordinal);
    private readonly List<Change> recent = [];
    private int presetIndex = -1;
    private int resetPage = -1;
    private readonly HashSet<int> expandedTools = new();
    private static readonly string[] LayoutNames = ["Classic", "Stacked", "Messenger"];
    private static readonly string[] PresetNames = ["Recommended", "Social Butterfly", "Raider", "Minimalist", "Discord Enjoyer"];
    private static readonly string[] PresetDescriptions =
    [
        "Compact Messenger, docked conversations, essential notifications and a gentle unread pulse.",
        "Messenger, incoming PM pop-outs, friend hearts, sync tags and PM sounds.",
        "Compact Messenger, docked conversations, fewer alerts and no animation.",
        "Classic chat, docked conversations, no social decoration or animation.",
        "Roomy Messenger, docked conversations, grouped messages and centered timestamps."
    ];

    internal void Begin()
    {
        baseline.Clear();
        recent.Clear();
        presetIndex = resetPage = -1;
        Rebase();
    }
    internal void Rebase()
    {
        foreach (var option in Options) baseline[option.Key] = option.Read(config);
    }
    internal void Capture()
    {
        foreach (var option in Options)
        {
            var after = option.Read(config);
            if (baseline.TryGetValue(option.Key, out var before) && !Equals(before, after))
            {
                // Coalesce slider movement and repeated edits of the same option.
                int last = recent.FindLastIndex(c => c.Setting == option);
                if (last >= 0)
                {
                    before = recent[last].Before;
                    recent.RemoveAt(last);
                }
                if (!Equals(before, after)) recent.Add(new(option, before, after));
                if (recent.Count > 40) recent.RemoveAt(0);
            }
            baseline[option.Key] = after;
        }
    }
    private static bool Matches(Option option, string query)
    {
        string all = option.Label + " " + option.Key + " " + option.Keywords;
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => all.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
    private static string Format(Option o, object value)
    {
        if (o.Key == "ChatStyle") return LayoutNames[Math.Clamp((int)value, 0, 2)];
        if (value is bool b) return b ? "On" : "Off";
        if (value is float f) return f.ToString("0.##");
        if (value is Vector4 v) return $"#{(int)(Math.Clamp(v.X, 0, 1) * 255):X2}{(int)(Math.Clamp(v.Y, 0, 1) * 255):X2}{(int)(Math.Clamp(v.Z, 0, 1) * 255):X2}";
        return value.ToString() ?? "";
    }
    private void DrawOption(Option option)
    {
        using var id = ImRaii.PushId(option.Key);
        bool favorite = config.BeaconFavoriteSettings.Contains(option.Key);
        if (ImGui.SmallButton(favorite ? "*" : "+"))
        {
            if (favorite) config.BeaconFavoriteSettings.Remove(option.Key);
            else config.BeaconFavoriteSettings.Add(option.Key);
        }
        if (ImGui.IsItemHovered()) ImGuiUtil.Tooltip(favorite ? "Remove from Quick Setup favorites" : "Add to Quick Setup favorites");
        ImGui.SameLine();
        var value = option.Read(config);
        if (option.Key == "ChatStyle")
        {
            int mode = (int)value;
            float width = Math.Max(1f, Math.Min(220f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale,
                ImGui.GetContentRegionAvail().X * .5f));
            var start = ImGui.GetCursorScreenPos();
            float height = ImGui.GetFrameHeight();
            var draw = ImGui.GetWindowDrawList();
            ImGui.SetNextItemWidth(width);
            bool open = ImGui.BeginCombo(option.Label, LayoutNames[Math.Clamp(mode, 0, 2)], ImGuiComboFlags.NoArrowButton);
            if (open)
            {
                try
                {
                    for (int i = 0; i < LayoutNames.Length; i++)
                    {
                        if (ImGui.Selectable(LayoutNames[i], mode == i)) option.Write(config, i);
                        if (mode == i) ImGui.SetItemDefaultFocus();
                    }
                }
                finally { ImGui.EndCombo(); }
            }
            if (width >= height * 2f)
            {
                float d = height * .14f;
                var center = start + new Vector2(width - height * .5f, height * .5f);
                var color = ImGui.ColorConvertFloat4ToU32(config.BeaconAccent with { W = .9f * ImGui.GetStyle().Alpha });
                float turn = motion.To(option.Key, SettingsMotion.Track.Combo, open ? 1f : 0f,
                    config.BeaconSettingsAnimations, 180);
                float angle = turn * MathF.PI;
                float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
                Vector2 Rotate(float x, float y) => center + new Vector2(x * cos - y * sin, x * sin + y * cos);
                var middle = Rotate(0f, d * .5f);
                draw.AddLine(Rotate(-d, -d * .5f), middle, color, 1.6f);
                draw.AddLine(middle, Rotate(d, -d * .5f), color, 1.6f);
            }
        }
        else if (value is bool b)
        {
            if (ImGui.Checkbox(option.Label, ref b)) option.Write(config, b);
        }
        else if (value is Vector4 color)
        {
            ImGui.SetNextItemWidth(Math.Min(190f, ImGui.GetContentRegionAvail().X * .5f));
            if (ImGui.ColorEdit4(option.Label, ref color, ImGuiColorEditFlags.NoAlpha)) option.Write(config, color);
        }
        else if (value is float f)
        {
            ImGui.SetNextItemWidth(Math.Min(190f, ImGui.GetContentRegionAvail().X * .5f));
            if (ImGui.SliderFloat(option.Label, ref f, option.Min, option.Max, "%.2f")) option.Write(config, f);
        }
        else if (value is int n)
        {
            ImGui.SetNextItemWidth(Math.Min(190f, ImGui.GetContentRegionAvail().X * .5f));
            if (ImGui.SliderInt(option.Label, ref n, (int)option.Min, (int)option.Max)) option.Write(config, n);
        }
    }
    private void Heading(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(config.BeaconAccent, title);
        ImGui.Separator();
    }
    internal void DrawSearch(string query, Action<int> openPage)
    {
        ImGui.TextWrapped("Edit matching settings directly. Save applies your changes.");
        bool found = false;
        foreach (var group in Options.Where(o => Matches(o, query)).GroupBy(o => o.Page))
        {
            found = true;
            using var id = ImRaii.PushId(group.Key);
            Heading(SettingsWindow.PageLabel(group.Key));
            if (ImGui.SmallButton("Open full section")) { openPage(group.Key); return; }
            foreach (var option in group) DrawOption(option);
        }
        if (!found) ImGui.TextDisabled("No quick settings match. Try a section in the sidebar.");
    }
    internal void DrawPageTools(int page)
    {
        var options = Options.Where(o => o.Page == page).ToArray();
        if (options.Length == 0) return;
        bool expanded = expandedTools.Contains(page);
        if (SettingsWindow.DrawSettingsRow(config, motion, "quick-tools-" + page, "Favorites & reset options", expanded: expanded))
        {
            if (expanded) expandedTools.Remove(page);
            else expandedTools.Add(page);
            expanded = !expanded;
        }
        if (!expanded) return;
        ImGui.TextWrapped("Star settings to keep them on Quick Setup. Reset affects only the listed options.");
        foreach (var option in options) DrawOption(option);
        if (resetPage != page)
        {
            if (ImGui.SmallButton("Reset listed options to defaults")) resetPage = page;
        }
        else
        {
            ImGui.TextWrapped("Restore only the settings above? Review before saving.");
            if (ImGui.Button("Confirm reset"))
            {
                var defaults = new Configuration();
                foreach (var option in options) option.Write(config, option.Read(defaults));
                resetPage = -1;
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel reset")) resetPage = -1;
        }
        ImGui.Separator();
    }
    private static Dictionary<string, object> Preset(int i)
    {
        // Only explicitly listed presentation/notification settings change.
        // Custom colors, sound choices, history, tabs, privacy, fonts stay untouched.
        return new(StringComparer.Ordinal)
        {
            ["ChatStyle"] = i == 3 ? 0 : 2,
            [nameof(Configuration.SidebarTabView)] = true,
            [nameof(Configuration.BeaconCompactMessenger)] = i != 4,
            [nameof(Configuration.BeaconConversationList)] = true,
            [nameof(Configuration.BeaconAutoTellPopouts)] = i == 1,
            [nameof(Configuration.BeaconAutoOutgoingTellPopouts)] = false,
            [nameof(Configuration.BeaconFriends)] = i != 3,
            [nameof(Configuration.BeaconSync)] = i == 1,
            [nameof(Configuration.BeaconUnreadTabGlow)] = true,
            [nameof(Configuration.BeaconUnreadTabPulse)] = i is 0 or 1 or 4,
            [nameof(Configuration.BeaconTellSound)] = i is 0 or 1 or 4,
            [nameof(Configuration.BeaconMentionSound)] = i is 0 or 1,
            [nameof(Configuration.BeaconFriendSound)] = false,
            [nameof(Configuration.BeaconPartySound)] = false,
            [nameof(Configuration.BeaconMessengerGroupMessages)] = true,
            [nameof(Configuration.BeaconInlineMessengerTimes)] = false,
        };
    }
    internal static void ApplyRecommended(Configuration target)
    {
        foreach (var (key, value) in Preset(0)) ByKey[key].Write(target, value);
    }

    private void ApplyPalette(Vector4 accent, Vector4 background)
    {
        config.BeaconAccent = accent;
        config.BeaconBackground = background;
        config.BeaconPrivateColor = background;
        config.BeaconGlowColor = accent;
        config.BeaconTabColor = new(accent.X * .32f, accent.Y * .32f, accent.Z * .32f, 1f);
        config.BeaconControlColor = new(background.X + .075f, background.Y + .075f, background.Z + .075f, 1f);
    }

    internal void DrawHome(Action<int> openPage)
    {
        ImGui.TextWrapped("Make yourself at home. Pick a preset or just change what you need. Nothing applies until you Save.");
        Heading("One-click presets");
        for (int i = 0; i < PresetNames.Length; i++)
        {
            if (SettingsWindow.DrawSettingsRow(config, motion, "preset-" + i, PresetNames[i], presetIndex == i)) presetIndex = i;
            if (ImGui.IsItemHovered()) ImGuiUtil.Tooltip(PresetDescriptions[i]);
        }
        if (presetIndex >= 0)
        {
            ImGui.TextWrapped(PresetDescriptions[presetIndex]);
            var changes = Preset(presetIndex).Where(kv => !Equals(ByKey[kv.Key].Read(config), kv.Value)).ToArray();
            ImGui.TextDisabled(changes.Length == 0 ? "Already matches this preset." : "Preview of changes:");
            foreach (var (key, value) in changes)
            {
                var option = ByKey[key];
                ImGui.TextWrapped(option.Label + ": " + Format(option, option.Read(config)) + " -> " + Format(option, value));
            }
            using (ImRaii.Disabled(changes.Length == 0))
                if (ImGui.Button("Apply preset to draft"))
                    foreach (var (key, value) in changes) ByKey[key].Write(config, value);
            ImGui.SameLine();
            if (ImGui.Button("Close preview")) presetIndex = -1;
        }

        Heading("Quick theme");
        ImGui.TextWrapped("Choose a palette or use Themes & colors for fine tuning. Custom sound and font choices stay unchanged.");
        if (ImGui.Button("Amber")) ApplyPalette(new(1f,.63f,.25f,1), new(.075f,.085f,.105f,1));
        ImGui.SameLine();
        if (ImGui.Button("Lavender")) ApplyPalette(new(.76f,.57f,1f,1), new(.09f,.065f,.13f,1));
        ImGui.SameLine();
        if (ImGui.Button("Rose")) ApplyPalette(new(1f,.48f,.70f,1), new(.12f,.07f,.105f,1));
        ImGui.SameLine();
        if (ImGui.Button("Ocean")) ApplyPalette(new(.35f,.76f,1f,1), new(.055f,.10f,.14f,1));
        using (ImRaii.PushColor(ImGuiCol.Header, config.BeaconTabColor))
            ImGui.Selectable("Selected tab preview", true);

        Heading("Favorites");
        var favorites = Options.Where(o => config.BeaconFavoriteSettings.Contains(o.Key)).ToArray();
        if (favorites.Length == 0) ImGui.TextDisabled("Use + next to a setting to add it here.");
        using (ImRaii.PushId("favorites"))
            foreach (var option in favorites) DrawOption(option);

        Heading("Popular settings");
        using (ImRaii.PushId("popular"))
            foreach (var key in new[] { "ChatStyle", nameof(Configuration.SidebarTabView),
                nameof(Configuration.BeaconAutoTellPopouts), nameof(Configuration.BeaconConversationList),
                nameof(Configuration.BeaconUnreadTabGlow), nameof(Configuration.BeaconUnreadTabPulse),
                nameof(Configuration.BeaconTellSound), nameof(Configuration.BeaconMentions),
                nameof(Configuration.BeaconFriends), nameof(Configuration.ShowEmotes), nameof(Configuration.BeaconSettingsAnimations), nameof(Configuration.BeaconSeparateSidebarFontSize), nameof(Configuration.BeaconSidebarFontSize) })
                if (!config.BeaconFavoriteSettings.Contains(key)) DrawOption(ByKey[key]);
        if (ImGui.Button("Themes & colors")) openPage(5);
        ImGui.SameLine();
        if (ImGui.Button("Fonts & sizes")) openPage(15);

        Heading("Recently changed (this settings session)");
        ImGui.TextWrapped("Undo stages the previous value. Save to apply it. This tracks the quick-setting catalog, including edits made on full pages.");
        if (recent.Count == 0) ImGui.TextDisabled("Nothing changed yet.");
        for (int i = recent.Count - 1; i >= 0; i--)
        {
            var change = recent[i];
            using var id = ImRaii.PushId("change-" + change.Setting.Key);
            ImGui.TextWrapped(change.Setting.Label + ": " + Format(change.Setting, change.Before) + " -> " + Format(change.Setting, change.After));
            using (ImRaii.Disabled(!Equals(change.Setting.Read(config), change.After)))
            {
                if (ImGui.SmallButton("Undo"))
                {
                    change.Setting.Write(config, change.Before);
                    baseline[change.Setting.Key] = change.Before;
                    recent.RemoveAt(i);
                }
            }
        }
        Heading("What's new");
        ImGui.TextWrapped("New settings navigation, presets, direct search, favorites and undo. Unread tab highlights and message clipboard actions are also available.");
        if (ImGui.Button("Full changelog")) openPage(22);
    }
}

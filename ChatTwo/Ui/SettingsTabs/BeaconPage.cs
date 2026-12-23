using ChatTwo.Code;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
namespace ChatTwo.Ui.SettingsTabs;
internal sealed class BeaconPage(Configuration c, Plugin plugin, int page) : ISettingsTab
{
    private string selectedSoundPerson = "";
    private ChatType selectedSoundChannel = ChatType.Alliance;
    private string channelSoundSearch = "";
    private ChatType selectedLayoutChannel = ChatType.Party;
    private static readonly string[] LayoutNames = ["Use global layout", "Messenger (names above)", "Hybrid (small inline names)"];

    private void DrawChannelLayouts()
    {
        ImGui.TextColored(c.BeaconAccent, "Per-channel Messenger layout");
        ImGuiUtil.HelpText("Overrides apply to the actual message channel, including mixed tabs such as All. Party, cross-world party, Alliance, Shout and Yell default to Hybrid. Classic and Stacked layouts are unchanged.");
        if (ImGui.BeginCombo("Channel##messenger-layout", selectedLayoutChannel.Name()))
        {
            try
            {
                foreach (var type in BeaconChannelSound.Channels.Append(ChatType.TellIncoming)
                    .Where(t => t != ChatType.TellOutgoing).Distinct())
                {
                    if (ImGui.Selectable(type.Name() + "###layout-channel-" + type, selectedLayoutChannel == type))
                        selectedLayoutChannel = type;
                }
            }
            finally { ImGui.EndCombo(); }
        }
        int mode = c.MessengerLayoutFor(selectedLayoutChannel);
        if (ImGui.BeginCombo("Layout##messenger-channel", LayoutNames[mode]))
        {
            try
            {
                for (int i = 0; i < LayoutNames.Length; i++)
                    if (ImGui.Selectable(LayoutNames[i], mode == i))
                    {
                        c.BeaconChannelLayouts ??= new();
                        c.BeaconChannelLayouts[selectedLayoutChannel] = i;
                    }
            }
            finally { ImGui.EndCombo(); }
        }
        if (ImGui.Button("Reset channel layout defaults"))
            c.BeaconChannelLayouts = new();
        ImGui.Checkbox("Hide my name in Hybrid", ref c.BeaconHybridHideOwnName);
        ImGuiUtil.HelpText("Outgoing group messages are already identifiable by their right alignment. Turn this off to display your own name and optional world. Tell recipient names are never hidden by this option. Dedicated PM pop-outs retain their existing layout.");
    }

    private void DrawChannelSounds()
    {
        ImGui.TextColored(c.BeaconAccent, "A different ding for each channel");
        ImGuiUtil.HelpText("Choose a channel to set its own notification. Each linkshell has its own sound slot. All new channel alerts are off until enabled.");
        c.BeaconChannelSounds ??= new();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##sound-channel", selectedSoundChannel.Name()))
        {
            try
            {
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##channel-sound-search", "Find a channel...", ref channelSoundSearch, 128);
                foreach (var type in BeaconChannelSound.Channels)
                {
                    string label = type.Name();
                    if (!label.Contains(channelSoundSearch, StringComparison.OrdinalIgnoreCase) &&
                        !type.ToString().Contains(channelSoundSearch, StringComparison.OrdinalIgnoreCase)) continue;
                    bool enabled = c.BeaconChannelSounds.TryGetValue(type, out var entry) && entry != null
                        ? entry.Enabled : type == ChatType.CrossParty && c.BeaconPartySound;
                    if (ImGui.Selectable(label + (enabled ? "  [on]" : "") + "###sound-channel-" + type,
                        selectedSoundChannel == type)) selectedSoundChannel = type;
                }
            }
            finally { ImGui.EndCombo(); }
        }

        if (selectedSoundChannel == ChatType.CrossParty)
        {
            bool inherit = !c.BeaconChannelSounds.ContainsKey(selectedSoundChannel);
            if (ImGui.Checkbox("Use the regular party sound", ref inherit))
            {
                if (inherit) c.BeaconChannelSounds.Remove(selectedSoundChannel);
                else c.BeaconChannelSounds[selectedSoundChannel] = new BeaconChannelSound
                {
                    Enabled = c.BeaconPartySound, Choice = c.SoundFor(3).Clone()
                };
            }
            if (inherit)
            {
                ImGui.TextDisabled("Cross-world party inherits your party notification.");
                return;
            }
        }

        if (!c.BeaconChannelSounds.TryGetValue(selectedSoundChannel, out var setting) || setting == null)
            c.BeaconChannelSounds[selectedSoundChannel] = setting = new BeaconChannelSound();
        setting.Choice ??= new BeaconSoundChoice();
        ImGui.Checkbox("Enable sound for " + selectedSoundChannel.Name() + "###channel-alert-enabled", ref setting.Enabled);
        BeaconSoundEditor.Draw(c, plugin, "channel-" + selectedSoundChannel, setting.Choice, 3);
        if (selectedSoundChannel == ChatType.PvpTeam)
            ImGuiUtil.HelpText("Automatic sounds remain disabled while in PvP.");
        if (selectedSoundChannel.IsExtraChatLinkshell())
            ImGuiUtil.HelpText("Requires ExtraChat to deliver this chat type with a linked sender. Availability depends on its integration.");
    }

    private void DrawConversationSounds()
    {
        ImGui.TextColored(c.BeaconAccent, "A different ding for each person");
        ImGui.TextWrapped("Choose a private conversation and give it its own tell sound, or mute that person's tell alert. The main incoming tell sound must be enabled. No override means the normal tell sound plays.");
        if (PlayerUtil.ScreenshotMode) { ImGui.TextDisabled("Conversation names are hidden in screenshot mode."); return; }
        c.BeaconConversationSounds ??= new(StringComparer.Ordinal);
        var people = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var t in Plugin.Config.Tabs.Concat(c.Tabs))
        {
            if (!t.BeaconConversation || !t.TellTarget.IsSet()) continue;
            people[BeaconSoundChoice.ConversationKey(t.TellTarget.Name, t.TellTarget.World)] = t.TellTarget.ToTargetString();
        }
        foreach (var key in c.BeaconConversationSounds.Keys)
        {
            if (people.ContainsKey(key)) continue;
            int sep = key.IndexOf(':');
            if (sep > 0) people[key] = key[(sep+1)..] + " (world ID " + key[..sep] + ")";
        }
        if (people.Count == 0) { ImGui.TextDisabled("Receive a tell or create a conversation first."); return; }
        if (!people.ContainsKey(selectedSoundPerson)) selectedSoundPerson = people.Keys.First();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##sound-person", people[selectedSoundPerson]))
        {
            try
            {
                foreach (var person in people.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
                    if (ImGui.Selectable(person.Value + "###sound-person-" + person.Key, person.Key == selectedSoundPerson)) selectedSoundPerson = person.Key;
            }
            finally { ImGui.EndCombo(); }
        }
        if (!c.BeaconConversationSounds.TryGetValue(selectedSoundPerson, out var choice))
        {
            ImGui.TextDisabled("Using the default incoming tell sound.");
            if (ImGui.Button("Set a personal sound")) c.BeaconConversationSounds[selectedSoundPerson] = c.SoundFor(0).Clone();
        }
        else
        {
            BeaconSoundEditor.Draw(c, plugin, "person-" + selectedSoundPerson, choice, 0);
            if (ImGui.Button("Use default tell sound again")) c.BeaconConversationSounds.Remove(selectedSoundPerson);
        }
    }

    private static void Palette(Configuration c, System.Numerics.Vector4 accent, System.Numerics.Vector4 bg)
    {
        c.BeaconAccent = accent; c.BeaconBackground = bg; c.BeaconPrivateColor = bg; c.BeaconGlowColor = accent;
        c.BeaconTabColor = new(accent.X*.32f,accent.Y*.32f,accent.Z*.32f,1f);
        c.BeaconControlColor = new(bg.X+.075f,bg.Y+.075f,bg.Z+.075f,1f);
    }
    public string Name => page switch
    {
        0 => "Home", 1 => "Chat layout", 2 => "Mentions & sounds",
        3 => "Sender names & worlds", 4 => "Channel layouts",
        5 => "Message bubbles", 6 => "Theme & colors", 7 => "Friend & sync tags",
        8 => "Private messages", 9 => "Channel sounds", 10 => "Personal sounds",
        _ => "ChatBeacon"
    };

    internal string SearchKeywords => page switch
    {
        1 => "messenger classic stacked density compact roomy sidebar search chat find conversations buttons hide top bottom position selection drag copy link tooltip preview hover performance timestamps labels input length unread tab pulse glow notification highlight",
        2 => "quiet mute ding alert nickname keyword notification friend party tell audio chime",
        3 => "group remember repeat header size font own name world server visibility",
        4 => "hybrid party alliance shout yell say fc linkshell override inline hide own name",
        5 => "bubble rounding corners hover background incoming outgoing",
        6 => "palette accent opacity transparency glow outline presets lavender ocean rose amber",
        7 => "heart friend lightless playersync snowcloak symbol badge marker social",
        8 => "pm tell conversation history restore window close reopen automatic popout archive enter focus keyboard priority draft preview long message wrap",
        9 => "notification ding alert audio wav mp3 chime linkshell fc party",
        10 => "individual per person mute tell pm notification ding audio",
        _ => ""
    };
    public void Draw(bool changed)
    {
        if (page == 0)
        {
            ImGui.TextWrapped("For people who spend more time typing than raiding.");
            ImGui.Spacing();
            ImGui.TextColored(c.BeaconAccent,"Your chat, your rules");
            ImGui.TextWrapped("ChatBeacon keeps Chat 2's chat engine, emotes, links, popouts, tabs and local history. Use the sidebar to find things without opening twelve menus.");
            ImGui.Separator();
            ImGui.TextWrapped("/chatbeacon  |  settings\n/cbsearch  |  quick search\n/cbconversations  |  find saved private chats\n/cbhistory  |  database search\n/cbclear  |  clear current tab");
            if (ImGui.Button("Find saved conversations")) plugin.Archive.Toggle();
            ImGui.TextWrapped("Disable original Chat 2 and the standalone ChatBeacon preview before enabling this fork. Your original database is separate.");
            ImGui.Spacing();
            ImGui.TextColored(c.BeaconAccent,"Made possible by Chat 2");
            ImGui.TextWrapped("Original authors: Infi and Anna. EUPL-1.2. This is an unofficial fork; report fork issues separately.");
            if(ImGui.Button("Upstream source")) Dalamud.Utility.Util.OpenLink("https://github.com/Infiziert90/ChatTwo");
            ImGui.SameLine(); if(ImGui.Button("Infi's Ko-fi")) Dalamud.Utility.Util.OpenLink("https://ko-fi.com/infiii");
            ImGui.SameLine(); if(ImGui.Button("Anna's Ko-fi")) Dalamud.Utility.Util.OpenLink("https://ko-fi.com/lojewalo");
            return;
        }
        if (page == 1)
        {
            ImGui.TextDisabled("Choose how chat is arranged and displayed.");
            ImGui.TextUnformatted("Tab position");
            if (ImGui.RadioButton("Left sidebar", c.SidebarTabView))
            { c.SidebarTabView = true; c.BeaconBottomTabs = false; }
            ImGui.SameLine();
            if (ImGui.RadioButton("Top", !c.SidebarTabView && !c.BeaconBottomTabs))
            { c.SidebarTabView = false; c.BeaconBottomTabs = false; }
            ImGui.SameLine();
            if (ImGui.RadioButton("Bottom", !c.SidebarTabView && c.BeaconBottomTabs))
            { c.SidebarTabView = false; c.BeaconBottomTabs = true; }
            ImGuiUtil.HelpText("The left sidebar includes a resizable divider and separate conversation list. Top and bottom use the existing horizontal channel tabs.");
            ImGui.TextUnformatted("Sidebar buttons");
            ImGui.Checkbox("Show Search chat", ref c.BeaconShowSidebarSearch);
            ImGui.Checkbox("Show Find conversations", ref c.BeaconShowSidebarConversations);
            ImGuiUtil.HelpText("Applies to the left sidebar only. Hidden buttons take up no space. You can still use /cbsearch and /cbconversations. Save to apply.");
            ImGui.Checkbox("Direct message text selection (experimental)", ref c.BeaconDirectTextSelection);
            ImGuiUtil.HelpText("Drag from ordinary message text and press Ctrl+C to copy part of one message, including wrapped lines. Links keep their usual click actions. Disabled in screenshot mode; the existing copy menu remains available.");
            ImGui.TextUnformatted("Link hover previews");
            int preview = RegressionPolicy.NormalizeLinkPreviewMode(c.BeaconLinkPreviewMode);
            if (ImGui.RadioButton("Lightweight##link-preview", preview == 0)) c.BeaconLinkPreviewMode = 0;
            ImGui.SameLine();
            if (ImGui.RadioButton("Detailed##link-preview", preview == 1)) c.BeaconLinkPreviewMode = 1;
            ImGui.SameLine();
            if (ImGui.RadioButton("Off##link-preview", preview == 2)) c.BeaconLinkPreviewMode = 2;
            ImGuiUtil.HelpText("Lightweight shows a small overlay without native item windows or rich tooltips. Detailed restores the full descriptions and respects the native item tooltip setting. Off disables link previews only; highlighting and click actions remain available. Save to apply.");
            ImGui.Checkbox("Highlight unread tabs", ref c.BeaconUnreadTabGlow);
            if (c.BeaconUnreadTabGlow)
            {
                ImGui.Checkbox("Gently pulse on new messages", ref c.BeaconUnreadTabPulse);
                if (c.BeaconUnreadTabPulse)
                    ImGui.Checkbox("Keep pulsing until read", ref c.BeaconUnreadPulseUntilRead);
                ImGuiUtil.HelpText("Unread tabs use your accent color. The slow pulse lasts four seconds by default, or continues until read if enabled. Respects each tab's unread mode. Disable the pulse for a static indicator.");
            }
            ImGui.Separator();
            ImGui.TextColored(c.BeaconAccent, "Chat layout");
            ImGui.Checkbox("Show message length bar", ref c.BeaconShowMessageLength);
            ImGuiUtil.HelpText("A thin bar below the input warns when your draft approaches its UTF-8 byte budget. Hover to see the counts. Available in all layouts and input-enabled pop-outs.");
            if (ImGui.RadioButton("Classic / inline", !c.BeaconMessengerAllChats && !c.BeaconStacked))
            { c.BeaconMessengerAllChats = false; c.BeaconStacked = false; }
            ImGui.SameLine();
            if (ImGui.RadioButton("Stacked", !c.BeaconMessengerAllChats && c.BeaconStacked))
            { c.BeaconMessengerAllChats = false; c.BeaconStacked = true; }
            ImGui.SameLine();
            if (ImGui.RadioButton("Messenger", c.BeaconMessengerAllChats))
                c.BeaconMessengerAllChats = true;
            ImGuiUtil.HelpText("Messenger turns player messages in every channel into bubbles: your messages on the right, everyone else's on the left. System and battle messages stay compact. Scroll up at the top to browse older messages and down at the bottom to return to recent chat. Messenger renders at most 200 messages at once, within your chat history display limit. Classic timestamp and duplicate-collapse settings apply to the classic layouts.");
            if (c.BeaconMessengerAllChats)
            {
                ImGui.TextColored(c.BeaconAccent, "Messenger density");
                if (ImGui.RadioButton("Compact (recommended)", c.BeaconCompactMessenger)) c.BeaconCompactMessenger = true;
                ImGui.SameLine();
                if (ImGui.RadioButton("Roomy", !c.BeaconCompactMessenger)) c.BeaconCompactMessenger = false;
                ImGuiUtil.HelpText("Compact uses tighter bubbles and centered date/time dividers. Roomy adds more padding. Private PM pop-outs keep their own layout.");
                if (c.BeaconCompactMessenger)
                {
                    ImGui.Checkbox("Inline timestamps", ref c.BeaconInlineMessengerTimes);
                    ImGuiUtil.HelpText("Keep timestamps inside compact bubbles instead of centered between message groups. Dates always stay centered.");
                    ImGui.Checkbox("Channel labels in mixed tabs", ref c.BeaconCompactChannelLabels);
                    ImGuiUtil.HelpText("Show channel labels in tabs such as All. Dedicated Party or FC tabs do not repeat their channel name on every bubble.");
                }
            }
            ImGui.Spacing();
            ImGuiUtil.HelpText("Sender names & worlds and Channel layouts have their own pages in the sidebar.");
            return;
        }
        if (page == 3)
        {
            ImGui.TextColored(c.BeaconAccent, "Sender names and grouping");
            if (c.BeaconMessengerAllChats)
            {
                ImGui.Checkbox("Sender names above bubbles", ref c.BeaconMessengerNamesAbove);
                ImGui.Checkbox("Group consecutive messages", ref c.BeaconMessengerGroupMessages);
                if (c.BeaconMessengerGroupMessages)
                {
                    ImGui.Checkbox("Remember last sender on each side", ref c.BeaconMessengerRememberSide);
                    ImGui.SliderInt("Repeat sender header after (minutes)", ref c.BeaconMessengerHeaderMinutes, 1, 5);
                }
                ImGui.SliderInt("Sender header size", ref c.BeaconMessengerHeaderPercent, 65, 100, "%d%%");
                ImGuiUtil.HelpText("Remember each side independently to avoid repeated names during rapid replies. Headers return for different senders, channels, timestamp breaks or after the selected interval. Smaller headers use a cached font; message text keeps its original size. Turn grouping and names-above off for the previous layout.");
            }
            else ImGui.TextDisabled("Enable Messenger under Chat layout to configure grouping.");
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(c.BeaconAccent, "World visibility");
            ImGui.Checkbox("Show other players' worlds", ref c.BeaconConversationWorlds);
            ImGui.Checkbox("Show my own world in messages", ref c.BeaconOwnWorld);
            ImGuiUtil.HelpText("Independent display options for old and new messages. The game may omit world names for local or same-world players; ChatBeacon adds them when the original player identity contains a valid world. Your own world is controlled separately. Tell headers show the other person's identity. Full names and world IDs are retained for tells, archives and player links. Identical names on different worlds still show their worlds in the conversation list.");
            return;
        }
        if (page == 4)
        {
            if (c.BeaconMessengerAllChats) DrawChannelLayouts();
            else ImGui.TextDisabled("Enable Messenger under Chat layout to use channel-specific layouts.");
            return;
        }
        if (page == 5)
        {
            ImGui.TextColored(c.BeaconAccent, "Message bubbles");
            ImGui.Checkbox("Custom message bubble colors", ref c.BeaconCustomBubbleColors);
            if (c.BeaconCustomBubbleColors)
            {
                ImGui.ColorEdit4("Incoming bubble", ref c.BeaconIncomingBubbleColor);
                ImGui.ColorEdit4("Outgoing bubble", ref c.BeaconOutgoingBubbleColor);
                if (ImGui.Button("Match current theme##bubble-colors"))
                {
                    c.BeaconIncomingBubbleColor = c.BeaconControlColor with { W = .85f };
                    c.BeaconOutgoingBubbleColor = System.Numerics.Vector4.Lerp(c.BeaconControlColor, c.BeaconAccent, .08f) with { W = .85f };
                }
            }
            ImGui.SliderFloat("Bubble roundness", ref c.BeaconBubbleRounding, 0f, 18f, "%.0f");
            ImGuiUtil.HelpText("Bubble colors and roundness also apply to Messenger-style private windows. Hover a bubble to highlight it; custom colors are preserved when idle.");
            return;
        }
        if (page == 6)
        {
            ImGui.Checkbox("ChatBeacon theme", ref c.BeaconThemeEnabled);
            ImGuiUtil.HelpText("When enabled, these colors take priority over the older custom ImGui style for chat windows.");
            ImGui.Spacing();
            ImGui.TextColored(c.BeaconAccent, "Your color palette");
            ImGui.ColorEdit4("Accent / headings", ref c.BeaconAccent, ImGuiColorEditFlags.NoAlpha);
            if (ImGui.IsItemHovered()) ImGuiUtil.Tooltip("Color used for headings, checkmarks and other accent details.");
            ImGui.ColorEdit4("Selected tab", ref c.BeaconTabColor, ImGuiColorEditFlags.NoAlpha);
            if (ImGui.IsItemHovered()) ImGuiUtil.Tooltip("Background of your active channel or conversation.");
            ImGui.ColorEdit4("Input boxes & buttons", ref c.BeaconControlColor, ImGuiColorEditFlags.NoAlpha);
            ImGui.ColorEdit4("Glow / outline", ref c.BeaconGlowColor, ImGuiColorEditFlags.NoAlpha);
            ImGui.SliderFloat("Glow intensity", ref c.BeaconGlowStrength, 0f, 1f, "%.2f");
            ImGuiUtil.HelpText("Adjusts the outline around selected tabs and windows. Set to zero if you prefer no glow.");
            ImGui.Checkbox("Separate PM window color", ref c.BeaconSeparatePrivateColor);
            ImGuiUtil.HelpText("Give private-message pop-out windows their own background color. This only changes appearance; it does not create or open PM windows.");
            if (c.BeaconSeparatePrivateColor) ImGui.ColorEdit4("PM window background", ref c.BeaconPrivateColor, ImGuiColorEditFlags.NoAlpha);
            if (ImGui.Button("Amber")) Palette(c, new(1f,.63f,.25f,1), new(.075f,.085f,.105f,1));
            ImGui.SameLine(); if (ImGui.Button("Lavender")) Palette(c, new(.76f,.57f,1f,1), new(.09f,.065f,.13f,1));
            ImGui.SameLine(); if (ImGui.Button("Rose")) Palette(c, new(1f,.48f,.70f,1), new(.12f,.07f,.105f,1));
            ImGui.SameLine(); if (ImGui.Button("Ocean")) Palette(c, new(.35f,.76f,1f,1), new(.055f,.10f,.14f,1));
            ImGui.SameLine(); if (ImGui.Button("Reset palette"))
            {
                var d = new Configuration();
                c.BeaconAccent=d.BeaconAccent; c.BeaconBackground=d.BeaconBackground; c.BeaconTabColor=d.BeaconTabColor;
                c.BeaconControlColor=d.BeaconControlColor; c.BeaconGlowColor=d.BeaconGlowColor; c.BeaconGlowStrength=d.BeaconGlowStrength;
                c.BeaconPrivateColor=d.BeaconPrivateColor; c.BeaconSeparatePrivateColor=d.BeaconSeparatePrivateColor;
            }
            using (var preview = new BeaconTheme(c))
            {
                ImGui.TextColored(c.BeaconAccent, "A little preview");
                ImGui.Selectable("Selected conversation##palette-preview", true);
                BeaconTheme.DrawGlow(c, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                ImGui.Button("Reply box preview");
            }
            ImGui.ColorEdit4("Chat background color", ref c.BeaconBackground, ImGuiColorEditFlags.NoAlpha);
            ImGui.SliderFloat("Chat background opacity", ref c.WindowAlpha, 0f, 100f, "%.0f%%");
            ImGui.TextWrapped("0% = transparent chat background. Text and input controls stay readable. Save to apply. Docked or detached windows may follow ImGui/OS background rules.");
            return;
        }
        if (page == 7)
        {
            ImGui.TextColored(c.BeaconAccent, "Friend markers and sync tags");
            ImGui.Checkbox("Friend hearts", ref c.BeaconFriends);
            ImGuiUtil.HelpText("Show a heart (or your chosen symbol) next to names on your FFXIV friends list. FriendBeacon is not required.");
            ImGui.ColorEdit4("Friend heart color", ref c.BeaconFriendColor);
            ImGui.InputText("Friend symbol", ref c.BeaconFriendSymbol, 24);
            ImGui.Checkbox("Sync service tags", ref c.BeaconSync);
            ImGuiUtil.HelpText("Optional and off by default. Enable to show Lightless, PlayerSync and Snowcloak tags. Sync metadata refreshes are skipped when disabled; friend hearts are independent.");
            ImGui.InputText("Lightless symbol", ref c.BeaconLightlessSymbol, 24);
            ImGui.ColorEdit4("Lightless tag color", ref c.BeaconLightlessColor);
            ImGui.InputText("PlayerSync symbol", ref c.BeaconPlayerSyncSymbol, 24);
            ImGui.ColorEdit4("PlayerSync tag color", ref c.BeaconPlayerSyncColor);
            ImGui.InputText("Snowcloak symbol", ref c.BeaconSnowcloakSymbol, 24);
            ImGui.ColorEdit4("Snowcloak tag color", ref c.BeaconSnowcloakColor);
            ImGui.TextWrapped("Tags show current friendship and currently handled loaded sync characters, not historical sync status. No FriendBeacon or Sync Manager dependency.");
            ImGui.TextWrapped(plugin.Social.Status);
            ImGui.TextDisabled("Save to apply changes. Original channel colors are preserved.");
            return;
        }
        if (page == 8)
        {
            ImGui.TextColored(c.BeaconAccent, "Conversations and pop-outs");
            ImGui.Checkbox("Separate conversation list", ref c.BeaconConversationList);
            ImGuiUtil.HelpText("Creates a named conversation for each person who sends you a tell (PM), even if pop-outs are off. In sidebar mode these appear under Conversations. Click to read or bring the existing window forward; right-click to pop it out. Private chats restore saved tells independently of the general chat history limit; use Find conversations for older history.");
            ImGui.Checkbox("Keep typing after sending a PM", ref c.BeaconKeepPrivateInputAfterSend);
            ImGuiUtil.HelpText("Optional: after sending a message in a private pop-out, return keyboard focus to its input automatically. Escape or clicking elsewhere releases input. Main chat and explicit commands keep their normal behavior.");
            ImGui.Checkbox("Enter returns to last active PM window", ref c.BeaconPreferPrivateInput);
            ImGuiUtil.HelpText("After sending a PM, press Enter again to type in that same window. Click the main chat or use a channel shortcut to switch back. Incoming messages never select a PM automatically.");
            ImGui.Checkbox("Preview long PM drafts", ref c.BeaconLongPrivateDraftPreview);
            ImGuiUtil.HelpText("When your draft is wider than the input box, show a wrapped, scrollable preview above it. Hover the input for the complete draft in smaller windows. Enter still sends normally.");
            ImGui.Checkbox("Messenger-style PM windows", ref c.BeaconMessengerPrivateLayout);
            ImGuiUtil.HelpText("Private pop-out tell windows become cleaner chat bubbles with less repeated name spam. Time separators appear at most every five minutes (or on a new day); hover a bubble for its exact time. The main chat's Messenger layout is controlled separately under Chat layout. If Messenger is selected there, all ordinary channel windows use bubbles even when this private-window option is off.");
            ImGui.Checkbox("Automatically pop out incoming tells", ref c.BeaconAutoTellPopouts);
            ImGuiUtil.HelpText("Open a separate movable reply window when someone new sends you a tell. Messages from that person reuse the same window.");
            ImGui.Checkbox("Automatically pop out outgoing tells", ref c.BeaconAutoOutgoingTellPopouts);
            ImGuiUtil.HelpText("Optional: when you send a tell from normal chat, open or reopen that recipient's private window. Existing windows are reused and keyboard focus is not requested. Off by default.");
            if (c.BeaconAutoTellPopouts)
            {
                ImGui.Checkbox("Reopen closed conversations on a new tell", ref c.BeaconReopenTellPopouts);
                ImGuiUtil.HelpText("Closing a PM window docks the same conversation without deleting history. Their next incoming tell opens it again if enabled.");
            }
            if (c.BeaconAutoTellPopouts || c.BeaconAutoOutgoingTellPopouts)
            {
                ImGui.SliderInt("Maximum private windows", ref c.BeaconMaxTellPopouts, 1, 20);
                ImGuiUtil.HelpText("Limits automatic pop-outs, not incoming messages. Extra tells still appear in normal chat and history. New windows do not request keyboard focus.");
            }
            return;
        }
        if (page == 2)
        {
            ImGui.TextColored(c.BeaconAccent, "Mentions");
            ImGui.TextDisabled("Someone said your name. Probably innocent.");
            ImGui.Checkbox("Mention marker", ref c.BeaconMentions);
            ImGuiUtil.HelpText("Adds an @ marker to messages matching your character name or the nicknames below.");
            ImGui.InputTextWithHint("Nicknames", "Comma-separated words or names", ref c.BeaconKeywords, 256);
            ImGui.ColorEdit4("Mention color", ref c.BeaconMentionColor);
            ImGui.Checkbox("Highlight mentioned messages", ref c.BeaconMentionHighlight);
            if (c.BeaconMentionHighlight)
            {
                ImGui.SliderFloat("Mention highlight opacity", ref c.BeaconMentionHighlightOpacity, 0f, .4f, "%.2f");
                ImGui.Checkbox("Mention accent bar", ref c.BeaconMentionAccentBar);
            }
            ImGuiUtil.HelpText("Disable the highlight to keep only the @ marker. Screenshot mode hides mention highlights.");
            ImGui.TextWrapped("Matches your full character name or custom text, ignoring case. A match is not proof a message was directed at you.");
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(c.BeaconAccent, "Default alerts");
            ImGui.Checkbox("Quiet mode", ref c.BeaconQuiet);
            ImGuiUtil.HelpText("Mutes ChatBeacon's automatic social sounds without disabling messages, visual markers or PM windows.");
            c.BeaconTellAudio ??= BeaconSoundChoice.Legacy(c.BeaconTellWav);
            c.BeaconMentionAudio ??= BeaconSoundChoice.Legacy(c.BeaconMentionWav);
            c.BeaconFriendAudio ??= BeaconSoundChoice.Legacy(c.BeaconFriendWav);
            ImGui.Checkbox("Incoming tell sound", ref c.BeaconTellSound);
            BeaconSoundEditor.Draw(c, plugin, "tell", c.BeaconTellAudio, 0);
            ImGui.Separator();
            ImGui.Checkbox("Mention sound", ref c.BeaconMentionSound);
            BeaconSoundEditor.Draw(c, plugin, "mention", c.BeaconMentionAudio, 1);
            ImGui.Separator();
            ImGui.Checkbox("Friend message sound", ref c.BeaconFriendSound);
            BeaconSoundEditor.Draw(c, plugin, "friend", c.BeaconFriendAudio, 2);
            ImGui.Separator();
            ImGui.Checkbox("Party chat sound", ref c.BeaconPartySound);
            ImGuiUtil.HelpText("Plays for regular party chat and, by default, cross-world party. Customize cross-world party separately below if you like.");
            c.BeaconPartyAudio ??= c.SoundFor(3).Clone();
            BeaconSoundEditor.Draw(c, plugin, "party", c.BeaconPartyAudio, 3);
            ImGui.TextWrapped(plugin.Social.SoundStatus);
            ImGui.TextWrapped("Test buttons work without enabling automatic alerts, including in quiet mode. Save to apply. Automatic alerts share a 2.5-second cooldown; one alert per message: tells, then mentions, then channel-specific alerts, then friend alerts. Own messages, combat/system spam and unidentifiable senders do not trigger channel sounds.");
            return;
        }
        if (page == 9)
        {
            DrawChannelSounds();
            ImGui.Spacing();
            ImGuiUtil.HelpText("Quiet mode and the default alert sounds are under Mentions & sounds.");
            return;
        }
        if (page == 10)
        {
            DrawConversationSounds();
            ImGui.Spacing();
            ImGuiUtil.HelpText("The default incoming tell sound is under Mentions & sounds.");
            return;
        }
    }
}

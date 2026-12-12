using System.Numerics;
using ChatTwo.Code;
using Dalamud.Interface.Utility.Raii;
using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;

namespace ChatTwo.Ui.SettingsTabs;

public sealed class ChatColours : ISettingsTab
{
    private Plugin Plugin { get; }
    private Configuration Mutable { get; }

    public string Name => Language.Options_ChatColours_Tab + "###tabs-chat-colours";

    public ChatColours(Plugin plugin, Configuration mutable)
    {
        Plugin = plugin;
        Mutable = mutable;

        #if DEBUG
        // Users can set colours for ExtraChat linkshells in the ExtraChat plugin directly.
        var sortable = ChatTypeExt.SortOrder
            .SelectMany(entry => entry.Item2)
            .Where(type => !type.IsGm() && !type.IsExtraChatLinkshell())
            .ToHashSet();
        var total = Enum.GetValues<ChatType>()
            .Where(type => !type.IsGm() && !type.IsExtraChatLinkshell())
            .ToHashSet();
        if (sortable.Count != total.Count)
        {
            Plugin.Log.Warning($"There are {sortable.Count} sortable channels, but there are {total.Count} total channels.");
            total.ExceptWith(sortable);
        }
        #endif
    }

    private string personFilter = "";

    private void DrawPersonalColors()
    {
        var c = Mutable;
        ImGui.TextColored(c.BeaconAccent, "Names & message text");
        ImGui.Checkbox("Separate message text color", ref c.BeaconSeparateMessageColor);
        if (c.BeaconSeparateMessageColor)
            ImGui.ColorEdit4("Message text", ref c.BeaconMessageTextColor, ImGuiColorEditFlags.NoAlpha);
        ImGuiUtil.HelpText("Keep the original channel colors on names while ordinary message text uses a neutral color. Links, explicit game colors, icons and system messages keep their original appearance.");
        ImGui.Checkbox("Custom default name color", ref c.BeaconCustomNameColor);
        if (c.BeaconCustomNameColor)
            ImGui.ColorEdit4("Default player name", ref c.BeaconNameColor, ImGuiColorEditFlags.NoAlpha);
        ImGui.Checkbox("Custom friend name color", ref c.BeaconCustomFriendNameColor);
        if (c.BeaconCustomFriendNameColor)
            ImGui.ColorEdit4("Friends' names", ref c.BeaconFriendNameColor, ImGuiColorEditFlags.NoAlpha);

        var channel = (c.ChatColours.TryGetValue(ChatType.Party, out var rgba)
            ? ColourUtil.RgbaToVector4(rgba)
            : ColourUtil.RgbaToVector4(ChatType.Party.DefaultColor())) ?? Vector4.One;
        var normal = c.BeaconCustomNameColor ? c.BeaconNameColor : channel;
        var friend = c.BeaconCustomFriendNameColor ? c.BeaconFriendNameColor : normal;
        var body = c.BeaconSeparateMessageColor ? c.BeaconMessageTextColor : channel;
        ImGui.TextColored(normal, "[Example Player]");
        ImGui.SameLine(); ImGui.TextColored(body, "Hello there!");
        ImGui.TextColored(friend, "[Example Friend]");
        ImGui.SameLine(); ImGui.TextColored(body, "Professional yapping.");

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Personal name colors"))
        {
            ImGuiUtil.HelpText("Give each friend their own color. You can also right-click a linked player name in chat and choose Personal chat name color. Personal colors take priority over friend, default and channel colors.");
            if (PlayerUtil.ScreenshotMode || !Plugin.ClientState.IsLoggedIn || Plugin.ClientState.IsPvP)
            {
                ImGui.TextDisabled("Personal names are hidden in this game state.");
            }
            else
            {
                c.BeaconPersonalNameColors ??= new(StringComparer.Ordinal);
                var people = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var p in Plugin.Social.FriendNames())
                {
                    string world = Sheets.WorldSheet.TryGetRow(p.World, out var row) ? row.Name.ToString() : p.World.ToString();
                    people[BeaconSoundChoice.ConversationKey(p.Name, p.World)] = p.Name + " @ " + world;
                }
                foreach (var key in c.BeaconPersonalNameColors.Keys)
                {
                    if (people.ContainsKey(key)) continue;
                    int sep = key.IndexOf(':');
                    if (sep > 0 && uint.TryParse(key[..sep], out var worldId))
                    {
                        string world = Sheets.WorldSheet.TryGetRow(worldId, out var row) ? row.Name.ToString() : worldId.ToString();
                        people[key] = key[(sep + 1)..] + " @ " + world;
                    }
                    else people[key] = key;
                }
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##personal-name-search", "Find a friend...", ref personFilter, 128);
                if (people.Count == 0) ImGui.TextDisabled("No friends or personal colors found yet.");
                using var child = ImRaii.Child("##personal-color-list", new Vector2(-1, 220));
                if (child.Success)
                {
                    foreach (var person in people.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
                    {
                        if (!person.Value.Contains(personFilter, StringComparison.OrdinalIgnoreCase)) continue;
                        using var id = ImRaii.PushId(person.Key);
                        bool custom = c.BeaconPersonalNameColors.TryGetValue(person.Key, out var color);
                        if (!custom) color = friend;
                        if (ImGui.ColorEdit4(person.Value + "###name-color", ref color, ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.NoInputs))
                            c.BeaconPersonalNameColors[person.Key] = color with { W = 1f };
                        if (custom)
                        {
                            ImGui.SameLine();
                            if (ImGui.SmallButton("Reset")) c.BeaconPersonalNameColors.Remove(person.Key);
                        }
                    }
                }
            }
        }
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(c.BeaconAccent, "Original channel colors");
    }

    public void Draw(bool changed)
    {
        DrawPersonalColors();
        foreach (var (_, types) in ChatTypeExt.SortOrder)
        {
            foreach (var type in types)
            {
                if (ImGuiUtil.IconButton(FontAwesomeIcon.UndoAlt, $"{type}", Language.Options_ChatColours_Reset))
                    Mutable.ChatColours.Remove(type);

                ImGui.SameLine();

                if (ImGuiUtil.IconButton(FontAwesomeIcon.LongArrowAltDown, $"{type}", Language.Options_ChatColours_Import))
                {
                    var gameColour = Plugin.Functions.Chat.GetChannelColor(type);
                    Mutable.ChatColours[type] = gameColour ?? type.DefaultColor() ?? 0;
                }

                ImGui.SameLine();

                var vec = Mutable.ChatColours.TryGetValue(type, out var colour)
                    ? ColourUtil.RgbaToVector3(colour)
                    : ColourUtil.RgbaToVector3(type.DefaultColor() ?? 0);
                if (ImGui.ColorEdit3(type.Name(), ref vec, ImGuiColorEditFlags.NoInputs))
                    Mutable.ChatColours[type] = ColourUtil.Vector3ToRgba(vec);
            }
        }

        ImGui.Spacing();
    }
}

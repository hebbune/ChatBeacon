using System.Numerics;
using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;

namespace ChatTwo.Ui.SettingsTabs;

public sealed class Emote : ISettingsTab
{
    private readonly Plugin Plugin;
    private Configuration Mutable { get; }

    public string Name => Language.Options_Emote_Tab + "###tabs-emote";

    private static SearchSelector.SelectorPopupOptions? WordPopupOptions;

    public Emote(Plugin plugin, Configuration mutable)
    {
        Plugin = plugin;
        Mutable = mutable;

        WordPopupOptions = new SearchSelector.SelectorPopupOptions
        {
            FilteredSheet = EmoteCache.SortedCodeArray.Concat(BeaconEmoji.Regular.Keys).Distinct(StringComparer.Ordinal).Where(w => !Mutable.BlockedEmotes.Contains(w)).ToArray()
        };
    }

    private SearchSelector.SelectorPopupOptions RefillSheet()
    {
        return new SearchSelector.SelectorPopupOptions
        {
            FilteredSheet = EmoteCache.SortedCodeArray.Concat(BeaconEmoji.Regular.Keys).Distinct(StringComparer.Ordinal).Where(w => !Mutable.BlockedEmotes.Contains(w)).ToArray()
        };
    }

    public void Draw(bool changed)
    {
        using var wrap = ImRaii.TextWrapPos(0.0f);

        ImGuiUtil.OptionCheckbox(ref Mutable.ShowEmotes, Language.Options_ShowEmotes_Name, Language.Options_ShowEmotes_Desc);
        ImGui.Checkbox("Legacy bare-word emotes", ref Mutable.BeaconLegacyBareEmotes);
        ImGuiUtil.HelpText("Off by default: type :hello: to use an emote; typing hello stays text. Legacy mode also recognizes bare BetterTTV names for Chat 2 compatibility.");
        ImGui.Checkbox("Search for missing BetterTTV emotes (XIV Messenger compatibility)", ref Mutable.BeaconSearchUnknownEmotes);
        ImGuiUtil.HelpText("Opt-in: send only explicit unknown :emote: names to BetterTTV, not the full message or sender. Search in the background, at most 64 distinct names per plugin session. Unknown or unavailable emotes stay text. Newly received messages are recognized; previously stored plain text is unchanged.");
        if (Mutable.BeaconSearchUnknownEmotes)
        {
            ImGui.TextDisabled(Mutable.BeaconSearchUnknownEmotes != Plugin.Config.BeaconSearchUnknownEmotes
                ? "Save settings to activate remote lookup."
                : "Remote lookup: " + RemoteEmoteLookup.Status);
        }
        if (ImGui.Button("Import local XIV Messenger emote catalogue"))
            MessengerEmoteImport.Begin(Plugin.Interface.ConfigDirectory.FullName);
        ImGuiUtil.HelpText("Optional: read only the two BetterTTV name-to-file maps from a local Messenger configuration; save a separate sanitized catalogue. Reload ChatBeacon to apply. No chats, settings or images are copied. The saved MessengerEmoteCatalog.json contains only emote codes, IDs and types.");
        ImGui.TextDisabled(MessengerEmoteImport.Status);
        ImGui.TextWrapped(BeaconEmoji.Attribution);
        ImGui.TextWrapped("https://github.com/twitter/twemoji | https://creativecommons.org/licenses/by/4.0/");
        ImGui.Spacing();

        ImGui.TextUnformatted(Language.Options_Emote_BlockedEmotes);
        ImGui.Spacing();

        WordPopupOptions ??= RefillSheet();
        if (EmoteCache.State is EmoteCache.LoadingState.Done && WordPopupOptions.FilteredSheet.Length == 0)
            WordPopupOptions = RefillSheet();

        var buttonWidth = ImGui.GetContentRegionAvail().X / 3;
        using (Plugin.FontManager.FontAwesome.Push())
            ImGui.Button(FontAwesomeIcon.Plus.ToIconString(), new Vector2(buttonWidth, 0));

        if (SearchSelector.SelectorPopup("WordAddPopup", out var newWord, WordPopupOptions))
            Mutable.BlockedEmotes.Add(newWord);

        using(var table = ImRaii.Table("##BlockedWords", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInner))
        {
            if (table)
            {
                ImGui.TableSetupColumn(Language.Options_Emote_EmoteTable);
                ImGui.TableSetupColumn("##Del", ImGuiTableColumnFlags.WidthStretch, 0.07f);

                ImGui.TableHeadersRow();

                var copiedList = Mutable.BlockedEmotes.ToArray();
                foreach (var word in copiedList)
                {
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(word);

                    ImGui.TableNextColumn();
                    if (ImGuiUtil.Button($"##{word}Del", FontAwesomeIcon.Trash, !ImGui.GetIO().KeyCtrl))
                        Mutable.BlockedEmotes.Remove(word);
                }
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextUnformatted(Language.Options_Emote_EmoteStats);
        ImGui.Spacing();

        if (EmoteCache.State is EmoteCache.LoadingState.Done)
            ImGui.TextColored(ImGuiColors.HealerGreen, Language.Options_Emote_Ready);
        else
            ImGui.TextColored(ImGuiColors.DPSRed, Language.Options_Emote_NotReady);

        ImGui.TextUnformatted($"{Language.Options_Emote_Loaded} {EmoteCache.SortedCodeArray.Length}");
        using (var emoteTable = ImRaii.Table("##LoadedEmotes", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInner))
        {
            if (emoteTable)
            {
                ImGui.TableSetupColumn("##word1");
                ImGui.TableSetupColumn("##word2");
                ImGui.TableSetupColumn("##word3");
                ImGui.TableSetupColumn("##word4");
                ImGui.TableSetupColumn("##word5");

                foreach (var word in EmoteCache.SortedCodeArray)
                {
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(word);
                }
            }
        }
    }
}

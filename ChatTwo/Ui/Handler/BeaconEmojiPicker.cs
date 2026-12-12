using System.Numerics;
using System.Text;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace ChatTwo.Ui.Handler;

/// <summary>Per-input picker. It inserts text into the draft, never sends it.</summary>
internal sealed class BeaconEmojiPicker
{
    private const int PageSize = 24;
    private string query = "";
    private bool regular = true;
    private int page;
    private string? hoverCode;
    private long hoverSince;
    private string notice = "";

    internal void DrawButton(InputHandler input, Tab tab)
    {
        if (ImGuiUtil.IconButton(FontAwesomeIcon.Smile, "cb-emoji", "Emojis & emotes"))
        {
            notice = "";
            ImGui.OpenPopup("##cb-emoji-picker");
        }

        using var popup = ImRaii.Popup("##cb-emoji-picker");
        if (!popup.Success) { hoverCode = null; return; }
        ImGui.TextColored(Plugin.Config.BeaconAccent, "Express yourself!");
        if (ImGui.RadioButton("Emoji", regular)) { regular = true; page = 0; }
        ImGui.SameLine();
        if (ImGui.RadioButton("BetterTTV", !regular)) { regular = false; page = 0; }
        ImGui.SetNextItemWidth(300f);
        if (ImGui.InputTextWithHint("##cb-emoji-search", "Search by name...", ref query, 128)) page = 0;

        var blocked = Plugin.Config.BlockedEmotes;
        var entries = (regular
            ? BeaconEmoji.Regular.Keys.Select(k => (Shortcode: k, Code: BeaconEmoji.Prefix + k))
            : EmoteCache.SortedCodeArray.Where(BeaconEmoji.IsSafeCode)
                .Select(k => (Shortcode: BeaconEmoji.BttvShortcode(k), Code: k)))
            .Where(e => !blocked.Contains(e.Code) && !blocked.Contains(e.Shortcode) &&
                e.Shortcode.Contains(query.Trim().Trim(':'), StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (!regular && EmoteCache.State != EmoteCache.LoadingState.Done)
            ImGui.TextDisabled("BetterTTV catalogue is loading or unavailable.");
        if (entries.Length == 0)
        {
            ImGui.TextDisabled("Nothing found. Even emojis have boundaries.");
            return;
        }
        int pages = Math.Max(1, (entries.Length + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 0, pages - 1);
        using (ImRaii.Disabled(page == 0))
            if (ImGui.Button("<##emoji-page")) page--;
        ImGui.SameLine();
        ImGui.TextDisabled($"Page {page + 1}/{pages}  |  {entries.Length} results");
        ImGui.SameLine();
        using (ImRaii.Disabled(page + 1 >= pages))
            if (ImGui.Button(">##emoji-page")) page++;
        ImGui.Separator();
        bool hoveredAny = false;
        if (regular)
        {
            using var grid = ImRaii.Table("##regular-emoji-grid", 6, ImGuiTableFlags.SizingFixedSame);
            if (grid.Success)
            {
                for (int i = page * PageSize; i < Math.Min(entries.Length, (page + 1) * PageSize); i++)
                {
                    var entry = entries[i];
                    ImGui.TableNextColumn();
                    using var itemId = ImRaii.PushId(entry.Code);
                    var image = EmoteCache.GetEmote(entry.Code);
                    bool clicked;
                    if (image is { IsLoaded: true, Failed: false })
                    {
                        image.Draw(new Vector2(36, 36));
                        clicked = ImGui.IsItemClicked();
                    }
                    else
                        clicked = ImGui.Button(entry.Shortcode + "##emoji", new Vector2(48, 36));
                    if (ImGui.IsItemHovered()) ImGuiUtil.Tooltip(":" + entry.Shortcode + ":");
                    if (clicked && Insert(input, tab, entry.Shortcode)) { ImGui.CloseCurrentPopup(); return; }
                }
            }
            ImGui.TextDisabled(BeaconEmoji.Attribution);
        }
        else
        {
            ImGui.TextDisabled("Hover a name to preview; click to insert.");
            using var list = ImRaii.Child("##bttv-emoji-list", new Vector2(300f, 240f));
            if (list.Success)
            {
                for (int i = page * PageSize; i < Math.Min(entries.Length, (page + 1) * PageSize); i++)
                {
                    var entry = entries[i];
                    using var itemId = ImRaii.PushId(entry.Code);
                    if (ImGui.Selectable(":" + entry.Shortcode + ":" + (EmoteCache.IsAnimated(entry.Code) ? "  [GIF]" : "")))
                    {
                        if (Insert(input, tab, entry.Shortcode)) { ImGui.CloseCurrentPopup(); return; }
                    }
                    if (ImGui.IsItemHovered())
                    {
                        hoveredAny = true;
                        if (hoverCode != entry.Code) { hoverCode = entry.Code; hoverSince = Environment.TickCount64; }
                        // Don't fetch a whole page of animated images; only preview a deliberate hover.
                        if (Environment.TickCount64 - hoverSince >= 350)
                        {
                            using var tip = ImRaii.Tooltip();
                            ImGui.TextUnformatted(":" + entry.Shortcode + ":");
                            var image = EmoteCache.GetEmote(entry.Code);
                            if (image is { IsLoaded: true, Failed: false }) image.Draw(new Vector2(64, 64));
                            else ImGui.TextDisabled(image is { Failed: true } ? "Preview unavailable" : "Loading preview...");
                        }
                    }
                }
            }
        }
        if (!hoveredAny) hoverCode = null;
        if (!string.IsNullOrEmpty(notice)) ImGui.TextWrapped(notice);
        ImGui.TextDisabled("Inserts a shortcode. Enter sends your message as usual.");
    }

    private bool Insert(InputHandler input, Tab tab, string shortcode)
    {
        if (tab.InputDisabled) return false;
        var draft = input.ChatInput;
        var token = ":" + shortcode + ":";
        // Append safely instead of splitting a UTF-8 cursor position or replacing a draft.
        var next = draft + (draft.Length > 0 && !char.IsWhiteSpace(draft[^1]) ? " " : "") + token + " ";
        if (Encoding.UTF8.GetByteCount(next) >= InputHandler.DraftBufferSize)
        {
            notice = "Your draft is too long for another emoji.";
            return false;
        }
        input.ChatInput = next;
        input.ActivatePos = Encoding.UTF8.GetByteCount(next);
        input.Activate = true;
        return true;
    }
}

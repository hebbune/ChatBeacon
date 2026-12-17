using System.Numerics;
using System.Text;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace ChatTwo.Ui.Handler;

/// <summary>Per-input picker. Inserts text into the draft, never sends it.</summary>
internal sealed class BeaconEmojiPicker
{
    private const int PageSize = 24;
    private const int Columns = 8;
    private const float CellGap = 4f;
    private float panelWidth = 300f;
    private enum Category { GameSymbols, Emoji, BetterTTV }
    private string query = "";
    private Category category;
    private int page;
    private string? hoverCode;
    private long hoverSince;
    private string notice = "";

    // Rebuild only when the effective query, category, catalogue or blocklist
    // changes. Drop the snapshot when the popup closes; no hidden picker work.
    private (string Shortcode, string Code)[]? cachedEntries;
    private string cachedFilter = "";
    private bool cachedRegular;
    private string[]? cachedCatalogue;
    private HashSet<string>? cachedBlocked;

    private void ReleaseEntries()
    {
        cachedEntries = null;
        cachedCatalogue = null;
        cachedBlocked = null;
        cachedFilter = "";
    }

    private (string Shortcode, string Code)[] GetEntries(bool regular, string filter)
    {
        var catalogue = regular ? null : EmoteCache.SortedCodeArray;
        var blocked = Plugin.Config.BlockedEmotes;
        if (cachedEntries != null &&
            RegressionPolicy.PickerInputsMatch(cachedRegular, regular, cachedFilter, filter,
                cachedCatalogue, catalogue, cachedBlocked, blocked))
            return cachedEntries;

        var entries = (regular
            ? Priority.Where(BeaconEmoji.Regular.ContainsKey).Concat(BeaconEmoji.Regular.Keys).Distinct(StringComparer.Ordinal)
                .Select(k => (Shortcode: k, Code: BeaconEmoji.Prefix + k))
            : catalogue!.Where(BeaconEmoji.IsSafeCode)
                .Select(k => (Shortcode: BeaconEmoji.BttvShortcode(k), Code: k)))
            .Where(e => !blocked.Contains(e.Code) && !blocked.Contains(e.Shortcode) &&
                e.Shortcode.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        cachedRegular = regular;
        cachedFilter = filter;
        cachedCatalogue = catalogue;
        cachedBlocked = new HashSet<string>(blocked, blocked.Comparer);
        cachedEntries = entries;
        return entries;
    }

    // Put the most useful hearts and reactions on page one, without changing shortcodes.
    private static readonly string[] Priority =
    [
        "heart", "pink_heart", "purple_heart", "blue_heart", "broken_heart", "love",
        "smile", "grin", "joy", "laugh", "wink", "blush",
        "heart_eyes", "kiss", "pleading", "sob", "thinking", "sparkles",
        "thumbsup", "wave", "hug", "fire", "skull", "cat"
    ];

    // Characters supported by the game font; send the literal symbol, not a plugin shortcode.
    private static readonly (string Name, string Symbol)[] GameSymbols =
    [
        ("heart", "♥"), ("outline heart", "♡"), ("star", "★"), ("outline star", "☆"),
        ("music note", "♪"), ("double music note", "♫"), ("diamond", "◆"), ("outline diamond", "◇"),
        ("club", "♣"), ("spade", "♠"), ("circle", "●"), ("outline circle", "○"),
        ("square", "■"), ("outline square", "□"), ("triangle up", "▲"), ("triangle down", "▼"),
        ("right arrow", "→"), ("left arrow", "←"), ("up arrow", "↑"), ("down arrow", "↓"),
        ("double arrow", "⇔"), ("reference mark", "※"), ("high quality", "\uE03C"), ("collectible", "\uE03D")
    ];

    private void SelectCategory(Category next)
    {
        if (category == next) return;
        category = next;
        page = 0;
        query = "";
        hoverCode = null;
        notice = "";
    }

    private void WrappedMuted(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + panelWidth);
        try { ImGui.TextUnformatted(text); }
        finally { ImGui.PopTextWrapPos(); }
    }

    internal void DrawButton(InputHandler input, Tab tab)
    {
        if (ImGuiUtil.IconButton(FontAwesomeIcon.Smile, "cb-emoji", "Emojis & game symbols"))
        {
            SelectCategory(Category.GameSymbols);
            query = "";
            page = 0;
            hoverCode = null;
            notice = "";
            ImGui.OpenPopup("##cb-emoji-picker");
        }

        ImGuiUtil.PinNextWindowToCurrentViewport();
        using var popup = ImRaii.Popup("##cb-emoji-picker");
        if (!popup.Success) { hoverCode = null; if (cachedEntries != null) ReleaseEntries(); return; }
        bool imagesEnabled = Plugin.Config.ShowEmotes;
        if (!imagesEnabled) SelectCategory(Category.GameSymbols);
        ImGui.TextColored(Plugin.Config.BeaconAccent, "Express yourself!");
        // Size the search and grid from the actual tab labels, so the popup
        // remains balanced at larger font sizes and doesn't leave a blank strip.
        var style = ImGui.GetStyle();
        panelWidth = MathF.Max(300f, ImGui.CalcTextSize("Game symbols").X +
            ImGui.CalcTextSize("Emoji").X + ImGui.CalcTextSize("BetterTTV").X +
            3f * (ImGui.GetFrameHeight() + style.ItemInnerSpacing.X) + 2f * style.ItemSpacing.X + 4f);
        float cellSize = MathF.Floor((panelWidth - (Columns - 1) * CellGap) / Columns);
        if (ImGui.RadioButton("Game symbols", category == Category.GameSymbols)) SelectCategory(Category.GameSymbols);
        ImGui.SameLine();
        using (ImRaii.Disabled(!imagesEnabled))
            if (ImGui.RadioButton("Emoji", category == Category.Emoji)) SelectCategory(Category.Emoji);
        ImGui.SameLine();
        using (ImRaii.Disabled(!imagesEnabled))
            if (ImGui.RadioButton("BetterTTV", category == Category.BetterTTV)) SelectCategory(Category.BetterTTV);

        ImGui.SetNextItemWidth(panelWidth);
        if (ImGui.InputTextWithHint("##cb-emoji-search", "Search by name...", ref query, 128)) page = 0;
        string filter = query.Trim().Trim(':');

        if (category == Category.GameSymbols)
        {
            if (cachedEntries != null) ReleaseEntries();
            var symbols = GameSymbols.Where(s => s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                (filter.Length > 0 && s.Symbol.Contains(filter, StringComparison.Ordinal))).ToArray();
            if (symbols.Length == 0) ImGui.TextDisabled("No matching symbols.");
            DrawPaging(symbols.Length);
            ImGui.Separator();
            for (int i = page * PageSize; i < Math.Min(symbols.Length, (page + 1) * PageSize); i++)
            {
                var entry = symbols[i];
                int col = (i - page * PageSize) % Columns;
                if (col != 0) ImGui.SameLine(0f, CellGap);
                using var itemId = ImRaii.PushId(entry.Name);
                if (ImGui.Button(entry.Symbol + "##symbol", new Vector2(cellSize, cellSize)) &&
                    Insert(input, tab, entry.Symbol, true)) { ImGui.CloseCurrentPopup(); return; }
                if (ImGui.IsItemHovered()) ImGuiUtil.Tooltip(entry.Name + " — " + entry.Symbol);
            }
            WrappedMuted("Native game symbols: visible without ChatBeacon.");
            if (!imagesEnabled) WrappedMuted("Image emotes are disabled in settings.");
            if (!string.IsNullOrEmpty(notice)) WrappedMuted(notice);
            return;
        }

        bool regular = category == Category.Emoji;
        var entries = GetEntries(regular, filter);

        if (!regular && EmoteCache.State != EmoteCache.LoadingState.Done)
            WrappedMuted("BetterTTV catalogue is loading or unavailable.");
        if (entries.Length == 0)
        {
            ImGui.TextDisabled("Nothing found. Even emojis have boundaries.");
            return;
        }
        DrawPaging(entries.Length);
        ImGui.Separator();
        bool hoveredAny = false;
        if (regular)
        {
            // Eight equal cells fill the same width as the search field.
            // The attribution wraps independently of the grid.
            for (int i = page * PageSize; i < Math.Min(entries.Length, (page + 1) * PageSize); i++)
            {
                var entry = entries[i];
                int col = (i - page * PageSize) % Columns;
                if (col != 0) ImGui.SameLine(0f, CellGap);
                using var itemId = ImRaii.PushId(entry.Code);
                var image = EmoteCache.GetEmote(entry.Code);
                bool clicked;
                if (image is { IsLoaded: true, Failed: false })
                {
                    image.Draw(new Vector2(cellSize, cellSize));
                    clicked = ImGui.IsItemClicked();
                }
                else
                {
                    string fallback = entry.Shortcode.Contains("heart", StringComparison.Ordinal) ? "♡" :
                        image is { Failed: true } ? "!" : "...";
                    clicked = ImGui.Button(fallback + "##emoji", new Vector2(cellSize, cellSize));
                }
                if (ImGui.IsItemHovered()) ImGuiUtil.Tooltip(":" + entry.Shortcode + ":");
                if (clicked && Insert(input, tab, entry.Shortcode)) { ImGui.CloseCurrentPopup(); return; }
            }
            WrappedMuted("Twemoji · CC BY 4.0");
            if (ImGui.IsItemHovered()) ImGuiUtil.Tooltip(BeaconEmoji.Attribution);
        }
        else
        {
            WrappedMuted("Hover a name to preview; click to insert.");
            using var list = ImRaii.Child("##bttv-emoji-list", new Vector2(panelWidth, 240f));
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
                        if (Environment.TickCount64 - hoverSince >= 350)
                        {
                            ImGuiUtil.PinNextWindowToCurrentViewport();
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
        if (!string.IsNullOrEmpty(notice)) WrappedMuted(notice);
        WrappedMuted("Click to insert. Enter sends as usual.");
    }

    private void DrawPaging(int count)
    {
        int pages = Math.Max(1, (count + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 0, pages - 1);
        using (ImRaii.Disabled(page == 0))
            if (ImGui.Button("<##emoji-page")) page--;
        ImGui.SameLine();
        ImGui.TextDisabled($"Page {page + 1}/{pages}  |  {count} results");
        ImGui.SameLine();
        using (ImRaii.Disabled(page + 1 >= pages))
            if (ImGui.Button(">##emoji-page")) page++;
    }

    private bool Insert(InputHandler input, Tab tab, string value, bool literal = false)
    {
        if (tab.InputDisabled) return false;
        var draft = input.ChatInput;
        var token = literal ? value : ":" + value + ":";
        var next = literal ? draft + token :
            draft + (draft.Length > 0 && !char.IsWhiteSpace(draft[^1]) ? " " : "") + token + " ";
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

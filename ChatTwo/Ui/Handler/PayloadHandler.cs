using System.Numerics;
using ChatTwo.Code;
using ChatTwo.GameFunctions.Types;
using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

using Action = System.Action;
using DalamudPartyFinderPayload = Dalamud.Game.Text.SeStringHandling.Payloads.PartyFinderPayload;
using ChatTwoPartyFinderPayload = ChatTwo.Util.PartyFinderPayload;

namespace ChatTwo.Ui.Handler;

public sealed class PayloadHandler
{
    private readonly string PopupId = "chat2-context-popup";

    private InputHandler InputHandler { get; }
    internal readonly MessageTextSelection TextSelection = new();
    private (Chunk, Payload?)? Popup { get; set; }

    // Initial context menus use a bounded, window-local draw-list overlay.
    // The original rich menu remains available through More actions.
    private (Chunk Chunk, Payload? Payload)? quickContext;
    private readonly List<(QuickAction Action, string Label)> quickActions = new(5);
    private Vector2 quickAnchor, quickMin, quickMax;
    private ulong quickOpenedFrame, lastContextFrame = ulong.MaxValue;
    private Guid contextTab;
    private float quickWidth, quickFontSize = -1f;
    private enum QuickAction { CopyMessage, CopyContent, CopyLink, OpenLink, More }

    internal bool QuickContextActive => quickContext.HasValue;

    internal void BeginContextFrame(Guid tab)
    {
        ulong frame = Plugin.Interface.UiBuilder.FrameCount;
        if (contextTab != tab || frame < lastContextFrame || frame - lastContextFrame > 1)
            CloseQuickContext();
        contextTab = tab;
        lastContextFrame = frame;
    }

    private void CloseQuickContext()
    {
        quickContext = null;
        quickActions.Clear();
        quickMin = quickMax = Vector2.Zero;
        quickFontSize = -1f;
    }

    internal bool IsQuickContextUnderMouse() => QuickContextActive &&
        RegressionPolicy.PointInPreview(ImGui.GetMousePos(), quickMin, quickMax);

    public bool HandleTooltips;
    public uint HoveredItem;
    public uint HoverCounter;
    public uint LastHoverCounter;

    private const uint PopupSfx = 1;
    private ulong lastContextClickFrame = ulong.MaxValue;
    private readonly HoverDwell<Payload> hover = new(150);
    private Payload? cachedHover;
    private List<Chunk>? hoverName, hoverDescription;
    private string? lightweightPreviewText;
    private int lastPreviewMode = -1;
    private long nextHoverSlowLogAt;
    private Vector2 previewAnchorMin, previewAnchorMax;
    private Vector2 previewLabelSize, previewHintSize;
    private float previewMeasuredFontSize = -1f;
    private int previewMeasuredRevision = -1;
    private const uint PreviewText = 0xFFF4F4F4;
    private const uint PreviewMuted = 0xFFC2B9B1;
    private const uint PreviewWarning = 0xFF9DCEFF;

    // Window-local, frame-local geometry; never carry old rectangles into a
    // different draw list. Bound the number of earlier fragments we retain.
    private ulong highlightFrame = ulong.MaxValue;
    private Payload? highlightLink;
    private Message? highlightMessage;
    private bool highlightActive;
    private readonly List<(Vector2 Min, Vector2 Max)> highlightBounds = new(16);

    internal void HighlightLink(Chunk chunk, bool hovered, Vector4 color)
    {
        var link = chunk.Link;
        if (link == null && highlightLink == null) return;
        ulong frame = Plugin.Interface.UiBuilder.FrameCount;
        if (highlightFrame != frame || !ReferenceEquals(highlightLink, link) ||
            !ReferenceEquals(highlightMessage, chunk.Message))
        {
            highlightFrame = frame;
            highlightLink = link;
            highlightMessage = link == null ? null : chunk.Message;
            highlightActive = false;
            highlightBounds.Clear();
        }
        if (link == null || !ImGui.IsItemVisible()) return;
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        if (hovered || highlightActive)
        {
            color.W = .25f;
            var tint = ColourUtil.Vector4ToAbgr(color);
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(min, max, tint);
            foreach (var (start, end) in highlightBounds)
                draw.AddRectFilled(start, end, tint);
            highlightBounds.Clear();
            highlightActive = true;
        }
        else if (highlightBounds.Count < 64)
            highlightBounds.Add((min, max));
    }

    public PayloadHandler(InputHandler inputHandler)
    {
        InputHandler = inputHandler;
        PopupId += inputHandler.InputHandlerId;
    }

    public void Draw()
    {
        DrawQuickContext();
        DrawPopups();

        int previewMode = RegressionPolicy.NormalizeLinkPreviewMode(Plugin.Config.BeaconLinkPreviewMode);
        if (previewMode != lastPreviewMode)
        {
            hover.Reset();
            lastPreviewMode = previewMode;
        }
        var candidate = hover.Take(Plugin.Interface.UiBuilder.FrameCount, Environment.TickCount64);
        if (Popup != null || QuickContextActive || previewMode == 2) candidate = null;
        if (!ReferenceEquals(cachedHover, candidate))
        {
            cachedHover = candidate;
            hoverName = hoverDescription = null;
            lightweightPreviewText = null;
            previewMeasuredFontSize = -1f;
        }
        // Only detailed item previews may operate the game's ItemDetail addon.
        // Close an existing native preview before drawing a different mode.
        if (HandleTooltips && (previewMode != 1 || !Plugin.Config.NativeItemTooltips ||
            candidate is not ItemPayload))
            CloseNativePreview();
        if (candidate != null)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            if (previewMode == 0) DrawLightweightHover(candidate);
            else DrawHover(candidate);
            double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long now = Environment.TickCount64;
            if (elapsed >= 3 && now >= nextHoverSlowLogAt)
            {
                nextHoverSlowLogAt = now + 5000;
                Plugin.Log.Warning($"ChatBeacon link preview took {elapsed:F2} ms (mode={previewMode}, kind={candidate.GetType().Name}).");
            }
        }
        // Release row references at the end of this draw, even while idle.
        highlightLink = null;
        highlightMessage = null;
        highlightActive = false;
        highlightBounds.Clear();

        if (HandleTooltips && ++HoverCounter - LastHoverCounter > 1)
            CloseNativePreview();
    }

    private void CloseNativePreview()
    {
        if (!HandleTooltips) return;
        HandleTooltips = false;
        HoveredItem = 0;
        HoverCounter = LastHoverCounter = 0;
        GameFunctions.GameFunctions.CloseItemTooltip();
    }

    private void DrawPopups()
    {
        if (Popup == null)
            return;

        var (chunk, payload) = Popup.Value;

        using var popup = ImRaii.Popup(PopupId);
        if (!popup.Success)
        {
            Popup = null;
            return;
        }

        using var id = ImRaii.PushId(PopupId);
        var drawn = false;
        switch (payload)
        {
            case PlayerPayload player:
                DrawPlayerPopup(chunk, player);
                drawn = true;
                break;
            case ItemPayload item:
                DrawItemPopup(item);
                drawn = true;
                break;
            case UriPayload uri:
                DrawUriPopup(uri);
                drawn = true;
                break;
            case StatusPayload status:
                DrawStatusPopup(status);
                drawn = true;
                break;
        }

        ContextFooter(drawn, chunk);
        Integrations(chunk, payload);
    }

    private void Integrations(Chunk chunk, Payload? payload)
    {
        var registered = InputHandler.Plugin.Ipc.Registered;
        if (registered.Count == 0)
            return;

        ImGui.Separator();

        var contentId = chunk.Message?.ContentId ?? 0;
        var sender = chunk.Message?.Sender.Select(c => c.Link).FirstOrDefault(p => p is PlayerPayload) as PlayerPayload;

        using var menu = ImRaii.Menu(Language.Context_Integrations);
        if (!menu.Success)
            return;

        var cursor = ImGui.GetCursorPos();
        foreach (var id in registered)
        {
            try
            {
                InputHandler.Plugin.Ipc.Invoke(id, sender, contentId, payload, chunk.Message?.SenderSource, chunk.Message?.ContentSource);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Error executing integration");
            }
        }

        if (cursor == ImGui.GetCursorPos())
        {
            using var pushedColor = ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
            ImGui.Text("No integrations available");
        }
    }

    private void ContextFooter(bool didCustomContext, Chunk chunk)
    {
        ImRaii.MenuDisposable menu = default;
        if (didCustomContext)
        {
            ImGui.Separator();

            // Only place these menu items in a submenu if we've already drawn
            // custom context menu items based on the payload.
            //
            // It makes it much more convenient in the majority of cases to
            // copy the message content without having to open a submenu.
            menu = ImRaii.Menu(Plugin.PluginName);
            if (!menu.Success)
                return;
        }

        // ScreenshotMode changed, so we inform the webinterface about the new message format
        if (ImGui.Checkbox(Language.Context_ScreenshotMode, ref PlayerUtil.ScreenshotMode))
            InputHandler.Plugin.ServerCore.SendBulkMessageList();

        if (ImGui.Selectable(Language.Context_HideChat))
            InputHandler.MainWindow.CurrentHideState = HideState.User;

        if (chunk.Message is { } message)
        {
            if (ImGui.Selectable(Language.Context_Copy))
            {
                ImGui.SetClipboardText(StringifyMessage(message, true));
                WrapperUtil.AddNotification(Language.Context_CopySuccess, NotificationType.Info);
            }

            // Only show a separate "Copy content" option if the message has
            // Sender chunks, so it doesn't show for system messages.
            if (message.Sender.Count > 0 && ImGui.Selectable(Language.Context_CopyContent))
            {
                ImGui.SetClipboardText(StringifyMessage(message));
                WrapperUtil.AddNotification(Language.Context_CopyContentSuccess, NotificationType.Info);
            }

            // Select any substring using native text editing shortcuts, without
            // introducing selectable widgets into every message row.
            using (var select = ImRaii.Menu("Select message text"))
            {
                if (select.Success)
                {
                    string body = StringifyMessage(message);
                    int bytes = System.Text.Encoding.UTF8.GetByteCount(body) + 1;
                    ImGui.InputTextMultiline("##select-message", ref body, Math.Max(1, bytes),
                        new Vector2(340f * ImGuiHelpers.GlobalScale, 100f * ImGuiHelpers.GlobalScale),
                        ImGuiInputTextFlags.ReadOnly);
                    ImGui.TextDisabled("Select text, then press Ctrl+C.");
                }
            }

            using var pushedColor = ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int) ImGuiCol.TextDisabled]);
            ImGui.TextUnformatted(message.Code.Type.Name());
        }

        menu.Dispose();
    }

    private static string StringifyMessage(Message? message, bool withSender = false)
    {
        if (message == null)
            return string.Empty;

        var chunks = withSender ? message.Sender.Concat(message.Content) : message.Content;
        return string.Concat(chunks.OfType<TextChunk>().Select(text =>
        {
            var content = text.Content ?? "";
            if (!PlayerUtil.ScreenshotMode) return content;
            if (text.Link is PlayerPayload player)
                return PlayerUtil.HidePlayerInString(content, player.PlayerName, player.World.RowId);
            return Plugin.PlayerState.IsLoaded
                ? PlayerUtil.HidePlayerInString(content, Plugin.PlayerState.CharacterName, Plugin.PlayerState.HomeWorld.RowId)
                : content;
        }));
    }

    public unsafe void Click(Chunk chunk, Payload? payload, ImGuiMouseButton button)
    {
        // Plain text selection must not open a popup or play its sound.
        // Left clicks activate real navigational links only.
        if (button == ImGuiMouseButton.Left && !CanActivateLink(payload)) return;
        if (button == ImGuiMouseButton.Left && QuickContextActive) return;
        if (button != ImGuiMouseButton.Left && button != ImGuiMouseButton.Right) return;

        switch (button)
        {
            case ImGuiMouseButton.Left:
                if (Plugin.Config.PlaySounds)
                    UIGlobals.PlaySoundEffect(PopupSfx);
                LeftClickPayload(chunk, payload);
                break;
            case ImGuiMouseButton.Right:
                RightClickPayload(chunk, payload);
                break;
        }
    }

    public void Hover(Payload payload)
    {
        if (!QuickContextActive && RegressionPolicy.NormalizeLinkPreviewMode(Plugin.Config.BeaconLinkPreviewMode) != 2 &&
            payload is (StatusPayload or ItemPayload or UriPayload))
        {
            // Capture the actual hovered text rectangle while it is the last
            // ImGui item. The preview is anchored to the link, not the cursor.
            previewAnchorMin = ImGui.GetItemRectMin();
            previewAnchorMax = ImGui.GetItemRectMax();
            hover.Observe(payload, Plugin.Interface.UiBuilder.FrameCount, Environment.TickCount64);
        }
    }

    // A simple overlay uses the current font and draw list. It never opens
    // an ImGui tooltip window, requests a texture, or invokes native UI.
    private void DrawLightweightHover(Payload payload)
    {
        lightweightPreviewText ??= payload switch
        {
            UriPayload uri => RegressionPolicy.PreviewLabel(uri.Uri.IdnHost, "External link"),
            ItemPayload => "Item link",
            StatusPayload => "Status link",
            _ => "Link"
        };
        const string warning = "Open only if trusted.";
        const string detail = "Right-click for details.";
        bool external = payload is UriPayload;
        string hint = external ? warning : detail;

        // Measure only when the target or active font changes. All other
        // hover frames use the same two strings and cached dimensions.
        float fontSize = ImGui.GetFontSize();
        int revision = InputHandler.Plugin.FontManager.FontRevision;
        if (previewMeasuredFontSize != fontSize || previewMeasuredRevision != revision)
        {
            previewLabelSize = ImGui.CalcTextSize(lightweightPreviewText);
            previewHintSize = ImGui.CalcTextSize(hint);
            previewMeasuredFontSize = fontSize;
            previewMeasuredRevision = revision;
        }
        float scale = Math.Clamp(fontSize / 18f, .8f, 1.8f);
        float padX = 11f * scale, padY = 8f * scale;
        float gap = 4f * scale, radius = 7f * scale;
        var size = new Vector2(MathF.Max(previewLabelSize.X, previewHintSize.X) + padX * 2f + 5f * scale,
            previewLabelSize.Y + previewHintSize.Y + padY * 2f + gap);
        var viewport = ImGui.GetWindowViewport();
        var position = RegressionPolicy.PlaceLinkPreview(previewAnchorMin, previewAnchorMax,
            size, viewport.Pos, viewport.Size, 7f * scale, 8f * scale);
        position = new Vector2(MathF.Round(position.X), MathF.Round(position.Y));

        // Use the live ChatBeacon palette, not a Dalamud style lookup.
        // Blend toward dark opaque colors for readable previews even with
        // translucent chat backgrounds and bright custom themes.
        var accent = Plugin.Config.BeaconThemeEnabled ? Plugin.Config.BeaconAccent : new Vector4(.43f, .68f, .92f, 1f);
        accent = new Vector4(SafePreviewChannel(accent.X, .43f), SafePreviewChannel(accent.Y, .68f),
            SafePreviewChannel(accent.Z, .92f), 1f);
        var background = Plugin.Config.BeaconThemeEnabled ? Plugin.Config.BeaconBackground : new Vector4(.075f, .085f, .105f, 1f);
        background = new Vector4(SafePreviewChannel(background.X, .075f), SafePreviewChannel(background.Y, .085f),
            SafePreviewChannel(background.Z, .105f), 1f);
        background = Vector4.Lerp(new Vector4(.055f, .065f, .085f, 1f), background, .3f);
        var border = Vector4.Lerp(background, accent, .38f);
        var draw = ImGui.GetForegroundDrawList();
        draw.AddRectFilled(position, position + size, ColourUtil.Vector4ToAbgr(background), radius);
        draw.AddRect(position, position + size, ColourUtil.Vector4ToAbgr(border), radius);
        var stripe = position + new Vector2(4f * scale, padY);
        draw.AddRectFilled(stripe, stripe + new Vector2(2f * scale, size.Y - padY * 2f),
            ColourUtil.Vector4ToAbgr(accent), scale);
        var labelPos = position + new Vector2(padX + 5f * scale, padY);
        draw.AddText(labelPos, PreviewText, lightweightPreviewText);
        draw.AddText(labelPos + new Vector2(0f, previewLabelSize.Y + gap),
            external ? PreviewWarning : PreviewMuted, hint);
    }

    private static float SafePreviewChannel(float value, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : fallback;

    private void DrawHover(Payload payload)
    {
        var hoverSize = 350f * ImGuiHelpers.GlobalScale;

        switch (payload)
        {
            case StatusPayload status:
                DoHover(() => HoverStatus(status), hoverSize);
                break;
            case ItemPayload item:
                if (Plugin.Config.NativeItemTooltips)
                {
                    if (!HandleTooltips || HoveredItem != item.RawItemId)
                    {
                        HandleTooltips = true;
                        HoveredItem = item.RawItemId;
                        HoverCounter = LastHoverCounter = 0;

                        GameFunctions.GameFunctions.OpenItemTooltip(item.RawItemId, item.Kind);
                    }
                    else
                    {
                        LastHoverCounter = HoverCounter;
                    }

                    return;
                }

                DoHover(() => HoverItem(item), hoverSize);
                break;
            case UriPayload uri:
                DoHover(() => HoverUri(uri), hoverSize);
                break;
        }
    }

    private void DoHover(Action inside, float width)
    {
        ImGui.SetNextWindowSize(new Vector2(width, -1f));

        using (ImRaii.Tooltip())
        using (ImRaii.TextWrapPos(0.0f))
        using (ImRaii.PushColor(ImGuiCol.Text, InputHandler.Plugin.DefaultText))
            inside();
    }

    private static void InlineIcon(IDalamudTextureWrap icon)
    {
        var cursor = ImGui.GetCursorPos();
        const int maxIconSize = 32;
        // Keep the icons aspect ratio while also shrinking it down so its at most 32px wide/tall
        var iconRatio = icon.Size.X / icon.Size.Y;
        var x = Math.Min(maxIconSize, (int) (maxIconSize * iconRatio));
        var y = Math.Min(maxIconSize, (int) (maxIconSize / iconRatio));
        var size = ImGuiHelpers.ScaledVector2(x, y);

        ImGui.Image(icon.Handle, size);
        ImGui.SameLine();
        ImGui.SetCursorPos(cursor + new Vector2(size.X + 4, size.Y - ImGui.GetTextLineHeightWithSpacing()));
    }

    private void HoverStatus(StatusPayload status)
    {
        if (Plugin.TextureProvider.GetFromGameIcon(status.Status.Value.Icon).GetWrapOrDefault() is { } icon)
            InlineIcon(icon);

        if (hoverName == null)
        {
            var builder = new SeStringBuilder();
            var nameValue = status.Status.Value.Name.ToString();
            switch (status.Status.Value.StatusCategory)
            {
                case 1:
                    builder.AddUiForeground($"{SeIconChar.Buff.ToIconString()}{nameValue}", 517);
                    break;
                case 2:
                    builder.AddUiForeground($"{SeIconChar.Debuff.ToIconString()}{nameValue}", 518);
                    break;
                default:
                    builder.AddUiForeground(nameValue, 1);
                    break;
            }
            hoverName = ChunkUtil.ToChunks(builder.BuiltString, ChunkSource.None, null).ToList();
        }
        hoverDescription ??= ChunkUtil.ToChunks(status.Status.Value.Description.ToDalamudString(), ChunkSource.None, null).ToList();
        InputHandler.ChunkHandler.DrawChunks(hoverName);
        ImGui.Separator();
        InputHandler.ChunkHandler.DrawChunks(hoverDescription);
    }

    private void HoverItem(ItemPayload item)
    {
        if (item.Kind == ItemKind.EventItem)
        {
            HoverEventItem(item);
            return;
        }

        if (!item.Item.TryGetValue(out Item resolvedItem))
            return;

        if (Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(resolvedItem.Icon, item.IsHQ)).GetWrapOrDefault() is { } icon)
            InlineIcon(icon);

        hoverName ??= ChunkUtil.ToChunks(resolvedItem.Name.ToDalamudString(), ChunkSource.None, null).ToList();
        hoverDescription ??= ChunkUtil.ToChunks(resolvedItem.Description.ToDalamudString(), ChunkSource.None, null).ToList();
        InputHandler.ChunkHandler.DrawChunks(hoverName);
        ImGui.Separator();
        InputHandler.ChunkHandler.DrawChunks(hoverDescription);
    }

    private void HoverEventItem(ItemPayload payload)
    {
        if (!Sheets.EventItemSheet.TryGetRow(payload.RawItemId, out var itemRow))
            return;

        if (Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(itemRow.Icon)).GetWrapOrDefault() is { } icon)
            InlineIcon(icon);

        hoverName ??= ChunkUtil.ToChunks(itemRow.Name.ToDalamudString(), ChunkSource.None, null).ToList();
        InputHandler.ChunkHandler.DrawChunks(hoverName);
        ImGui.Separator();

        if (!Sheets.EventItemHelpSheet.TryGetRow(payload.RawItemId, out var itemHelpRow))
            return;

        hoverDescription ??= ChunkUtil.ToChunks(itemHelpRow.Description.ToDalamudString(), ChunkSource.None, null).ToList();
        InputHandler.ChunkHandler.DrawChunks(hoverDescription);
    }

    private void HoverUri(UriPayload uri)
    {
        ImGui.TextUnformatted(string.Format(Language.Context_URLDomain, uri.Uri.Authority));
        // Avoid rebuilding/looking up Dalamud style metadata on every hover frame.
        using (ImRaii.PushColor(ImGuiCol.Text, new Vector4(1f, .72f, .38f, 1f)))
            ImGui.TextUnformatted(Language.Context_URLWarning);
    }

    private static bool CanActivateLink(Payload? payload) =>
        payload is MapLinkPayload or QuestPayload or DalamudLinkPayload or DalamudPartyFinderPayload
            or ChatTwoPartyFinderPayload or AchievementPayload or UriPayload ||
        payload is RawPayload raw && Equals(raw, ChunkUtil.PeriodicRecruitmentLink);

    private void LeftClickPayload(Chunk chunk, Payload? payload)
    {
        switch (payload)
        {
            case MapLinkPayload map:
                Plugin.GameGui.OpenMapWithMapLink(map);
                break;
            case QuestPayload quest:
                GameFunctions.GameFunctions.OpenQuestLog(quest.Quest);
                break;
            case DalamudLinkPayload link:
                ClickLinkPayload(chunk, payload, link);
                break;
            case DalamudPartyFinderPayload pf:
                if (pf.LinkType == DalamudPartyFinderPayload.PartyFinderLinkType.PartyFinderNotification)
                    GameFunctions.GameFunctions.OpenPartyFinder();
                else
                    GameFunctions.GameFunctions.OpenPartyFinder(pf.ListingId);
                break;
            case ChatTwoPartyFinderPayload pf:
                GameFunctions.GameFunctions.OpenPartyFinder(pf.Id);
                break;
            case AchievementPayload achievement:
                GameFunctions.GameFunctions.OpenAchievement(achievement.Id);
                break;
            case RawPayload raw:
                if (Equals(raw, ChunkUtil.PeriodicRecruitmentLink))
                    GameFunctions.GameFunctions.OpenPartyFinder();
                break;
            case UriPayload uri:
                WrapperUtil.TryOpenUri(uri.Uri);
                break;
            default:
                // Context menus belong exclusively to the right mouse button.
                break;
        }
    }

    private void ClickLinkPayload(Chunk chunk, Payload payload, DalamudLinkPayload link)
    {
        if (chunk.GetSeString() is not { } source)
            return;

        var start = source.Payloads.IndexOf(payload);
        var end = source.Payloads.IndexOf(RawPayload.LinkTerminator, start == -1 ? 0 : start);
        if (start == -1 || end == -1)
            return;

        var payloads = source.Payloads.Skip(start).Take(end - start + 1).ToList();
        if (!Plugin.ChatGui.RegisteredLinkHandlers.TryGetValue((link.Plugin, link.CommandId), out var value))
        {
            Plugin.Log.Warning("Could not find DalamudLinkHandlers");
            return;
        }

        try
        {
            // Running XivCommon SendChat instantly, without RunOnTick, leads to a game freeze, for whatever reason
            Plugin.Framework.RunOnTick(() => value.Invoke(link.CommandId, new SeString(payloads)));
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Error executing DalamudLinkPayload handler");
        }
    }

    private void RightClickPayload(Chunk chunk, Payload? payload)
    {
        ulong frame = Plugin.Interface.UiBuilder.FrameCount;
        if (lastContextClickFrame == frame || IsQuickContextUnderMouse()) return;
        lastContextClickFrame = frame;
        CloseQuickContext();
        hover.Reset();
        quickContext = (chunk, payload);
        quickOpenedFrame = frame;
        quickAnchor = ImGui.GetMousePos();
        if (chunk.Message is { } message)
        {
            quickActions.Add((QuickAction.CopyMessage, Language.Context_Copy));
            if (message.Sender.Count > 0)
                quickActions.Add((QuickAction.CopyContent, Language.Context_CopyContent));
        }
        if (payload is UriPayload)
        {
            quickActions.Add((QuickAction.CopyLink, Language.Context_CopyLink));
            quickActions.Add((QuickAction.OpenLink, Language.Context_OpenInBrowser));
        }
        quickActions.Add((QuickAction.More, "More actions..."));
    }

    private void DrawQuickContext()
    {
        if (quickContext is not { } context) return;
        ulong frame = Plugin.Interface.UiBuilder.FrameCount;
        if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            CloseQuickContext();
            return;
        }

        float font = ImGui.GetFontSize();
        float scale = Math.Clamp(font / 18f, .8f, 1.8f);
        float padding = 6f * scale, rowHeight = font + 10f * scale;
        if (quickFontSize != font)
        {
            quickFontSize = font;
            quickWidth = 150f * scale;
            foreach (var (_, label) in quickActions)
                quickWidth = MathF.Max(quickWidth, ImGui.CalcTextSize(label).X + 24f * scale);
        }
        var size = new Vector2(quickWidth + padding * 2f, quickActions.Count * rowHeight + padding * 2f);
        var windowPos = ImGui.GetWindowPos();
        var windowSize = ImGui.GetWindowSize();
        var viewport = ImGui.GetWindowViewport();
        var areaMin = Vector2.Max(windowPos, viewport.Pos);
        var areaMax = Vector2.Min(windowPos + windowSize, viewport.Pos + viewport.Size);
        var available = Vector2.Max(Vector2.Zero, areaMax - areaMin);

        // Do not place manually hit-tested buttons over the game world. On
        // exceptionally small chat windows retain the existing native menu.
        if (size.X + 8f > available.X || size.Y + 8f > available.Y)
        {
            OpenDetailedContext(context.Chunk, context.Payload);
            return;
        }
        quickMin = RegressionPolicy.PlaceLinkPreview(quickAnchor, quickAnchor, size,
            areaMin, available, 3f * scale, 4f);
        quickMax = quickMin + size;
        var mouse = ImGui.GetMousePos();
        bool inside = RegressionPolicy.PointInPreview(mouse, quickMin, quickMax);
        bool windowHovered = ImGui.IsWindowHovered();
        bool pressed = frame != quickOpenedFrame && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        if (pressed && (!inside || !windowHovered))
        {
            CloseQuickContext();
            return;
        }
        if (frame != quickOpenedFrame && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            CloseQuickContext();
            return;
        }

        var accent = Plugin.Config.BeaconThemeEnabled ? Plugin.Config.BeaconAccent : new Vector4(.43f, .68f, .92f, 1f);
        accent = new Vector4(SafePreviewChannel(accent.X, .43f), SafePreviewChannel(accent.Y, .68f),
            SafePreviewChannel(accent.Z, .92f), 1f);
        var bg = new Vector4(.065f, .075f, .095f, 1f);
        var draw = ImGui.GetForegroundDrawList();
        draw.AddRectFilled(quickMin, quickMax, ColourUtil.Vector4ToAbgr(bg), 7f * scale);
        draw.AddRect(quickMin, quickMax, ColourUtil.Vector4ToAbgr(Vector4.Lerp(bg, accent, .38f)), 7f * scale);
        QuickAction? chosen = null;
        for (int i = 0; i < quickActions.Count; i++)
        {
            var (action, label) = quickActions[i];
            var min = quickMin + new Vector2(padding, padding + i * rowHeight);
            var max = new Vector2(quickMax.X - padding, min.Y + rowHeight);
            bool hovered = windowHovered && RegressionPolicy.PointInPreview(mouse, min, max);
            if (hovered)
            {
                draw.AddRectFilled(min, max, ColourUtil.Vector4ToAbgr(Vector4.Lerp(bg, accent, .22f)), 4f * scale);
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (pressed) chosen = action;
            }
            if (action == QuickAction.More && i > 0)
                draw.AddRectFilled(min + new Vector2(5f * scale, 0), new Vector2(max.X - 5f * scale, min.Y + 1f),
                    ColourUtil.Vector4ToAbgr(Vector4.Lerp(bg, accent, .3f)));
            draw.AddText(min + new Vector2(8f * scale, (rowHeight - font) * .5f),
                action == QuickAction.More ? PreviewMuted : PreviewText, label);
        }
        if (chosen is not { } selected) return;
        CloseQuickContext();
        switch (selected)
        {
            case QuickAction.CopyMessage:
                ImGui.SetClipboardText(StringifyMessage(context.Chunk.Message, true));
                WrapperUtil.AddNotification(Language.Context_CopySuccess, NotificationType.Info);
                break;
            case QuickAction.CopyContent:
                ImGui.SetClipboardText(StringifyMessage(context.Chunk.Message));
                WrapperUtil.AddNotification(Language.Context_CopyContentSuccess, NotificationType.Info);
                break;
            case QuickAction.CopyLink when context.Payload is UriPayload copyUri:
                ImGui.SetClipboardText(copyUri.Uri.ToString());
                WrapperUtil.AddNotification(Language.Context_CopyLinkNotification, NotificationType.Info);
                break;
            case QuickAction.OpenLink when context.Payload is UriPayload openUri:
                WrapperUtil.TryOpenUri(openUri.Uri);
                break;
            case QuickAction.More:
                OpenDetailedContext(context.Chunk, context.Payload);
                break;
        }
    }

    private void OpenDetailedContext(Chunk chunk, Payload? payload)
    {
        CloseQuickContext();
        Popup = (chunk, payload);
        // Open and draw the rich popup under the same ImGui ID stack,
        // after message rows and their read lock have been processed.
        ImGui.OpenPopup(PopupId);
    }

    // Called only after a right click inside a bubble. A rich chunk which
    // already handled the click keeps its original item/player/link menu.
    internal void OpenMessageContext(Message message)
    {
        if (lastContextClickFrame == Plugin.Interface.UiBuilder.FrameCount || IsQuickContextUnderMouse()) return;
        var chunk = new TextChunk(ChunkSource.Content, null, "") { Message = message };
        RightClickPayload(chunk, null);
    }

    private void DrawItemPopup(ItemPayload payload)
    {
        if (payload.Kind == ItemKind.EventItem)
        {
            DrawEventItemPopup(payload);
            return;
        }

        if (!Sheets.ItemSheet.TryGetRow(payload.ItemId, out var itemRow))
            return;

        var hq = payload.Kind == ItemKind.Hq;
        if (Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(itemRow.Icon, hq)).GetWrapOrDefault() is { } icon)
            InlineIcon(icon);

        var name = itemRow.Name.ToDalamudString();
        // hq symbol
        if (hq)
            name.Payloads.Add(new TextPayload(" "));
        else if (payload.Kind == ItemKind.Collectible)
            name.Payloads.Add(new TextPayload(" "));

        InputHandler.ChunkHandler.DrawChunks(ChunkUtil.ToChunks(name, ChunkSource.None, null).ToList(), false);
        ImGui.Separator();

        var realItemId = payload.RawItemId;
        if (itemRow.EquipSlotCategory.RowId != 0)
        {
            if (ImGui.Selectable(Language.Context_TryOn))
                GameFunctions.Context.TryOn(realItemId, 0);

            if (ImGui.Selectable(Language.Context_ItemComparison))
                GameFunctions.Context.OpenItemComparison(realItemId);
        }

        if (itemRow.ItemSearchCategory.Value.Category == 3)
            if (ImGui.Selectable(Language.Context_SearchRecipes))
                GameFunctions.Context.SearchForRecipesUsingItem(payload.ItemId);

        if (ImGui.Selectable(Language.Context_SearchForItem))
            GameFunctions.Context.SearchForItem(realItemId);

        if (ImGui.Selectable(Language.Context_Link))
            GameFunctions.Context.LinkItem(realItemId);

        if (ImGui.Selectable(Language.Context_CopyItemName))
            ImGui.SetClipboardText(name.TextValue);
    }

    private void DrawEventItemPopup(ItemPayload payload)
    {
        if (payload.Kind != ItemKind.EventItem)
            return;

        if (!Sheets.EventItemSheet.HasRow(payload.ItemId))
            return;

        var item = Sheets.EventItemSheet.GetRow(payload.ItemId);
        if (Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(item.Icon)).GetWrapOrDefault() is { } icon)
            InlineIcon(icon);

        InputHandler.ChunkHandler.DrawChunks(ChunkUtil.ToChunks(item.Name.ToDalamudString(), ChunkSource.None, null).ToList(), false);
        ImGui.Separator();

        var realItemId = payload.RawItemId;
        if (ImGui.Selectable(Language.Context_Link))
            GameFunctions.Context.LinkItem(realItemId);

        if (ImGui.Selectable(Language.Context_CopyItemName))
            ImGui.SetClipboardText(item.Name.ToString());
    }

    private void DrawPlayerPopup(Chunk chunk, PlayerPayload player)
    {
        // Possible that GMs return a null payload
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (player == null)
            return;

        var world = player.World;
        if (chunk.Message?.Code.Type == ChatType.FreeCompanyLoginLogout)
            if (Plugin.PlayerState.HomeWorld.IsValid)
                world = Plugin.PlayerState.HomeWorld;

        var name = new List<Chunk> { new TextChunk(ChunkSource.None, null, player.PlayerName) };
        if (world.Value.IsPublic)
        {
            name.AddRange([
                new IconChunk(ChunkSource.None, null, BitmapFontIcon.CrossWorld),
                new TextChunk(ChunkSource.None, null, world.Value.Name.ToString())
            ]);
        }

        InputHandler.ChunkHandler.DrawChunks(name, false);
        ImGui.Separator();

        if (!PlayerUtil.ScreenshotMode && world.RowId != 0 && world.Value.IsPublic && chunk.Message is { } source &&
            source.Code.IsPlayerMessage() && source.SenderSource.Payloads.OfType<PlayerPayload>().Any(p => p.PlayerName == player.PlayerName && p.World.RowId == world.RowId) &&
            !Sheets.IsInForay() &&
            ImGui.Selectable("Open tell conversation"))
        {
            InputHandler.Plugin.MessageManager.QueueManualTell(player.PlayerName, world.RowId);
        }
        if (!PlayerUtil.ScreenshotMode && !InputHandler.Plugin.SettingsWindow.IsOpen && world.RowId != 0 && world.Value.IsPublic)
        {
            using var colorMenu = ImRaii.Menu("Personal chat name color");
            if (colorMenu.Success)
            {
                var config = Plugin.Config;
                config.BeaconPersonalNameColors ??= new(StringComparer.Ordinal);
                var key = BeaconSoundChoice.ConversationKey(player.PlayerName, world.RowId);
                var hasColor = config.BeaconPersonalNameColors.TryGetValue(key, out var personal);
                if (!hasColor) personal = InputHandler.Plugin.Social.NameColor(player.PlayerName, world.RowId) ?? config.BeaconAccent;
                if (ImGui.ColorEdit4("##personal-chat-color", ref personal, ImGuiColorEditFlags.NoAlpha))
                {
                    config.BeaconPersonalNameColors[key] = personal with { W = 1f };
                    InputHandler.Plugin.DeferredSaveFrames = 60;
                }
                if (hasColor && ImGui.Button("Reset to normal"))
                {
                    config.BeaconPersonalNameColors.Remove(key);
                    InputHandler.Plugin.SaveConfig();
                }
                ImGui.TextDisabled("Only changes this character's name in ChatBeacon.");
            }
        }
        var validContentId = chunk.Message?.ContentId is not (null or 0);
        if (ImGui.Selectable(Language.Context_SendTell))
        {
            // Eureka, Bozja and Occult need special handling as tells work different
            if (!Sheets.IsInForay())
            {
                InputHandler.ChatInput = $"/tell {player.PlayerName}";
                if (world.Value.IsPublic)
                    InputHandler.ChatInput += $"@{world.Value.Name}";

                InputHandler.ChatInput += " ";
            }
            else if (validContentId)
            {
                InputHandler.Plugin.Functions.Chat.SetEurekaTellChannel(player.PlayerName, world.Value.Name.ToString(), (ushort) world.RowId, 0, chunk.Message!.ContentId, 0, false);
            }

            InputHandler.Activate = true;
        }

        if (world.Value.IsPublic)
        {
            var party = Plugin.PartyList;
            var leader = party[(int) party.PartyLeaderIndex]?.ContentId;
            var isLeader = party.Length == 0 || Plugin.PlayerState.ContentId == leader;
            var member = party.FirstOrDefault(member => member.Name.TextValue == player.PlayerName && member.World.RowId == world.RowId);
            var isInParty = member != null;
            var inInstance = GameFunctions.GameFunctions.IsInInstance();
            var inPartyInstance = Sheets.TerritorySheet.GetRow(Plugin.ClientState.TerritoryType).TerritoryIntendedUse.RowId is 41 or 47 or 48 or 52 or 53 or 61;
            if (isLeader)
            {
                if (!isInParty)
                {
                    if (inInstance && inPartyInstance)
                    {
                        if (validContentId && ImGui.Selectable(Language.Context_InviteToParty))
                            GameFunctions.Party.InviteInInstance(chunk.Message!.ContentId);
                    }
                    else if (!inInstance)
                    {
                        using var menu = ImRaii.Menu(Language.Context_InviteToParty);
                        if (menu.Success)
                        {
                            if (ImGui.Selectable(Language.Context_InviteToParty_SameWorld))
                                GameFunctions.Party.InviteSameWorld(player.PlayerName, (ushort)world.RowId, chunk.Message?.ContentId ?? 0);

                            if (validContentId && ImGui.Selectable(Language.Context_InviteToParty_DifferentWorld))
                                GameFunctions.Party.InviteOtherWorld(chunk.Message!.ContentId, (ushort)world.RowId);
                        }
                    }
                }

                if (isInParty && member != null && (!inInstance || (inInstance && inPartyInstance)))
                {
                    if (ImGui.Selectable(Language.Context_Promote))
                        GameFunctions.Party.Promote(player.PlayerName, member.ContentId);

                    if (ImGui.Selectable(Language.Context_KickFromParty))
                        GameFunctions.Party.Kick(player.PlayerName, member.ContentId);
                }
            }

            var isFriend = GameFunctions.GameFunctions.GetFriends().Any(friend => friend.NameString == player.PlayerName && friend.HomeWorld == world.RowId);
            if (!isFriend && ImGui.Selectable(Language.Context_SendFriendRequest))
                InputHandler.Plugin.Functions.SendFriendRequest(player.PlayerName, (ushort) world.RowId);

            using (var menuBlockFunctions = ImRaii.Menu(Language.Context_BlockFunctions))
            {
                if (menuBlockFunctions.Success)
                {
                    if (ImGui.Selectable(Language.Context_AddToBlacklist))
                        InputHandler.Plugin.Functions.AddToBlacklist(player.PlayerName, (ushort)world.RowId);

                    if (chunk.Message != null)
                    {
                        var message = chunk.Message;

                        if (message.AccountId != 0 && ImGui.Selectable(Language.Context_AddToMuteList))
                            InputHandler.Plugin.Functions.AddToMuteList(message.AccountId, message.ContentId, player.PlayerName, (short) world.RowId);

                        if (ImGui.Selectable(Language.Context_AddToTermsFilter))
                            InputHandler.Plugin.Functions.AddToTermsList(message.ContentSource);
                    }
                }
            }

            if (GameFunctions.GameFunctions.IsMentor() && ImGui.Selectable(Language.Context_InviteToNoviceNetwork))
                GameFunctions.Context.InviteToNoviceNetwork(player.PlayerName, (ushort) world.RowId);
        }

        var inputChannel = chunk.Message?.Code.Type.ToInputChannel();
        if (inputChannel != null && ImGui.Selectable(Language.Context_ReplyInSelectedChatMode))
        {
            InputHandler.Plugin.Functions.Chat.SetChannelWithExtraChat(inputChannel.Value);
            InputHandler.Activate = true;
        }

        if (ImGui.Selectable(Language.Context_Target) && FindCharacterForPayload(player) is { } obj)
            Plugin.TargetManager.Target = obj;

        if (validContentId && ImGui.Selectable(Language.Context_AdventurerPlate))
            if (!GameFunctions.GameFunctions.TryOpenAdventurerPlate(chunk.Message!.ContentId))
                WrapperUtil.AddNotification(Language.Context_AdventurerPlateError, NotificationType.Warning);
    }

    private IPlayerCharacter? FindCharacterForPayload(PlayerPayload payload)
    {
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj is not IPlayerCharacter character)
                continue;

            if (character.Name.TextValue != payload.PlayerName)
                continue;

            if (payload.World.Value.IsPublic && character.HomeWorld.RowId != payload.World.RowId)
                continue;

            return character;
        }

        return null;
    }

    private void DrawUriPopup(UriPayload uri)
    {
        ImGui.TextUnformatted(string.Format(Language.Context_URLDomain, uri.Uri.Authority));
        using (ImRaii.PushColor(ImGuiCol.Text, new Vector4(1f, .72f, .38f, 1f)))
            ImGui.TextUnformatted(Language.Context_URLWarning);
        ImGui.Separator();

        if (ImGui.Selectable(Language.Context_OpenInBrowser))
            WrapperUtil.TryOpenUri(uri.Uri);

        if (ImGui.Selectable(Language.Context_CopyLink))
        {
            ImGui.SetClipboardText(uri.Uri.ToString());
            WrapperUtil.AddNotification(Language.Context_CopyLinkNotification, NotificationType.Info);
        }
    }

    private void DrawStatusPopup(StatusPayload status)
    {
        if (Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(status.Status.Value.Icon)).GetWrapOrDefault() is { } icon)
            InlineIcon(icon);

        var builder = new SeStringBuilder();
        var nameValue = status.Status.Value.Name.ToString();
        switch (status.Status.Value.StatusCategory)
        {
            case 1:
                builder.AddUiForeground($"{SeIconChar.Buff.ToIconString()}{nameValue}", 517);
                break;
            case 2:
                builder.AddUiForeground($"{SeIconChar.Debuff.ToIconString()}{nameValue}", 518);
                break;
            default:
                builder.AddUiForeground(nameValue, 1);
                break;
        }

        InputHandler.ChunkHandler.DrawChunks(ChunkUtil.ToChunks(builder.BuiltString, ChunkSource.None, null).ToList(), false);
        ImGui.Separator();

        if (ImGui.Selectable(Language.Context_Link))
        {
            GameFunctions.Context.LinkStatus(status.Status.RowId);
            InputHandler.ChatInput += " <status>";
        }
    }
}

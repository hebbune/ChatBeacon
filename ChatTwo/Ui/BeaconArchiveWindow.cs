using System.Numerics;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Extensions;

namespace ChatTwo.Ui;

internal sealed class BeaconArchiveWindow(Plugin plugin) : Window("ChatBeacon | Conversations###BeaconArchive"), IDisposable
{
    private string query = "";
    private ulong receiver;
    private CancellationTokenSource? cancellation;
    private Task<BeaconConversationArchive.DirectoryResult>? directoryTask;
    private Task<BeaconConversationArchive.Page>? pageTask;
    private Task<Message[]>? reopenTask;
    private BeaconConversationArchive.DirectoryResult? directory;
    private BeaconConversationArchive.Contact? selected;
    private BeaconConversationArchive.Page? page;
    private int pageNumber;
    private string status = "";
    private bool scrollToEnd;

    private static void Observe(Task? task)
    {
        if (task != null)
            _ = task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
    }

    private void CancelWork()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = null;
        Observe(directoryTask); Observe(pageTask); Observe(reopenTask);
        directoryTask = null; pageTask = null; reopenTask = null;
    }

    private void Reset()
    {
        CancelWork();
        receiver = 0; directory = null; selected = null; page = null;
        pageNumber = 0; status = ""; query = ""; scrollToEnd = false;
    }

    public override void OnClose() => Reset();
    public void Dispose() => Reset();

    private void Refresh(ulong id, string name, uint world)
    {
        CancelWork();
        receiver = id;
        directory = null; selected = null; page = null; pageNumber = 0;
        status = "";
        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var path = MessageManager.DatabasePath();
        directoryTask = Task.Run(() => BeaconConversationArchive.List(path, id, name, world, token), token);
    }

    private void LoadPage(BeaconConversationArchive.Contact contact, int number)
    {
        Observe(pageTask);
        selected = contact;
        page = null; pageNumber = Math.Max(0, number); status = "";
        var id = receiver;
        var requestedPage = pageNumber;
        var token = cancellation!.Token;
        var path = MessageManager.DatabasePath();
        pageTask = Task.Run(() => BeaconConversationArchive.ReadPage(path, id, contact, requestedPage, token), token);
    }

    private void StartReopen()
    {
        if (selected is not { } contact || reopenTask != null) return;
        var id = receiver;
        var token = cancellation!.Token;
        var path = MessageManager.DatabasePath();
        status = "Restoring recent messages...";
        reopenTask = Task.Run(() => BeaconConversationArchive.ReadRecent(path, id, contact, token), token);
    }

    private static string Display(BeaconConversationArchive.Contact contact) =>
        contact.Name + " @ " + (Sheets.WorldSheet.TryGetRow(contact.World, out var world)
            ? world.Name.ExtractText() : contact.World.ToString());

    public override void Draw()
    {
        // Never expose saved conversations for another character or in screenshot mode.
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ClientState.IsPvP || PlayerUtil.ScreenshotMode ||
            Plugin.PlayerState.ContentId == 0 || Plugin.ObjectTable.LocalPlayer is not { } self)
        {
            Reset();
            ImGui.TextWrapped("Conversation history is unavailable while logged out, in PvP or in screenshot mode.");
            return;
        }

        var id = Plugin.PlayerState.ContentId;
        if (receiver != id)
        {
            Reset();
            Refresh(id, self.Name.TextValue, self.HomeWorld.RowId);
        }

        if (directoryTask is { IsCompleted: true } directoryDone)
        {
            directoryTask = null;
            if (directoryDone.IsCompletedSuccessfully) directory = directoryDone.Result;
            else { Observe(directoryDone); status = "Could not read saved conversations. Try Refresh."; }
        }
        if (pageTask is { IsCompleted: true } pageDone)
        {
            pageTask = null;
            if (pageDone.IsCompletedSuccessfully) { page = pageDone.Result; scrollToEnd = true; }
            else { Observe(pageDone); status = "Could not read this history page. Try selecting the person again."; }
        }
        if (reopenTask is { IsCompleted: true } reopenDone)
        {
            reopenTask = null;
            if (reopenDone.IsCompletedSuccessfully && selected is { } contact)
            {
                status = plugin.MessageManager.OpenArchivedConversation(receiver, contact.Name, contact.World, reopenDone.Result);
                if (status == "") { IsOpen = false; Reset(); return; }
            }
            else { Observe(reopenDone); status = "Could not restore this conversation."; }
        }

        ImGui.TextColored(Plugin.Config.BeaconAccent, "Find that person you were yapping with.");
        if (ImGui.Button("Refresh saved conversations") && reopenTask == null && directoryTask == null && pageTask == null)
            Refresh(id, self.Name.TextValue, self.HomeWorld.RowId);
        ImGui.SameLine();
        ImGui.TextDisabled("Local history only | Refresh for new tells");
        if (status.Length > 0) ImGui.TextWrapped(status);
        if (directoryTask != null) { ImGui.TextDisabled("Reading saved tells..."); return; }
        if (directory == null) return;

        float listWidth = Math.Clamp(ImGui.GetContentRegionAvail().X * .34f, 120f, 270f);
        using (var left = ImRaii.Child("##archive-people", new Vector2(listWidth, -1)))
        {
            if (left.Success)
            {
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##archive-query", "Name or world...", ref query, 128);
                ImGui.TextDisabled($"{directory.Contacts.Length} conversations");
                if (directory.Unidentified > 0)
                    ImGui.TextWrapped($"{directory.Unidentified} saved tells have no identifiable character link.");
                foreach (var person in directory.Contacts)
                {
                    var label = Display(person);
                    if (!label.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                    using var personId = ImRaii.PushId(person.World + ":" + person.Name);
                    if (ImGui.Selectable(label, ReferenceEquals(selected, person)) && reopenTask == null && pageTask == null)
                        LoadPage(person, 0);
                    ImGui.TextDisabled($"{person.Count} messages");
                }
            }
        }
        ImGui.SameLine();
        using var right = ImRaii.Child("##archive-thread", new Vector2(0, -1));
        if (!right.Success) return;
        if (selected is not { } chosen)
        {
            ImGui.TextWrapped("Pick a conversation to read it, even if the old tab is gone.");
            return;
        }
        ImGui.TextColored(Plugin.Config.BeaconAccent, Display(chosen));
        using (ImRaii.Disabled(reopenTask != null || plugin.SettingsWindow.IsOpen))
        {
            if (ImGui.Button("Open reply conversation")) StartReopen();
        }
        ImGuiUtil.HelpText("Restores the latest saved tells into a normal chat tab. This archive can browse older messages too.");
        if (pageTask != null) { ImGui.TextDisabled("Loading messages..."); return; }
        if (page == null) return;
        using (ImRaii.Disabled(reopenTask != null))
        {
            if (page.HasOlder && ImGui.Button("Older")) { LoadPage(chosen, pageNumber + 1); return; }
            if (pageNumber > 0)
            {
                if (page.HasOlder) ImGui.SameLine();
                if (ImGui.Button("Newer")) { LoadPage(chosen, pageNumber - 1); return; }
                ImGui.SameLine();
                if (ImGui.Button("Latest")) { LoadPage(chosen, 0); return; }
            }
        }
        ImGui.TextDisabled($"Page {pageNumber + 1} | Plain text archive");
        ImGui.Separator();
        using var log = ImRaii.Child("##archive-messages", new Vector2(0, 0));
        if (!log.Success) return;
        using var font = plugin.FontManager.PushMessageFont(true);
        foreach (var entry in page.Entries)
        {
            var nameColor = entry.Outgoing
                ? plugin.Social.NameColor(self.Name.TextValue, self.HomeWorld.RowId)
                : plugin.Social.NameColor(chosen.Name, chosen.World);
            ImGui.TextColored(nameColor ?? Plugin.Config.BeaconAccent,
                (entry.Outgoing ? "You" : chosen.Name) + "  ·  " + entry.Date.ToLocalTime().ToString("g"));
            using (ImRaii.PushColor(ImGuiCol.Text, Plugin.Config.BeaconMessageTextColor,
                Plugin.Config.BeaconSeparateMessageColor))
                ImGui.TextWrapped(entry.Text);
            ImGui.Spacing();
        }
        if (page.Entries.Length == 0) ImGui.TextDisabled("No saved messages on this page.");
        if (scrollToEnd) { ImGui.SetScrollHereY(1f); scrollToEnd = false; }
    }
}

using System.Numerics;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
namespace ChatTwo.Ui;
internal sealed class BeaconSearch(Plugin plugin) : Window("ChatBeacon | Quick search###BeaconQuickSearch")
{
    private string query = "";
    private bool friendsOnly, syncOnly, mentionsOnly;
    private long nextUpdate;
    private Guid tabId;
    private (string Query, bool Friends, bool Sync, bool Mentions) lastFilter;
    private (DateTimeOffset Date, string Sender, string Body)[] matches = [];
    public override void OnClose() { matches = []; nextUpdate = 0; }
    public override void Draw()
    {
        if (PlayerUtil.ScreenshotMode || !Plugin.ClientState.IsLoggedIn) { matches = []; nextUpdate = 0; ImGui.TextWrapped("Quick search is unavailable while logged out or in screenshot mode."); return; }
        ImGui.TextDisabled("Find that one message you swear you saw.");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##query", "Search current tab...", ref query, 256);
        ImGui.Checkbox("Friends", ref friendsOnly);
        ImGui.SameLine(); ImGui.Checkbox("Synced", ref syncOnly);
        ImGui.SameLine(); ImGui.Checkbox("Mentions", ref mentionsOnly);
        ImGui.Separator();
        if (ImGui.Button("Full message history")) plugin.DbViewer.Toggle();
        ImGui.SameLine();
        if (ImGui.Button("Find conversations")) plugin.Archive.Toggle();
        ImGui.TextDisabled("Current tab only | Latest 100 matches | Plain text preview");
        var tab = plugin.CurrentTab;
        var filter = (query,friendsOnly,syncOnly,mentionsOnly);
        long now = Environment.TickCount64;
        if (tabId != tab.Identifier || lastFilter != filter || now >= nextUpdate)
        {
            matches = []; tabId = tab.Identifier; lastFilter = filter; nextUpdate = now + 750;
            try
            {
                using var messages = tab.Messages.GetReadOnly(3);
                var results = new List<(DateTimeOffset,string,string)>(100);
                for (int i = messages.Count-1; i >= 0 && results.Count < 100; i--)
                {
                    var m = messages[i];
                    if (friendsOnly || syncOnly)
                    {
                        int flags = plugin.Social.Flags(m);
                        if ((friendsOnly && (flags&8)==0) || (syncOnly && (flags&7)==0)) continue;
                    }
                    if (mentionsOnly && !plugin.Social.IsMention(m)) continue;
                    var sender = m.SenderSource.TextValue;
                    var body = m.ContentSource.TextValue;
                    if (!sender.Contains(query,StringComparison.OrdinalIgnoreCase) && !body.Contains(query,StringComparison.OrdinalIgnoreCase)) continue;
                    results.Add((m.Date,sender,body));
                }
                matches = results.ToArray();
            }
            catch (ApplicationException) { nextUpdate = now + 100; }
        }
        foreach (var m in matches)
        {
            ImGui.TextColored(Plugin.Config.BeaconAccent, $"{m.Date.ToLocalTime():HH:mm}  {m.Sender}");
            ImGui.TextWrapped(m.Body);
            ImGui.Separator();
        }
        if (matches.Length == 0) ImGui.TextDisabled("Nobody matches. The search box is innocent, probably.");
    }
}

ChatBeacon 0.2.8 | Professional yapper equipment.
Private experimental fork of Chat 2 1.41.2, supplied source commit ca9aa992da06846c081e44841fa3145d5d401566.
Original authors Infi and Anna. EUPL-1.2; original LICENCE, README.md and source retained. This is not an official Chat 2 release.

INSTALL
1. Extract to a NEW folder, e.g. G:\ChatBeacon-Fork. Do not extract over Chat 2 or ChatBeacon 0.1.
2. Back up your original Chat 2 config and database with FFXIV closed. Do not import them yet.
3. Launch FFXIV/Dalamud and run BUILD.cmd (.NET 10 SDK and Dalamud dev assemblies required; NuGet restore needs internet).
4. Disable original Chat 2 and the standalone ChatBeacon 0.1 preview. Remove its old ChatBeacon.dll dev location. Never load two replacement chat plugins together: they share game hooks and this fork retains the upstream ChatTwo IPC names for compatibility.
5. Add Plugin\ChatBeacon.dll to /xlsettings > Experimental > Dev Plugin Locations. Enable it.
6. /chatbeacon opens settings. Save applies changes. /chatbeacon show, hide, toggle control the chat window. /cbsearch searches the current tab; /cbhistory is the upstream database viewer; /cbclear clears the active tab's displayed log.

WHAT CHANGED
- Separate project/assembly/manifest name ChatBeacon. Original ChatTwo namespace preserved for embedded language resources. Uses Dalamud's own per-plugin config directory and new chatbeacon-sqlite.db filename. No automatic imports.
- Dark customizable theme, grouped settings navigation, search by settings page name, social defaults for fresh config. Original advanced settings remain available.
- Optional stacked sender/message layout; traditional compact mode is still available. Default tabs: All, Social, Tells, Party, FC, Linkshells, System. Existing tab editor allows unlimited tabs, channel routing and unread counts.
- Native Chat 2 rich links, emotes, chat input, tell handling, keybinds, popouts and local SQLite history retained from upstream.
- Friend hearts based on the cached game friends list and loaded friends; sync tags from direct read-only provider IPCs (Lightless, PlayerSync, Snowcloak). They show current status, not historical status or every plugin user. No additional dependency or network query.
- Mention marker based on full character name or comma-separated custom substrings. Incoming tell/mention/friend sounds, optional WAV paths, quiet mode and test buttons. Off by default. No message history added by alerts.
- Quick search current tab (plain text preview, latest 100 matches, friend/sync/mention filters); full database search uses original viewer. The filters do not alter the primary chat feed.
- Right-click a verified character sender link > Open tell conversation: creates a regular tell tab with public name/world; actual sending remains the existing Chat 2 composer. No automatic messages. The original sender context menu still works. Not available in foray zones or screenshot mode.
- New sender tags disabled in screenshot mode; quick search hidden and conversation tab labels anonymized. Screenshot mode is not a guarantee of body anonymization; messages and upstream history may still contain personal text.
- Existing Chat 2 web interface retained, disabled by default. Do not expose its port or enable it unless needed. No new web interface or network service added.

TEST FIRST
This is source only. No compiler or game client was available to validate this fork here. Build.log is required if build fails. Test opening settings, sending a benign message to /echo, clicking an item link, emotes, tab switching, tell routing with a consenting friend, saved settings, and sync indicators before replacing your usual chat setup. Back up your original before experimentation. If anything breaks, disable the fork, remove its dev path, and re-enable Chat 2. Do not copy the old configuration or DB into the fork yet. The source is provided under the original EUPL licence; upstream author credits retained.

0.2.1 hotfix: extract plain text from the world name in the tell conversation title. No dependency changes. NuGet vulnerability warnings remain; review and update affected dependencies before regular use.

0.2.2 hotfix: register and unregister UiBuilder.OpenMainUi to reopen the chat window after a manual hide. Existing automatic hiding rules and settings callback are unchanged.

0.2.4: chat background alpha applied each frame, transparent message/sidebar child panels, one opacity control (0-100%). Inline messages are now the default and the upgrade switches existing users once to inline; you can re-enable separate-line messages under Social & appearance and save. Existing opacity values, tabs, channel colors and history are preserved. Input controls remain readable. Native docking/OS windows may have different transparency behavior. No dependency changes.

0.2.5: automatic incoming tell pop-outs, enabled by default. Per-character public name and home-world conversation, same window reused, optional reopening after close, maximum 12 simultaneous conversation windows (1–20). Normal chat and original database retain all messages; no history replay opens windows. Settings > Mentions & sounds > Private messages. Pop-outs use the existing Chat 2 composer, with no automatic replies. New windows do not request keyboard focus. No auto creation in screenshot mode, PvP, forays, or while settings are being edited (recent pending tells can open after settings closes). Incoming tells with no usable public character link cannot open a window. New conversation starts with the incoming message, not a database history replay. Source only, not compiled/tested in game. No dependency changes.

0.2.6: build hotfix. Rename logout callback parameters so the tell queue uses a true discard. Restore the main chat viewport snapshot inside DrawChatLog for native tooltip positioning without changing the opacity fix. Automatic tell windows and other features unchanged. Source only; not compiled or tested in game. Dependency security warnings remain unresolved.


0.2.7: theme palette editor (accent, selected tab, controls, glow color/intensity, optional separate PM background), Amber/Lavender/Rose/Ocean presets, preview and palette reset. Theme takes precedence over old ImGui style when enabled. Glow is a layered outline, not a shader. Independent tag symbols/colors; native game friend list and direct optional sync IPC only, no FriendBeacon references. Separate conversation list with names, optional world, unread counts and * for open windows. Click an open window to focus it; closed conversations can be read in main chat and popped out with the context menu. List entries created from new incoming tells even if automatic popouts are disabled or limited (maximum 200 automatic conversation tabs, all tells remain in normal chat/history). Existing names/history/config paths retained. Screenshot mode masks private names; no automatic window creation in screenshot mode, PvP or forays. Source-only, not compiled or tested in game. Existing package vulnerability warnings remain.

0.2.8: draggable settings sidebar, 225 logical pixels by default, width stored in plugin configuration independently of other edits; narrow windows retain a usable content pane. Hover clipped section names to read them. Added concise explanations for private-message options, theme controls, friend tags and alerts. No changes to chat processing, PM routing, dependencies or FriendBeacon independence. Source only, not compiled or game-tested.

0.2.9 - Notification sound picker
Open /chatbeacon > Mentions & sounds. Choose a built-in chime, any of the
16 FFXIV chat sound effects, a local WAV/MP3, or silence for each alert.
Browse selects a local file; Test previews unsaved settings; Stop ends custom
file playback. File/chime volume is independent, native audio follows FFXIV.
Custom clips: up to 30 seconds and 20 MB. Existing WAV paths migrate automatically.
Choose a conversation in the same settings page to set or remove an individual
tell sound override (matching public character name and home world). Enable
incoming tell sounds and Save. Quiet mode and the shared cooldown still apply.
NAudio 2.2.1 is restored automatically by BUILD.cmd for local audio playback.
No FriendBeacon dependency. Source only; build and in-game verification required.

0.2.12: previous-session history defaults enabled once on upgrade; subsequent choices are retained. Restores on first logged-in framework tick with a valid receiver ID, captures receiver identity at receipt, and drains pending writes on graceful plugin unload. Existing SQLite WAL database path/schema and journaling are unchanged; no deletion or migration of history. Force-kill or power loss can still lose uncommitted messages. Source only, no local .NET/Dalamud build available.

0.2.14: PM bubble timestamps grouped into five-minute blocks, with date separators on day changes; exact time on hover. No timestamp rows when the conversation tab has timestamps disabled. Main chat and history persistence unchanged. Source only; compilation and in-game verification required.

0.2.15: Embedded built-in chimes in the DLL (no assembly location dependency), normalized their levels, used 44.1 kHz stereo PCM playback for built-ins, and added playback status below Test controls. Source only; compilation and Windows playback verification required.

0.2.16: PM bubbles use a bounded rich-text wrap and measured rendered height; replaced all three embedded chimes with gentle low-register tones. Source only; build and in-game test required.

0.2.17: Replaced embedded chimes with original soft felt-mallet tones; playback code and settings unchanged.

0.2.19: Dreamy for tells, Glass for mentions, Droplet for friend messages. Existing sound preferences are preserved. Confirm contributed audio redistribution permission and attribution before public release.

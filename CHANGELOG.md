# ChatBeacon changelog

## 0.2.40 — Animated emote layout hotfix (testing)
- Reserve an identical chat item for an emote whether its texture is loaded, loading or temporarily denied by the texture budget. Draw image pixels directly in that slot and use one GIF frame per UI frame across repeated instances. Permanent failures still fall back to text. Pending in-game reproduction and verification.

## 0.2.39 — Context menus, viewport performance and sidebar options
- Add independent, default-off visibility toggles for Search chat and Find conversations in the left sidebar. Hidden buttons take no space; commands remain available.
- Retain the original context menu with all actions directly available. Queue popup opening after message rendering and omit native right-click sound. Pin root and nested context menus to their owning viewport; user testing confirmed smooth opening and interaction. Keep local popup phase and frame interval diagnostics.
- Pin shared tooltips, emoji previews and input popups to their owning viewport. Defer position-lock configuration saves and flush pending saves on normal unload. Independent windows are unchanged; cross-monitor compatibility remains a smoke-test item.
- Message, player and item context menus open only on right-click. Left-click navigational links retain their existing behavior. Ordinary text clicks and drag-selection do not open the copy popup or play its sound.
- Defer rich link tooltips until after message drawing, cache the current tooltip's parsed text, and bound link highlight geometry. Hover highlighting remains immediate. Add lightweight draw-list previews (default), detailed previews and an off mode, and remove per-frame style lookups from URL warnings. Lightweight hover stutter resolved in user testing; polish the overlay with link-anchored positioning, theme accents, and cached font measurements. Updated appearance verified in user testing.

## 0.2.38 — Customization and stability public beta
- Public beta: back up settings and history before updating. Direct text selection is experimental.
- Add optional persistent unread pulses, left/top/bottom tab placement and direct single-message drag selection with Ctrl+C.
- Improve native map flag and position insertion while preserving active drafts.
- Reduce repeated emoji catalogue filtering and private message width calculations; retain bounded history rendering and emote memory budgets.
- Harden background message processing, web-client queues, plugin shutdown and character-session delivery.
- Make database migrations transactional, retain migration backups, isolate SQLite readers and serialize writers; preserve live delivery if history storage fails.
- Unify main and private history paging and conversation creation. Expand automated regression coverage to 313 checks.

## 0.2.35 — Unread tab highlights (development candidate)
- Highlight unread channels and private conversations in horizontal and sidebar layouts with the existing accent color. Optional slow pulse for four seconds after the most recent unread message, followed by a steady indicator until read. Respects existing unread modes and focused conversation behavior. No changes to chat rendering, history or scroll geometry. Both highlight and pulse are configurable. Pending compilation and runtime testing.

## 0.2.34 — Clipboard hotfix (testing)
- Restore whole-bubble context actions and emote-image copying without changing bubble geometry or scrolling. Add selectable read-only message text on demand. Retain rich payload menus and screenshot-mode masking of copied text.
- Return immediately from input character-filter callbacks, preserve native text editing shortcuts in the ImGui keybind path, and add explicit Copy draft / Paste into draft actions. Menu paste appends valid characters within the existing UTF-8 budget; native Ctrl+V handles selection. Runtime testing pending.

## 0.2.33 — Manual tell window fix (testing)
- Add explicit Tell tab window-mode actions. Apply window changes before drawing, remember manually docked private conversations across reloads, and respect this preference during automatic Tell handling. Right-click the private window header to dock it as well. Pending in-game verification.
- Queue explicit player-context-menu tell requests until the next UI frame. Open or reveal the dedicated conversation independently of automatic pop-out settings, reuse existing tabs case-insensitively, preserve one main tab, and restore saved history lazily. Pending in-game verification.

## 0.2.32 — Cross-plugin emote compatibility (development candidate)
- Expand regular shortcode coverage using 1565 matched XIV Messenger filenames (Unicode metadata from iamcal/emoji-data and github/gemoji; verified against Twemoji v14.0.2 PNG paths). Existing meanings take precedence. Add 37 common static BetterTTV ID fallbacks including GIGACHAD; use documented explicit CDN file extensions. Local catalogue survives failure of the global request. Add explicit asynchronous local Messenger cache import, writing only validated name/ID/type data to MessengerEmoteCatalog.json for next reload. No other plugin required for bundled entries; arbitrary unknown BTTV codes still depend on upstream search or imported mappings. Not full coverage of all 1712 bundled Messenger images or its changing user-specific BTTV library. Runtime testing pending.
- Address reports of PM windows not appearing until the Tell tab is selected. Publish live Tell events before ordinary tab distribution and web-interface forwarding, after persistence and character checks. Existing open private windows receive a one-shot non-focusing visual reveal on eligible incoming Tells. Retain deduplication, recipient validation, privacy/hide rules, reopen preference and limits. Pending runtime verification; exact cause of the reported symptom is not established.
- Add a local catalogue fallback for the popular PepeLaugh ID 5c548025009a2e73916b3a37 (static display); recognize unambiguous casing variants via an indexed lookup. Existing unresolved payloads can resolve against the local catalogue. Expose remote status in Emotes settings without revealing message text; stop further remote search requests for the session after authorization/rate-limit errors. Clarify Save requirement. Search access may be restricted upstream; exact XIV Messenger variant and live CDN availability remain unverified.
- Add default-off remote BetterTTV search for explicit unknown :shortcode: tokens. Persist the original text with an internal lookup payload; do not rewrite old plain-text history or change outgoing chat. Only names are sent, with a session cap of 64 unique names, serial requests, one-second pacing, bounded responses, cancellation and session positive/negative cache. Resolve exact spelling first, otherwise the first case-insensitive exact-name hit; never substitute partial matches. Reuse existing image/GIF loader and disk image cache. Unknown, blocked, disabled or unavailable names fall back to text. Existing picker catalogue and web emote endpoint unchanged; dynamic emotes appear as text in web chat. No renderer geometry/cache experiments reintroduced. Pending compilation, actual XIV Messenger compatibility and scrolling tests.

## 0.2.31 — Performance diagnostics (isolated development candidate)
- Scroll-stability branch starts from diagnostics-only commit 59d286c, which the user confirmed has a smooth All tab and minor pre-existing Tell/PM wheel stutter. Suppress bubble timestamp tooltips in the scrolled pane until 200 ms after the last wheel input; perform link eligibility scans only when the pointer is over a candidate bubble. No experimental culling, allocation changes, cached heights or scroll-target changes. Link and emote tooltips remain unchanged. Hypothesis only; pending compilation and same-condition scrolling verification.
- Add an opt-in 30-second capture using existing UI draw timestamps, with average/peak and phase timings, slow frame counts and no per-sample allocation. Capture continues while Settings is closed and expires automatically; hidden/skipped draws are excluded. Add an on-demand resource snapshot with nonblocking tab message counts, open PM counts, emote entries and encoded byte totals. Encoded bytes are not GPU memory or total plugin RAM. No cache eviction, animation, history, focus or database behavior changes. Based on the unreleased 0.2.30 banner; public feed and main remain untouched. Pending compilation and in-game comparison.

## 0.2.30 — Screenshot mode indicator (development candidate)
- Add a single-line, theme-aware Screenshot mode exit banner above the main chat. Draw before sizing either tab layout, adapt the label to narrow widths, and use the same webinterface refresh as the existing context-menu toggle. No UI space or text measurement when screenshot mode is off. Pending compilation and in-game layout testing. Public feed remains on 0.2.29.

## 0.2.29 — Keep typing in PMs (development candidate)
- Add default-off Keep typing after sending a PM. Request a single next-frame input refocus after a non-command PM draft is consumed, only if the window remains focused; Escape, mouse interactions and other focus requests cancel the pending refocus. Use ImGui's next-frame keyboard capture request instead of intercepting movement keys. Pending compilation and in-game keyboard testing.

## 0.2.28 — Opt-in sync tags and conversation controls (public beta)
- Remove the automatic Tell queue pause while Settings is open. Synchronize newly created, reopened and closed conversation windows by tab identifier into the settings editor without resetting unrelated edits. Automatic pop-outs still use saved settings and do not request input focus. Pending compilation and runtime testing.
- Add a default-on long PM draft preview above the existing composer when the text exceeds its input width. Bound the preview height, allow scrolling, and show a full-draft tooltip for small windows; keep the original Enter, autocomplete and byte budget. Prevent the main chat's rich preview from leaking into pop-out tooltips. Pending compilation and layout/focus verification.
- Add an independent, default-off outgoing Tell pop-out toggle; use only confirmed live messages with a unique linked recipient, reuse existing windows, preserve limits and focus. Add explicit cross-character read-only browsing in Find conversations, grouping by original receiver and contact. No database migration, message deletion or merging into live reply tabs. Older characters without stored names use local archive numbers. Pending compilation and runtime verification.
- Disable sync service tags by default for new configurations. Existing saved choices are preserved; native friend hearts remain enabled by default. Clarify the opt-in setting and existing refresh gating. Pending compilation and in-game verification. Published as v0.2.28.0.

## 0.2.27 — Group input routing (hotfix candidate)
- Assign fixed Party and Free Company sending channels to the stock group tabs, including a one-time migration of matching existing unassigned tabs. Explicit channel assignments and mixed filters are preserved. Use the effective channel for sending and recipient resolution, prevent stale Tell state from overriding group messages, and keep pop-out cleanup from changing the main chat channel. Explicit temporary channel shortcuts and slash commands remain available. Pending compilation and in-game routing verification. Public feed remains on 0.2.26.

## 0.2.26 — Quick position lock (development candidate)
- Add a lock/unlock button beside the main chat settings button, using the existing movement setting and saving only on clicks. Reserve space in the input toolbar and synchronize the open settings editor. Resizing and individual pop-out movement remain independent. Pending compilation and in-game testing. Public feed remains on 0.2.25.

## 0.2.25 — Scrollable Messenger history (development candidate)
- Replace Older messages, Newer and Latest controls with scroll-triggered paging in ordinary Messenger and Hybrid tabs/pop-outs. Use overlapping 200-message pages with a 100-message step, pinned message IDs for older pages, and restore the boundary row's viewport offset after rendering. Existing history limits and the dedicated PM renderer are unchanged. Pending compilation and in-game scroll, live-message and FPS testing. Public feed stays on 0.2.24 until separately packaged and published.

## 0.2.24 — Tell window visibility (experimental beta)
- Newly created and automatically reopened private windows request a one-time visual raise and expansion, without changing keyboard focus. Adds privacy-safe debug messages to distinguish conversation creation from window drawing. Candidate fix for delayed visibility; the reported intermittent issue has not yet been reproduced.

## 0.2.23 — Messenger polish (public beta)
- Build version bumped to 0.2.23.0 after iterative in-game testing of 0.2.22. Includes all changes below, notably grouped sender headers, separate world visibility, improved emoji picker, self-alignment, Tell routing and hover-only accents.
- Published as public beta v0.2.23.0.

- Initialize the main chat input channel after reload/login even when the native label is empty. Refresh native routing after standalone channel commands, isolate per-tab channel state and preserve explicit slash commands after Tell activation. Fixed-channel tabs retain their configured recipient. Pending reload and channel-switch runtime testing.

- Restore the compact bubble width allowance and skip native word wrapping when a rich text chunk already fits at the active font size. Prevents needless short-word wrapping while retaining sender grouping and alignment. Pending runtime visual verification.

- Align separated sender names with the outer bubble edges, not their padded interiors. Right-side headers use measured rich-text group widths to correct small icon/text width discrepancies; narrow windows still wrap. Message bubble sizing is unchanged. Pending runtime visual verification.

- Remember the last identifiable sender on each side of Messenger independently, with an optional 1–5 minute repeat interval and resets at channel/date/timestamp breaks, system messages and mentions. Use two local value-type records per render pass, no new database work or history scan. Add adjustable 65–100% sender header size (80% default) with cached font handles rebuilt only on font/settings changes. Pending compilation, visual and FPS testing.

- Show other players' known home worlds even when the native sender text omits the world suffix (e.g. same-world Shout, Say, Party). Use the original linked player identity and a lazily cached display-only sender view; no object-table scans, network requests, database changes or guessed worlds. Pending runtime verification.

- Per-channel Messenger layout overrides: global, names-above, or compact Hybrid with smaller inline names. Party, cross-world party, Alliance, Shout and Yell default to Hybrid; other channels inherit the global setting. Optional own-name suppression in Hybrid excludes tells. Existing sender grouping, rich links and cached header fonts are reused; no additional background processing or history scans. Classic/Stacked and dedicated PM pop-outs are unchanged. Pending compilation and in-game layout/FPS verification.

- Split the crowded settings pages into focused sidebar sections for layout, sender names/worlds, per-channel layouts, bubbles, theme, tags, private messages and sounds. Search matches common setting keywords as well as section names; switching pages returns to the top. Settings header now reads the actual manifest version instead of a hardcoded 0.2.22. Existing configuration values and save behavior are unchanged. Pending in-game verification.

- Remember the last explicitly selected private-message window for ordinary Enter activation, with an opt-out in Private messages settings. Main chat interaction, explicit channel shortcuts, hidden/closed PMs and logout clear priority. Incoming tells do not select the window. Focus changes do not alter recipient routing. Pending in-game keyboard and focus verification before publishing.

## 0.2.22 — Messenger everywhere (development, not publicly released)
- Optional Messenger layout for main chat and ordinary channel pop-outs, retaining the classic and stacked modes.
- Channel labels, rich sender/content chunks, local-player alignment, social tags and grouped timestamps.
- Display up to 200 messages per history page in Messenger mode, with older/newer/latest navigation. System messages stay compact.
- Default compact Messenger density: inline names where they fit, centered date/time dividers (optional inline times), tighter padding, responsive bubble width, and channel labels only in mixed tabs. Optional roomy mode preserves the stacked appearance; private PM pop-outs are unchanged.
- Optional incoming/outgoing bubble colors and adjustable corner roundness, including existing PM pop-outs.
- Search saved tell conversations by character and home world, with a read-only local archive, 100-message pages, and explicit restoration of a normal reply tab (latest 10,000 saved matching tells). Unidentified legacy tells remain accessible via database history.
- Optional separate plain message text color, default name color, friend name color and per-character name overrides. Search the friend palette in Chat colours or right-click a linked player name. Existing channel colors, rich links and explicit game colors remain available.
- Emotes require explicit colon-delimited shortcodes by default; optional legacy bare-word mode. Searchable smiley picker in main chat and input-enabled pop-outs, with 64 static Twemoji choices and existing BetterTTV catalog/hover previews. Inserts text into the draft, never sends automatically. Twemoji graphics fetched on demand from pinned CDN; attribution in Emotes settings and README.
- All three built-in chimes (Dreamy, Glass, Droplet) are selectable for every notification and personal tell override. Existing notification defaults and custom sound settings are preserved.
- Optional message-length bar below the input in all layouts and input-enabled pop-outs; theme accent, amber and red warning states, with draft and estimated outgoing UTF-8 byte counts on hover. Does not change sending or truncation behavior.
- Per-channel notification sounds for incoming player chat, with individual linkshell and cross-world linkshell slots, party/cross-party (inherit or override), alliance, FC, Say/Yell/Shout, Novice Network and emotes. ExtraChat slots and PvP team type are supported when delivered as linked player messages; automatic alerts remain disabled in PvP. All new channel alerts opt-in, sharing quiet mode and the global 2.5-second cooldown. Per-message priority: tells, mentions, channel, friends. Existing PM, party and personal choices preserved.
- Private conversation windows and tabs automatically restore the latest 10,000 matching saved tells, across sessions, from a separate read-only query scoped to the logged-in character and linked contact. Merges with live messages by ID; closing docks the tab and never deletes stored messages. Failed history decoding no longer marks rows deleted. Older history remains in the archive. Pending close/reopen and restart regression tests.
- Fix stretched emoji picker by using fixed 36px cells with six columns and wrapping attribution outside the grid. Hearts appear first; native game-symbol tab inserts literal characters such as ♥ and ♡ without requiring ChatBeacon on the recipient's side. Native picker remains available with image emotes disabled.
- Main chat channel picker now lists recent tell recipients and existing private conversations (including open pop-outs). Selecting a recipient keeps Tell as the main input channel, so Enter can focus the ordinary chat input for repeated replies. Permanent reply shortcuts retain the named target; temporary non-tell shortcuts no longer route to a stale tell target. Pending in-game routing and focus tests.
- Fix Messenger self-alignment for ordinary channels by checking original linked sender name and home world when relation/content-ID metadata is missing. Incoming/outgoing tells retain their explicit direction. Preserve the chosen main input channel when native callbacks lag; never request an unnamed Tell channel. Pending runtime verification.
- Subtle idle Messenger bubble colors with a brighter highlight only on the hovered message, in main chat and private pop-outs. Custom idle colors remain unchanged.
- Exclude the removed Boss emote asset by ID, fall back to text on missing CDN images without error stack traces, and avoid logging the full BetterTTV catalog. Add rate-limited timing breakdowns for slow UI frames; the source of the observed startup hitch still needs runtime measurement.
- The existing conversation world visibility setting now also controls displayed world suffixes in old and new message headers and private conversation headers. Rendering uses a separate cached view of the original sender chunks; world IDs, player links and database contents are unchanged. Classic message height caches are invalidated when the setting changes. Pending in-game verification.
- Separate own-world visibility from other-player worlds, adding a display-only local home-world suffix where the original sender name supports it. Tell headers still represent the other person. The emoji picker opens on Game symbols each time, with Game symbols first and an eight-column grid sized to the search field and tab labels. Pending runtime verification.
- Messenger names can appear on a separate row anchored to the sender's side, independent of bubble width. Optional consecutive-message grouping suppresses repeated names for the same identity, direction and channel, breaking at timestamps, system messages, mentions or five-minute gaps. Both options default on and can be independently disabled to restore the previous inline layout. Private conversation pop-outs retain their dedicated design. Pending runtime verification.
- Refine separated Messenger sender headers to share the bubble's inner text edge, match real social-tag spacing, and reduce the gap before the first bubble. Body-only bubbles no longer reserve unused inline-header width. Pending in-game visual verification.
- Classic timestamp table and duplicate collapse remain available in classic modes. Pending compilation and runtime verification; public feed unchanged.

## 0.2.21 — Fonts and UI visibility
- Interface font size independent of message font; optional private-message size override.
- Scope rich text, message icons and bubble measurement to the selected message font; invalidate cached message heights after font rebuilds.
- Respect the actual game UI hidden state independently of Dalamud's global preference, including PM pop-outs.
- Maintainer confirmed independent font sizes and game UI hiding; release packaging succeeded and the public installation feed was updated to 0.2.21. Automatic update installation still needs confirmation.

## 0.2.20 — First public beta
- Use Microsoft.Data.Sqlite.Core 10.0.14, SQLitePCLRaw.config.e_sqlite3 3.0.5 and SourceGear.sqlite3 3.53.4 instead of the legacy native package. Database schema unchanged; log the runtime SQLite version.
- Remove ImageSharp and its unused image conversion helper. Use SkiaSharp 4.153.1 for animated GIF emotes; static emotes still use Dalamud textures.
- Limit GIF dimensions, encoded size, frame count and total decoded pixels; dispose partially loaded textures on decode failure.
- Enable transitive NuGet auditing and provide a strict dependency check. Keep MessagePack 3.1.12.
- Windows compilation, strict dependency audit and maintainer in-game smoke tests passed; public beta release and installation manifest published. Maintainer verified installation through the feed and preservation of existing settings.

## 0.2.19 — New notification sounds
- Replaced the three bundled chimes with community-contributed Dreamy (incoming tell), Glass (mention), and Droplet (friend message).
- Sound picker and playback status display the new names. Existing custom sound selections, volume and enable toggles are preserved.
- Development preview: confirm permission and credit for contributed audio before public redistribution.

## 0.2.18 — Distribution preparation (unverified development build)
- New independent plugin icon and repository documentation.
- Release packaging script and custom-repository manifest generation.
- MessagePack candidate update from 3.1.7 to 3.1.12; lockfile regenerated by the next restore.
- In-game changelog and fork-specific support wording.
- Known ImageSharp and SQLite advisories remain release blockers.

## 0.2.17
- Replaced built-in notification sounds with softer original plucks.

## 0.2.16–0.2.12
- Improved bubble sizing, grouped timestamps and audio diagnostics.
- Restored previous-session history and improved graceful shutdown saving.

## 0.2.11–0.2.5
- Messenger-style PM windows, configurable notification sounds, custom themes, conversation list and automatic tell pop-outs.

## 0.2.4–0.2.0
- Inline messages, opacity fixes, settings redesign, social badges and mention alerts on the original Chat 2 engine.

# ChatBeacon

<img src="ChatTwo/images/icon.png" width="128" alt="ChatBeacon icon">

**Professional yapper equipment.**

An unofficial, independent fork of [Chat 2](https://github.com/Infiziert90/ChatTwo) (1.41.2) for Final Fantasy XIV and Dalamud API 15. ChatBeacon is not affiliated with the Chat 2 developers, Dalamud or Square Enix.

## Features

- Custom chat themes, adjustable sidebars, compact and stacked layouts.
- Automatic tell windows, individual conversations and messenger-style bubbles.
- Local SQLite chat history and previous-session restoration.
- Friend hearts, optional sync badges, mentions and message search. Independent message and per-character name colors in the v0.2.22 candidate.
- Sixteen native game notification sounds, community-contributed chimes (Dreamy, Glass, Droplet), WAV/MP3 files and per-conversation sound choices.
- No FriendBeacon dependency. Sync badges require the corresponding optional sync plugin.

## Installation

**Public beta.** Requires Dalamud API 15. This is an unofficial custom repository, not an official Dalamud listing.

1. Open Dalamud settings (`/xlsettings`) and go to **Experimental → Custom Plugin Repositories**.
2. Add the following URL, enable the repository, then save:

   ```text
   https://raw.githubusercontent.com/hebbune/ChatBeacon/main/pluginmaster.json
   ```

3. Open `/xlplugins`, search for **ChatBeacon**, and install it.
4. Disable Chat 2 and any previous ChatBeacon development copy before enabling the installed plugin. Back up your configuration and chat history when migrating.

[Beta releases](https://github.com/hebbune/ChatBeacon/releases) · [Report a bug](https://github.com/hebbune/ChatBeacon/issues)

Future releases will use the same repository URL. The maintainer verified installation through the feed on v0.2.20. Please report problems with this fork to this repository.

For local development on Windows, install the .NET 10 SDK and use `BUILD.cmd` with a matching Dalamud installation. Maintainers can use `PUBLISH.cmd` for guarded release publishing; see [RELEASING.md](RELEASING.md).

## Commands

- `/chatbeacon` — settings
- `/chatbeacon show` — show chat
- `/cbsearch` — quick search
- `/cbconversations` — search saved private conversations (v0.2.22 development candidate)
- `/cbhistory` — database viewer
- `/cbclear` — clear chat log (use with care)

## Privacy and support

Chat history and settings are stored locally by the plugin. The inherited optional web interface and external emote functionality are separate features; review their settings before enabling them. Do not upload private chat databases, settings, logs or credentials to GitHub. Report problems with this fork to its own repository, not to upstream Chat 2 maintainers. Third-party FFXIV plugins are against the game's terms of service; use at your own discretion.

## Credits and license

Based on Chat 2 by Infi and Anna, including contributions from the upstream project and its translators. The original [EUPL-1.2 license](LICENCE) is retained. ChatBeacon modifications are distributed under EUPL-1.2 as well. See [CHANGELOG.md](CHANGELOG.md) for modifications, and the original repository for upstream history and credits. Upstream IPC compatibility notes are in [ipc.md](ipc.md). The ChatBeacon icon is included with this fork. Dreamy, Glass and Droplet were contributed by a community member; confirm their preferred credit and redistribution permission before a public release.

## Emoji artwork (v0.2.22 candidate)

Regular emoji artwork: [Twemoji](https://github.com/twitter/twemoji), copyright Twitter, Inc. and contributors, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Unmodified PNG graphics loaded on demand from the pinned v14.0.2 CDN; BetterTTV emotes remain separate. No XIV Instant Messenger code or bundled emoji assets are copied. Shortcodes are sent as ordinary chat text.

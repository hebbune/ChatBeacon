# ChatBeacon

<img src="ChatTwo/images/icon.png" width="128" alt="ChatBeacon icon">

**Professional yapper equipment.**

An unofficial, independent fork of [Chat 2](https://github.com/Infiziert90/ChatTwo) (1.41.2) for Final Fantasy XIV and Dalamud API 15. ChatBeacon is not affiliated with the Chat 2 developers, Dalamud or Square Enix.

## Features

- Custom chat themes, adjustable sidebars, compact and stacked layouts.
- Automatic tell windows, individual conversations and messenger-style bubbles.
- Local SQLite chat history and previous-session restoration.
- Friend hearts, optional sync badges, mentions and message search.
- Sixteen native game notification sounds, community-contributed chimes (Dreamy, Glass, Droplet), WAV/MP3 files and per-conversation sound choices.
- No FriendBeacon dependency. Sync badges require the corresponding optional sync plugin.

## Installation

**Development preview only.** No hosted binary release has been published yet. Known dependency advisories must be resolved and a local build tested before public distribution. See [SECURITY.md](SECURITY.md).

For local testing on Windows: install the .NET 10 SDK, run XIVLauncher/Dalamud API 15, extract the source to a new folder and run `BUILD.cmd`. Disable Chat 2 and any older ChatBeacon development DLL before enabling `Plugin/ChatBeacon.dll` through Dalamud's development plugin locations. Do not run the original Chat 2 simultaneously with this fork. Back up your existing ChatBeacon configuration and message database before updating.

Once a verified binary release and repository manifest are hosted, users can install via Dalamud's custom repositories setting instead. See [RELEASING.md](RELEASING.md).

## Commands

- `/chatbeacon` — settings
- `/chatbeacon show` — show chat
- `/cbsearch` — quick search
- `/cbhistory` — database viewer
- `/cbclear` — clear chat log (use with care)

## Privacy and support

Chat history and settings are stored locally by the plugin. The inherited optional web interface and external emote functionality are separate features; review their settings before enabling them. Do not upload private chat databases, settings, logs or credentials to GitHub. Report problems with this fork to its own repository, not to upstream Chat 2 maintainers. Third-party FFXIV plugins are against the game's terms of service; use at your own discretion.

## Credits and license

Based on Chat 2 by Infi and Anna, including contributions from the upstream project and its translators. The original [EUPL-1.2 license](LICENCE) is retained. ChatBeacon modifications are distributed under EUPL-1.2 as well. See [CHANGELOG.md](CHANGELOG.md) for modifications, and the original repository for upstream history and credits. Upstream IPC compatibility notes are in [ipc.md](ipc.md). The ChatBeacon icon is included with this fork. Dreamy, Glass and Droplet were contributed by a community member; confirm their preferred credit and redistribution permission before a public release.

# ChatBeacon regression checks

Run from the repository root with .NET 10:

```powershell
dotnet run --project tests/ChatBeacon.Regression/ChatBeacon.Regression.csproj -c Release -- .
```

The runner compiles production policy source directly and tests location draft byte limits, duplicate insertion, PM page bounds and overlap, and emote texture reservation arithmetic. Source guards cover integration paths and packaging safeguards; these are not behavioral integration tests. CI also parses the two PowerShell publishing scripts. No FFXIV installation or game SDK is required.

Before releasing, compile the actual plugin with the local Dalamud SDK and smoke-test native map flags, position links, active and inactive drafts, manual and automatic PM windows with settings open, long history scrolling, emote loading/eviction, plugin reload, and history persistence. Do not treat the standalone runner as an in-game FPS or native-hook test.

## Final pre-release QA (actual game required)

Back up the ChatBeacon configuration directory and history database while the plugin is unloaded. Include any SQLite WAL/SHM files if present. Do not test migration failures against real history.

- Build with the local Dalamud SDK, load the test DLL, and verify version 0.2.38.0.
- Switch Left/Top/Bottom while Party or Tell is selected; verify channel, draft, tab switching and resize behavior.
- Test manual, automatic and archived PMs with settings open; dock, reopen, close and save/discard unrelated settings.
- Verify location flags, <pos>, <flag>, item links and active drafts in main chat and PMs. Confirm the intended channel and recipient before sending.
- Enable direct selection; drag forward/backward across wrapped lines, Unicode and emoji; Ctrl+C must copy the expected text. Check links and screenshot mode.
- Verify unread highlighting modes, animated emotes, blocklist, picker search and custom notification sounds.
- Scroll long histories in main and PM windows while messages arrive, resize, and jump to latest. Reopen/reload and confirm saved history.
- Change characters with queued messages/history loads; confirm no previous-character messages appear in current live tabs.
- If the optional web interface is used, test start/stop/restart, reconnect, and multiple clients. Keep it off when unused.
- Capture a comparable 30-second performance sample with the same layout, tab count, emotes and scene as the baseline.

CI does not compile the Dalamud plugin or automate these native UI/game checks. Do not publish until the actual build and targeted smoke tests pass.

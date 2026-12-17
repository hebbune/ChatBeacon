# ChatBeacon regression checks

Run from the repository root with .NET 10:

```powershell
dotnet run --project tests/ChatBeacon.Regression/ChatBeacon.Regression.csproj -c Release -- .
```

The runner compiles production policy source directly and tests location draft byte limits, duplicate insertion, PM page bounds and overlap, and emote texture reservation arithmetic. Source guards cover integration paths and packaging safeguards; these are not behavioral integration tests. CI also parses the two PowerShell publishing scripts. No FFXIV installation or game SDK is required.

Before releasing, compile the actual plugin with the local Dalamud SDK and smoke-test native map flags, position links, active and inactive drafts, manual and automatic PM windows with settings open, long history scrolling, emote loading/eviction, plugin reload, and history persistence. Do not treat the standalone runner as an in-game FPS or native-hook test.

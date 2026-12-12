# Security and release status

The v0.2.20 public beta replaces the previously reported vulnerable dependencies. On 2026-12-12, the maintainer reported a successful strict NuGet audit (no known vulnerabilities reported), a clean build (zero warnings and errors), and seven passing in-game smoke tests. The release packaging build also succeeded. These results do not guarantee absence of vulnerabilities.

- MessagePack: 3.1.12, retained from v0.2.19.
- ImageSharp 3.1.12: removed from the project and both source references. Animated GIF emotes use SkiaSharp 4.153.1 with bounded decoded dimensions and frame count. Static emotes still use Dalamud's texture provider. No Six Labors license is required by the fork's direct dependencies.
- SQLitePCLRaw.lib.e_sqlite3 2.1.10: replaced with Microsoft.Data.Sqlite.Core 10.0.14, SQLitePCLRaw.config.e_sqlite3 3.0.5 and SourceGear.sqlite3 3.53.4. This follows the SQLitePCLRaw v3 migration guidance. No database schema change. Confirm the actual runtime version in the Dalamud log and test existing history on a backup.
- New native dependencies must be present in the build and packaging output; audit all resolved direct and transitive packages, including SkiaSharp. NuGet auditing is not a guarantee of native library security.

Run CHECK-DEPENDENCIES.cmd to restore with advisory warnings treated as errors, then build and inspect build.log. Do not suppress audit warnings. Verify GIF playback (including transparency and multi-frame disposal), static emotes, history restoration, PMs, sounds and plugin reload. Review third-party license notices and regenerate/commit packages.lock.json before release. PACKAGE-RELEASE.ps1 independently enforces the strict audit.

Keep the public feed empty until testing passes and contributed audio redistribution is approved.

Report security issues privately; never post chat databases, tokens or full configuration files.

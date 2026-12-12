# Security and release status

The development build is not a security-cleared release. Previous build logs reported NU1902 and NU1903 warnings for MessagePack, ImageSharp and SQLitePCLRaw. MessagePack has been bumped to 3.1.12, but the new dependency graph has not been restored or audited here.

Remaining known blockers:
- SixLabors.ImageSharp 3.1.12: multiple high/moderate advisories; investigate a compatible supported upgrade and its license obligations, especially the inherited external emote image decoding.
- SQLitePCLRaw.lib.e_sqlite3 2.1.10 (transitive): GHSA-2m69-gcr7-jv3q. The 0.2.20 candidate replaces Microsoft.Data.Sqlite with Microsoft.Data.Sqlite.Core 9.0.0 plus SQLitePCLRaw.bundle_e_sqlite3 3.0.5 and SourceGear.sqlite3 3.53.4. Restore, inspect the full graph, verify the actual native DLL loads and test database access on a backup before merging.
- Patched ImageSharp releases require a build-time Six Labors license (3.2.0 and 4.x); do not bypass licensing. Request a valid assembly-scoped open-source/source-available license or migrate the animated emote decoder to a supported alternative. See https://docs.sixlabors.com/articles/imagesharp/index.html. Do not commit license keys.

Do not suppress NuGet audit warnings to publish a release. `PACKAGE-RELEASE.ps1` treats NU1901–NU1904 as errors, audits transitive dependencies, and refuses to package if the build fails. Before publishing, also test the plugin in game and inspect the resolved dependency graph and license notices. Commit the regenerated packages.lock.json after the validated restore.

Report security issues privately to the fork maintainer; do not post private chat history, tokens or full configuration files in public issues.

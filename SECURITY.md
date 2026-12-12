# Security and release status

The development build is not a security-cleared release. Previous build logs reported NU1902 and NU1903 warnings for MessagePack, ImageSharp and SQLitePCLRaw. MessagePack has been bumped to 3.1.12, but the new dependency graph has not been restored or audited here.

Remaining known blockers:
- SixLabors.ImageSharp 3.1.12: multiple high/moderate advisories; investigate a compatible supported upgrade and its license obligations, especially the inherited external emote image decoding.
- SQLitePCLRaw.lib.e_sqlite3 2.1.10 (transitive): GHSA-2m69-gcr7-jv3q. No patched release is listed for that legacy package; migrate the native SQLite dependency and validate existing database access and backups.

Do not suppress NuGet audit warnings to publish a release. `PACKAGE-RELEASE.ps1` treats NU1901–NU1904 as errors, audits transitive dependencies, and refuses to package if the build fails. Before publishing, also test the plugin in game and inspect the resolved dependency graph and license notices. Commit the regenerated packages.lock.json after the validated restore.

Report security issues privately to the fork maintainer; do not post private chat history, tokens or full configuration files in public issues.

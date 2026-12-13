# Requires Windows PowerShell or PowerShell 7, .NET 10, and a local API 15 Dalamud SDK.
# Does not upload anything. Run from a clean source checkout.
param(
    [Parameter(Mandatory=$true)][ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_.-]+$')][string]$Repository,
    [ValidatePattern('^[A-Za-z0-9_.-]+$')][string]$Branch = 'main',
    [switch]$TestedInGame,
    [switch]$AllowUntestedBeta
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if ($TestedInGame -and $AllowUntestedBeta) { throw 'Choose exactly one testing status.' }
if (-not $TestedInGame -and -not $AllowUntestedBeta) { throw 'Smoke-test first or explicitly request an untested beta with -AllowUntestedBeta.' }
$project = Join-Path $PSScriptRoot 'ChatTwo/ChatBeacon.csproj'
$yaml = Join-Path $PSScriptRoot 'ChatTwo/ChatBeacon.yaml'
$repoUrl = "https://github.com/$Repository"
# Update repository attribution for this fork before building.
$contents = Get-Content $yaml -Raw
$contents = $contents -replace '(?m)^repo_url:.*$', "repo_url: $repoUrl"
if ($AllowUntestedBeta) {
    $notice = '  - Untested in game: public beta for early feedback. Back up settings and history before updating.'
    if (-not $contents.Contains($notice)) {
        $contents = $contents -replace '(?m)^changelog: \|-\r?
$root = Join-Path $PSScriptRoot 'release-out'
if (Test-Path $root) { throw 'Move or remove release-out before creating a new release.' }
$build = Join-Path $root 'build'
New-Item -ItemType Directory -Path $build -Force | Out-Null
# Explicit all-dependency audit; fail on any known vulnerability or unavailable audit data.
$properties = @('-p:NuGetAudit=true','-p:NuGetAuditMode=all','-p:NuGetAuditLevel=low','-p:WarningsAsErrors=NU1900%3BNU1901%3BNU1902%3BNU1903%3BNU1904%3BNU1905')
& dotnet restore $project @properties
if ($LASTEXITCODE -ne 0) { throw 'Restore or security audit failed. Do not publish.' }
& dotnet build $project -c Release --no-restore -o $build @properties
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
$manifestPath = Join-Path $build 'ChatBeacon.json'
if (!(Test-Path $manifestPath) -or !(Test-Path (Join-Path $build 'ChatBeacon.dll'))) { throw 'Missing binary or manifest.' }
$m = Get-Content $manifestPath -Raw | ConvertFrom-Json
if ($m.InternalName -ne 'ChatBeacon' -or $m.DalamudApiLevel -ne 15 -or $m.RepoUrl -ne $repoUrl -or $m.AssemblyVersion -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Unexpected generated manifest.' }
$version = $m.AssemblyVersion
$tag = "v$version"
$iconDir = Join-Path $build 'images'
New-Item -ItemType Directory -Force -Path $iconDir | Out-Null
Copy-Item 'ChatTwo/images/icon.png' (Join-Path $iconDir 'icon.png') -Force
Copy-Item 'LICENCE' (Join-Path $build 'LICENCE') -Force
Copy-Item 'CHANGELOG.md' (Join-Path $build 'CHANGELOG.md') -Force
# Only fresh build output, never the installed config or chat database.
$zip = Join-Path $root 'ChatBeacon.zip'
Compress-Archive -Path (Join-Path $build '*') -DestinationPath $zip
$link = "$repoUrl/releases/download/$tag/ChatBeacon.zip"
$entry = [ordered]@{
    Author=$m.Author; Name=$m.Name; InternalName=$m.InternalName; AssemblyVersion=$version
    Description=$m.Description; Punchline=$m.Punchline; RepoUrl=$repoUrl
    ApplicableVersion=$m.ApplicableVersion; DalamudApiLevel=$m.DalamudApiLevel; Tags=$m.Tags
    Changelog=$m.Changelog; IsHide=$false; IsTestingExclusive=$false; AcceptsFeedback=$false
    IconUrl="https://raw.githubusercontent.com/$Repository/$tag/ChatTwo/images/icon.png"
    DownloadLinkInstall=$link; DownloadLinkUpdate=$link; DownloadLinkTesting=$link
    LastUpdate=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds().ToString()
}
$manifest = ConvertTo-Json -InputObject @($entry) -Depth 10
[IO.File]::WriteAllText((Join-Path $root 'pluginmaster.json'), $manifest, [Text.UTF8Encoding]::new($false))
Get-FileHash $zip -Algorithm SHA256 | Format-List
Write-Host "Prepared $tag. Commit source (including regenerated lockfile), create that tag/release, upload ChatBeacon.zip, then publish pluginmaster.json at repository root on $Branch. Verify both URLs first."
Write-Host "Repository URL after publication: https://raw.githubusercontent.com/$Repository/$Branch/pluginmaster.json"
, ("changelog: |-" + [Environment]::NewLine + $notice)
    }
}
[IO.File]::WriteAllText($yaml, $contents, [Text.UTF8Encoding]::new($false))
$root = Join-Path $PSScriptRoot 'release-out'
if (Test-Path $root) { throw 'Move or remove release-out before creating a new release.' }
$build = Join-Path $root 'build'
New-Item -ItemType Directory -Path $build -Force | Out-Null
# Explicit all-dependency audit; fail on any known vulnerability or unavailable audit data.
$properties = @('-p:NuGetAudit=true','-p:NuGetAuditMode=all','-p:NuGetAuditLevel=low','-p:WarningsAsErrors=NU1900%3BNU1901%3BNU1902%3BNU1903%3BNU1904%3BNU1905')
& dotnet restore $project @properties
if ($LASTEXITCODE -ne 0) { throw 'Restore or security audit failed. Do not publish.' }
& dotnet build $project -c Release --no-restore -o $build @properties
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
$manifestPath = Join-Path $build 'ChatBeacon.json'
if (!(Test-Path $manifestPath) -or !(Test-Path (Join-Path $build 'ChatBeacon.dll'))) { throw 'Missing binary or manifest.' }
$m = Get-Content $manifestPath -Raw | ConvertFrom-Json
if ($m.InternalName -ne 'ChatBeacon' -or $m.DalamudApiLevel -ne 15 -or $m.RepoUrl -ne $repoUrl -or $m.AssemblyVersion -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Unexpected generated manifest.' }
$version = $m.AssemblyVersion
$tag = "v$version"
$iconDir = Join-Path $build 'images'
New-Item -ItemType Directory -Force -Path $iconDir | Out-Null
Copy-Item 'ChatTwo/images/icon.png' (Join-Path $iconDir 'icon.png') -Force
Copy-Item 'LICENCE' (Join-Path $build 'LICENCE') -Force
Copy-Item 'CHANGELOG.md' (Join-Path $build 'CHANGELOG.md') -Force
# Only fresh build output, never the installed config or chat database.
$zip = Join-Path $root 'ChatBeacon.zip'
Compress-Archive -Path (Join-Path $build '*') -DestinationPath $zip
$link = "$repoUrl/releases/download/$tag/ChatBeacon.zip"
$entry = [ordered]@{
    Author=$m.Author; Name=$m.Name; InternalName=$m.InternalName; AssemblyVersion=$version
    Description=$m.Description; Punchline=$m.Punchline; RepoUrl=$repoUrl
    ApplicableVersion=$m.ApplicableVersion; DalamudApiLevel=$m.DalamudApiLevel; Tags=$m.Tags
    Changelog=$m.Changelog; IsHide=$false; IsTestingExclusive=$false; AcceptsFeedback=$false
    IconUrl="https://raw.githubusercontent.com/$Repository/$tag/ChatTwo/images/icon.png"
    DownloadLinkInstall=$link; DownloadLinkUpdate=$link; DownloadLinkTesting=$link
    LastUpdate=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds().ToString()
}
$manifest = ConvertTo-Json -InputObject @($entry) -Depth 10
[IO.File]::WriteAllText((Join-Path $root 'pluginmaster.json'), $manifest, [Text.UTF8Encoding]::new($false))
Get-FileHash $zip -Algorithm SHA256 | Format-List
Write-Host "Prepared $tag. Commit source (including regenerated lockfile), create that tag/release, upload ChatBeacon.zip, then publish pluginmaster.json at repository root on $Branch. Verify both URLs first."
Write-Host "Repository URL after publication: https://raw.githubusercontent.com/$Repository/$Branch/pluginmaster.json"

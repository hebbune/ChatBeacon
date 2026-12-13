# Maintainer-only. Run PUBLISH.cmd, no elevation required.
param([switch]$AllowUntestedBeta)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$repo = 'hebbune/ChatBeacon'
$repoUrl = "https://github.com/$repo"
$feedUrl = "https://raw.githubusercontent.com/$repo/main/pluginmaster.json"

function Run-Checked([string]$Exe, [string[]]$Arguments) {
    $ErrorActionPreference = 'Continue'
    & $Exe @Arguments
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "$Exe failed (exit $code). No further publishing steps were run." }
}
function Get-RemoteMain {
    $remote = @(Run-Checked git @('ls-remote','--heads','origin','refs/heads/main'))
    if ($remote.Count -ne 1 -or "$($remote[0])" -notmatch '^([a-f0-9]{40,64})\s+refs/heads/main$') {
        throw 'Cannot determine remote main.'
    }
    return $Matches[1]
}
function Assert-RemoteMain([string]$Expected) {
    if ((Get-RemoteMain) -ne $Expected) {
        throw 'Remote main changed. Reconcile source before publishing; never force-push.'
    }
}
function Commit-Selected([string]$Message, [string[]]$Paths) {
    Run-Checked git (@('add','--') + $Paths) | Out-Host
    $staged = @(Run-Checked git @('diff','--cached','--name-only'))
    foreach ($path in $staged) {
        if ($path -notin $Paths) { throw "Unexpected staged file: $path" }
    }
    if ($staged.Count -gt 0) {
        Run-Checked git @('-c','user.name=hebbune','-c','user.email=266506185+hebbune@users.noreply.github.com','commit','-m',$Message) | Out-Host
    }
}

foreach ($tool in @('git','gh','dotnet','curl.exe','powershell.exe')) {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "Missing tool: $tool" }
}
$origin = (Run-Checked git @('remote','get-url','origin') | Out-String).Trim()
if ($origin -notin @("$repoUrl.git", $repoUrl, "git@github.com:$repo.git")) { throw "Unexpected origin: $origin" }
$working = @(Run-Checked git @('status','--porcelain','--untracked-files=no'))
if ($working.Count -gt 0) { $working | Out-Host; throw 'Tracked files are modified or staged. Review them before publishing.' }
Run-Checked git @('switch','main') | Out-Host
Run-Checked git @('pull','--ff-only','origin','main') | Out-Host
$base = (Run-Checked git @('rev-parse','HEAD') | Out-String).Trim()
Assert-RemoteMain $base
$untracked = @(Run-Checked git @('ls-files','--others','--exclude-standard'))
if ($untracked.Count -gt 0) { $untracked | Out-Host; throw 'Untracked source files found. Review or move them before packaging.' }
Run-Checked gh @('auth','status','--hostname','github.com') | Out-Host
$visibility = (Run-Checked gh @('repo','view',$repo,'--json','visibility','--jq','.visibility') | Out-String).Trim()
if ($visibility -ne 'PUBLIC') { throw 'Repository is not public.' }

[xml]$project = Get-Content -LiteralPath 'ChatTwo/ChatBeacon.csproj' -Raw
$version = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Expected four-part project version.' }
$tag = "v$version"
$old = @(Get-Content -LiteralPath 'pluginmaster.json' -Raw | ConvertFrom-Json | Where-Object { $_.InternalName -eq 'ChatBeacon' })
if ($old.Count -ne 1) { throw 'Expected exactly one existing ChatBeacon entry in the public feed.' }
if ($old.Count -eq 1 -and ([version]$version) -le ([version]($old[0].AssemblyVersion))) {
    throw "Version $version is already published or older than the feed. Bump the project version first."
}
$tagExists = @(Run-Checked git @('ls-remote','--tags','origin',"refs/tags/$tag"))
if ($tagExists.Count -gt 0) { throw "Tag $tag already exists. Never overwrite a release; inspect the existing release and resume manually." }

Write-Host "ChatBeacon $tag - preparing a public beta" -ForegroundColor Cyan
Write-Host "Source: $base"
Write-Host 'Back up history and settings. Never enable two copies at once.'
if ($AllowUntestedBeta) {
    Write-Warning 'In-game testing skipped by explicit request. This beta will be marked untested.'
} else {
    if ((Read-Host 'Have you smoke-tested this source in game? Type YES to build') -cne 'YES') { exit 0 }
}
if (Test-Path -LiteralPath 'release-out') {
    $archive = 'release-out-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff')
    Rename-Item -LiteralPath 'release-out' -NewName $archive
    Write-Host "Previous package retained in $archive"
}
$testingFlag = if ($AllowUntestedBeta) { '-AllowUntestedBeta' } else { '-TestedInGame' }
Run-Checked powershell.exe @('-NoProfile','-ExecutionPolicy','RemoteSigned','-File',(Join-Path $PSScriptRoot 'PACKAGE-RELEASE.ps1'),'-Repository',$repo,$testingFlag) | Out-Host

$generated = @(Get-Content -LiteralPath 'release-out/pluginmaster.json' -Raw | ConvertFrom-Json)
if ($generated.Count -ne 1) { throw 'Expected one generated manifest entry.' }
$m = $generated[0]
$expectedZip = "$repoUrl/releases/download/$tag/ChatBeacon.zip"
$expectedIcon = "https://raw.githubusercontent.com/$repo/$tag/ChatTwo/images/icon.png"
if ($m.InternalName -ne 'ChatBeacon' -or $m.AssemblyVersion -ne $version -or $m.RepoUrl -ne $repoUrl -or
    $m.DownloadLinkInstall -ne $expectedZip -or $m.DownloadLinkUpdate -ne $expectedZip -or
    $m.DownloadLinkTesting -ne $expectedZip -or $m.IconUrl -ne $expectedIcon) { throw 'Manifest does not match release.' }

$zip = Join-Path $PSScriptRoot 'release-out/ChatBeacon.zip'
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archiveCheck = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $entries = @($archiveCheck.Entries | ForEach-Object { $_.FullName.Replace('\','/') })
    foreach ($required in @('ChatBeacon.dll','ChatBeacon.json','LICENCE','images/icon.png')) {
        if ($required -notin $entries) { throw "Missing package entry: $required" }
    }
    foreach ($native in @('libSkiaSharp.dll','e_sqlite3.dll')) {
        if (-not ($entries | Where-Object { ($_ -split '/')[-1] -eq $native })) {
            throw "Native dependency missing from package: $native"
        }
    }
    if ($entries | Where-Object { $_ -match '(?i)(^|/)(\.env|sixlabors\.lic)$|\.(db|sqlite|sqlite3|log)(-(wal|shm))?$' }) {
        throw 'Unexpected private/runtime file in package.'
    }
} finally { $archiveCheck.Dispose() }

Write-Host "Package SHA-256: $hash" -ForegroundColor Cyan
if ($AllowUntestedBeta) {
    if ($m.Changelog -notlike '*Untested in game:*') { throw 'Untested beta notice missing from release manifest.' }
    Write-Warning 'No in-game smoke test was performed. This release will update the public installation feed.'
    $confirmation = "PUBLISH $tag UNTESTED"
} else {
    Write-Host 'Smoke-test the exact packaged DLL at:'
    Write-Host (Join-Path $PSScriptRoot 'release-out/build/ChatBeacon.dll')
    Write-Host 'Disable other copies first. Verify history, fonts, PMs, sounds, emotes and reload.'
    $confirmation = "PUBLISH $tag"
}
Write-Host 'Confirm redistribution rights, required third-party notices and no private data.'
if ((Read-Host "Type $confirmation to upload publicly") -cne $confirmation) {
    Write-Host 'Cancelled. Package kept locally; no release or feed changes.'
    exit 0
}
if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $hash) { throw 'Local ZIP changed during testing.' }
$allowed = @('ChatTwo/ChatBeacon.yaml','ChatTwo/packages.lock.json')
$changed = @(Run-Checked git @('diff','--name-only','HEAD','--')) + @(Run-Checked git @('ls-files','--others','--exclude-standard'))
foreach ($path in $changed) { if ($path -notin $allowed) { throw "Unexpected source change: $path" } }
if (-not (Test-Path -LiteralPath 'ChatTwo/packages.lock.json')) { throw 'Missing lockfile.' }
if ((Run-Checked git @('rev-parse','HEAD') | Out-String).Trim() -ne $base) { throw 'Local source commit changed during testing.' }
Assert-RemoteMain $base
Commit-Selected "Prepare ChatBeacon $tag" $allowed
$source = (Run-Checked git @('rev-parse','HEAD') | Out-String).Trim()
Run-Checked git @('push','origin','main') | Out-Host
Assert-RemoteMain $source
Run-Checked git @('tag',$tag,$source) | Out-Host
Run-Checked git @('push','origin',"refs/tags/$tag") | Out-Host
$notes = Join-Path $PSScriptRoot 'release-out/release-notes.txt'
[IO.File]::WriteAllText($notes, ($m.Changelog + [Environment]::NewLine + [Environment]::NewLine + "SHA-256: $hash"), [Text.UTF8Encoding]::new($false))
$releaseTitle = if ($AllowUntestedBeta) { "ChatBeacon $version - Untested Public Beta" } else { "ChatBeacon $version - Public Beta" }
Run-Checked gh @('release','create',$tag,$zip,'--repo',$repo,'--verify-tag','--title',$releaseTitle,'--notes-file',$notes,'--prerelease') | Out-Host

$verify = Join-Path $PSScriptRoot 'release-out/verified-download.zip'
$verifyIcon = Join-Path $PSScriptRoot 'release-out/verified-icon.png'
Run-Checked curl.exe @('--fail','--location','--silent','--show-error','--retry','3','--max-time','300','--output',$verify,$expectedZip) | Out-Host
if ((Get-FileHash -LiteralPath $verify -Algorithm SHA256).Hash -ne $hash) { throw 'Uploaded ZIP checksum mismatch. Feed unchanged.' }
Run-Checked curl.exe @('--fail','--location','--silent','--show-error','--retry','3','--max-time','120','--output',$verifyIcon,$expectedIcon) | Out-Host
if ((Get-FileHash -LiteralPath $verifyIcon -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath 'ChatTwo/images/icon.png' -Algorithm SHA256).Hash) {
    throw 'Published icon checksum mismatch. Feed unchanged.'
}
Assert-RemoteMain $source
Copy-Item -LiteralPath 'release-out/pluginmaster.json' -Destination 'pluginmaster.json' -Force
Commit-Selected "Publish ChatBeacon $tag installation feed" @('pluginmaster.json')
Run-Checked git @('push','origin','main') | Out-Host
$feedCommit = (Run-Checked git @('rev-parse','HEAD') | Out-String).Trim()
Assert-RemoteMain $feedCommit
Write-Host "Published $tag. ZIP and icon verified; feed commit pushed." -ForegroundColor Green
Write-Host "Release: $repoUrl/releases/tag/$tag"
Write-Host "Feed: $feedUrl"
Write-Host 'Check for updates in Dalamud. Disable the dev copy before enabling the installed plugin.'

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$project = Join-Path $PSScriptRoot 'ChatTwo/ChatBeacon.csproj'
$properties = @('-p:NuGetAudit=true','-p:NuGetAuditMode=all','-p:NuGetAuditLevel=low','-p:WarningsAsErrors=NU1900%3BNU1901%3BNU1902%3BNU1903%3BNU1904%3BNU1905')
& dotnet restore $project --force-evaluate @properties
if ($LASTEXITCODE -ne 0) { throw 'Restore or strict vulnerability audit failed.' }
$assets = Get-Content (Join-Path $PSScriptRoot 'ChatTwo/obj/project.assets.json') -Raw | ConvertFrom-Json
$names = @($assets.libraries.PSObject.Properties.Name)
if ($names | Where-Object { $_ -match '^(SixLabors\.ImageSharp|SQLitePCLRaw\.lib\.e_sqlite3)/' }) {
    throw 'Legacy vulnerable dependency remains in the resolved graph.'
}
$names | Sort-Object | Write-Output
& dotnet list $project package --vulnerable --include-transitive --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Dependency listing failed.' }
Write-Host 'Strict restore passed and legacy packages were not resolved. Compile and smoke-test before merging.'

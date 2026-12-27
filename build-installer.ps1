param([string]$MakeNsis = "C:\Program Files (x86)\NSIS\makensis.exe", [string]$OutputPath = "")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT="1"
if (!(Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "Install the .NET 10 SDK to build from source." }
if (!(Test-Path $MakeNsis)) {
  $resolved=Get-Command makensis -ErrorAction SilentlyContinue
  if (!$resolved) { throw "Install NSIS 3.x or specify -MakeNsis path." }
  $MakeNsis=$resolved.Source
}
$build=Join-Path $PSScriptRoot ("build-setup-"+[Guid]::NewGuid().ToString("N"))
$payload=Join-Path $build "payload"
New-Item $payload -ItemType Directory -Force | Out-Null
dotnet publish native/DriveVault.csproj -c Release -r win-x64 --self-contained true -o $payload
if ($LASTEXITCODE -ne 0) {throw "WinForms publish failed"}
dotnet publish engine/DriveVault.Engine.csproj -c Release -r win-x64 --self-contained true -o (Join-Path $payload "engine")
if ($LASTEXITCODE -ne 0) {throw "Backup engine publish failed"}
Get-ChildItem $payload -Recurse -File -Filter '*.pdb' | Remove-Item
Copy-Item README-installer.txt (Join-Path $payload "README.txt")
$include=Join-Path $build "uninstall-files.nsh"
$commands=@()
foreach ($file in Get-ChildItem $payload -Recurse -File) {
  $relative=$file.FullName.Substring($payload.Length+1)
  $commands+=('Delete "$INSTDIR\'+$relative+'"')
}
foreach ($dir in Get-ChildItem $payload -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending) {
  $relative=$dir.FullName.Substring($payload.Length+1)
  $commands+=('RMDir "$INSTDIR\'+$relative+'"')
}
[IO.File]::WriteAllLines($include, [string[]]$commands, [Text.UTF8Encoding]::new($false))
$setup=if($OutputPath){[IO.Path]::GetFullPath($OutputPath)}else{Join-Path $build "DriveVault-v3-Native-Setup-x64.exe"}
New-Item -ItemType Directory -Path (Split-Path -Parent $setup) -Force | Out-Null
& $MakeNsis "/DPAYLOAD=$payload" "/DUNINSTALL_FILES=$include" "/DOUTPUT=$setup" (Join-Path $PSScriptRoot 'installer/DriveVault.nsi')
if ($LASTEXITCODE -ne 0) {throw "NSIS installer build failed"}
Write-Host "Installer: $setup"

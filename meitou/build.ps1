param(
    [Parameter(Mandatory)][string]$MeitouDir,
    [string]$GameDir,
    [string]$Dotnet
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'build/Meitou'
$MeitouDir = (Resolve-Path -LiteralPath $MeitouDir).Path
if (!$Dotnet) {
    $Dotnet = Join-Path $root 'toolchain/dotnet11/dotnet.exe'
    if (!(Test-Path -LiteralPath $Dotnet)) { $Dotnet = 'dotnet' }
}
foreach ($file in 'MeitouClient','Meitou.Core','Meitou.Data','Meitou.Simulation','0Harmony') {
    if (!(Test-Path -LiteralPath "$MeitouDir/$file.dll")) { throw "Missing $file.dll" }
}
& $Dotnet build "$PSScriptRoot/Checks" -c Release "-p:MeitouDir=$MeitouDir" --verbosity minimal
if ($LASTEXITCODE) { throw 'Build failed' }
$name = 'SkyFortressLab'
$bin = "$out/artifacts/bin"
$stage = "$out/packages/$([Guid]::NewGuid().ToString('N'))/$name"
$debugName = 'BuildSandbox'
$debugStage = Join-Path (Split-Path $stage -Parent) $debugName
New-Item -ItemType Directory -Path $debugStage -Force | Out-Null
Copy-Item -LiteralPath "$bin/$debugName/release/$debugName.dll","$PSScriptRoot/$debugName/meitou.json","$PSScriptRoot/$debugName/README.md","$root/LICENSE" -Destination $debugStage
& $Dotnet "$bin/Checks/release/Checks.dll" $MeitouDir $debugStage --sandbox "$GameDir" --prepare
if ($LASTEXITCODE) { throw 'Independent sandbox checks failed' }
Compress-Archive -LiteralPath $debugStage -DestinationPath "$out/$debugName.zip" -Force
$assets = "$stage/buildings/SkyFortress"
New-Item -ItemType Directory -Path $assets -Force | Out-Null
Copy-Item -LiteralPath "$bin/$name/release/$name.dll","$PSScriptRoot/$name/meitou.json","$root/LICENSE" -Destination $stage
Copy-Item -LiteralPath "$PSScriptRoot/README.md" -Destination $stage
Copy-Item -LiteralPath "$PSScriptRoot/$name/Instruments" -Destination $stage -Recurse
& python -B "$root/build/sky_ball_turret.py" $assets
if ($LASTEXITCODE) { throw 'Ball turret mesh generation failed' }
$source = "$root/mod/FloatingBaseMovementLab"
& $Dotnet "$bin/Checks/release/Checks.dll" $MeitouDir $stage $GameDir --prepare $source
if ($LASTEXITCODE) { throw 'Offline checks failed' }
Compress-Archive -LiteralPath $stage -DestinationPath "$out/$name.zip" -Force
Write-Output "Verified package $stage"

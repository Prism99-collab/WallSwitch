param([switch]$Msix,[string[]]$Targets=@('win-x64','win-arm64','win-x86'),[string]$OutputDirectory='release')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$null=New-Item -ItemType Directory -Force -Path $OutputDirectory
foreach ($rid in $Targets) {
    if($rid -notin 'win-x64','win-x86','win-arm64'){throw "Unsupported runtime"}
    $out = "bin/staged/$rid"
    dotnet publish WallSwitch.csproj -c Release -r $rid --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false -p:DebugType=None -o $out
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $rid" }
    $entries= @("WallSwitch.exe","README.md","LICENSE.txt","Notices","Assets","Northern Drift.mp4") | ForEach-Object {Join-Path $out $_}
    Compress-Archive -LiteralPath $entries -DestinationPath (Join-Path $OutputDirectory "WallSwitch-$rid.zip") -CompressionLevel Optimal -Force
    if($Msix){& "$PSScriptRoot/Package.ps1" -Architectures $rid.Substring(4)}
}
Get-ChildItem -LiteralPath $OutputDirectory -Filter 'WallSwitch-win-*.zip' | Get-FileHash | ForEach-Object {"$($_.Hash)  $(Split-Path $_.Path -Leaf)"} | Set-Content (Join-Path $OutputDirectory SHA256SUMS.txt) -Encoding Ascii

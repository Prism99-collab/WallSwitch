param([string[]]$Architectures=@('x64','arm64','x86'),[string]$TestVersion)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$wix='bin/wix/wix.exe'
if(!(Test-Path $wix)){
    dotnet tool install wix --version 5.0.2 --tool-path bin/wix
    if($LASTEXITCODE){throw "WiX installation failed"}
}
foreach($ext in 'WixToolset.UI.wixext','WixToolset.Util.wixext'){
    if(!(Test-Path ".wix/extensions/$ext/5.0.2")){
        & $wix extension add "$ext/5.0.2"
        if($LASTEXITCODE){throw "Could not load $ext"}
    }
}
$text=(Get-Content LICENSE.txt -Raw).Trim().Replace('\','\\').Replace('{','\{').Replace('}','\}')
$rtf='{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs19 '+($text -replace '\r?\n','\par ')+'}'
Set-Content bin/license.rtf $rtf -Encoding Ascii
foreach($arch in $Architectures){
    if($arch -notin 'x64','x86','arm64'){throw "Invalid target"}
    $stage="bin/staged/win-$arch"
    $version=([version](Get-Item "$stage/WallSwitch.exe").VersionInfo.FileVersion).ToString(3)
    $output="release/WallSwitch-Setup-$arch.msi"
    if($TestVersion){$version=$TestVersion;$output="bin/UpgradeFixture-$arch.msi"}
    $suffix=@{x64="64";arm64="A6";x86="86"}[$arch]
    & $wix build Installer.wxs -arch $arch -d "Suffix=$suffix" -d "Stage=$stage" -d "Version=$version" -ext WixToolset.UI.wixext -ext WixToolset.Util.wixext -pdbtype none -o $output
    if($LASTEXITCODE){throw "MSI build failed for $arch"}
}
Get-ChildItem release/WallSwitch-win-*.zip,release/WallSwitch-Setup-*.msi |Sort-Object Name|Get-FileHash|ForEach-Object {"$($_.Hash)  $(Split-Path $_.Path -Leaf)"}|Set-Content release/SHA256SUMS.txt -Encoding Ascii

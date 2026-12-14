param([string[]]$Architectures=@('x64','arm64','x86'),[string]$TestVersion,[string]$OutputDirectory='release',[switch]$SignUpdates)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$null=New-Item -ItemType Directory -Path $OutputDirectory -Force

# WiX Minimal owns WelcomeEulaDlg. Extend its control table before hashing or
# signing to retain the stock license, costing, maintenance and launch actions.
function Add-WallSwitchShortcutOption([string]$Package) {
    $installer=New-Object -ComObject WindowsInstaller.Installer
    $db=$installer.OpenDatabase((Resolve-Path -LiteralPath $Package).Path,1)
    function Invoke-InstallerQuery([string]$Sql,[switch]$ReadRow) {
        $view=$db.OpenView($Sql)
        try {
            $null=$view.Execute()
            if($ReadRow){
                $row=$view.Fetch()
                if(!$row){throw "Missing installer row for $Sql"}
                try { return (1..$row.FieldCount() | ForEach-Object {$row.StringData($_)}) -join ',' }
                finally { $null=[Runtime.InteropServices.Marshal]::FinalReleaseComObject($row) }
            }
        } finally {
            $null=$view.Close()
            $null=[Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
        }
    }
    try {
        $license=Invoke-InstallerQuery "SELECT X,Y,Width,Height,Control_Next FROM Control WHERE Dialog_='WelcomeEulaDlg' AND Control='LicenseAcceptedCheckBox'" -ReadRow
        if($license -ne '130,207,226,18,Print'){
            throw 'WelcomeEulaDlg layout changed. Check the desktop shortcut position and tab order.'
        }
        Invoke-InstallerQuery "UPDATE Control SET Height=150 WHERE Dialog_='WelcomeEulaDlg' AND Control='LicenseText'"
        Invoke-InstallerQuery "UPDATE Control SET Y=190,Control_Next='DesktopShortcutChoice' WHERE Dialog_='WelcomeEulaDlg' AND Control='LicenseAcceptedCheckBox'"
        Invoke-InstallerQuery "INSERT INTO CheckBox (Property,Value) VALUES ('CREATE_DESKTOP_SHORTCUT','1')"
        Invoke-InstallerQuery "INSERT INTO Control (Dialog_,Control,Type,X,Y,Width,Height,Attributes,Property,Text,Control_Next) VALUES ('WelcomeEulaDlg','DesktopShortcutChoice','CheckBox',130,209,226,18,3,'CREATE_DESKTOP_SHORTCUT','Create a desktop shortcut','Print')"
        $null=$db.Commit()
    } finally {
        $null=[Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
        $null=[Runtime.InteropServices.Marshal]::FinalReleaseComObject($installer)
    }
}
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
    $output=Join-Path $OutputDirectory "WallSwitch-Setup-$arch.msi"
    if($TestVersion){$version=$TestVersion;$output="bin/UpgradeFixture-$arch.msi"}
    $suffix=@{x64="64";arm64="A6";x86="86"}[$arch]
    & $wix build Installer.wxs -arch $arch -d "Suffix=$suffix" -d "Stage=$stage" -d "Version=$version" -ext WixToolset.UI.wixext -ext WixToolset.Util.wixext -pdbtype none -o $output
    if($LASTEXITCODE){throw "MSI build failed for $arch"}
    Add-WallSwitchShortcutOption $output
}
if($TestVersion){return}
Get-ChildItem -LiteralPath $OutputDirectory -File |Where-Object { $_.Name -like "WallSwitch-win-*.zip" -or $_.Name -like "WallSwitch-Setup-*.msi" }|Sort-Object Name|Get-FileHash|ForEach-Object {"$($_.Hash)  $(Split-Path $_.Path -Leaf)"}|Set-Content (Join-Path $OutputDirectory SHA256SUMS.txt) -Encoding Ascii
if ($SignUpdates) {
    if (($Architectures | Sort-Object) -join ',' -ne 'arm64,x64,x86') { throw 'Sign a complete release only.' }
    & "$PSScriptRoot/SignUpdates.ps1" -Directory $OutputDirectory
}

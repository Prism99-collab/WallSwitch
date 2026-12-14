# This check temporarily installs, upgrades and removes WallSwitch in the current account.
param([string]$PreviousMsi='bin/UpgradeFixture-x64.msi',[string]$PreviousVersion='0.9.9',
      [string]$ReleaseMsi='release/WallSwitch-Setup-x64.msi')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$target=Join-Path $env:LOCALAPPDATA 'Programs\WallSwitch'
$link=Join-Path ([Environment]::GetFolderPath('Programs')) 'WallSwitch.lnk'
$desktop=Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'WallSwitch.lnk'
$marker='HKCU:\Software\Prism99-collab\WallSwitch'
$config=Join-Path $env:LOCALAPPDATA 'WallSwitch\library.json'
function Get-InstalledWallSwitch {
    Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall','HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall' |
        Get-ItemProperty | Where-Object DisplayName -eq 'WallSwitch'
}
if((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $link) -or (Test-Path -LiteralPath $desktop) -or (Get-InstalledWallSwitch)){throw 'Use a test account without a prior MSI installation or shortcut.'}
$staged=(Resolve-Path 'bin/staged/win-x64/WallSwitch.exe').Path
$fixture=(Resolve-Path -LiteralPath $PreviousMsi).Path
$release=(Resolve-Path -LiteralPath $ReleaseMsi).Path
$version=([version](Get-Item $staged).VersionInfo.FileVersion).ToString(3)
function Invoke-WallSwitchSetup($action,$package,$step,$properties=''){
    $log=Join-Path $PWD "bin\$step.log"
    $process=Start-Process -FilePath "$env:windir\System32\msiexec.exe" -ArgumentList "$action ""$package"" $properties /qn /norestart /L*v ""$log""" -WindowStyle Hidden -Wait -PassThru
    if($process.ExitCode -ne 0){throw "$step returned $($process.ExitCode). See $log"}
    Write-Output "$step OK"
}
$path=Join-Path $target 'WallSwitch.exe'
function Test-WallSwitchLinks([bool]$ExpectedDesktop){
    if((Test-Path -LiteralPath $desktop) -ne $ExpectedDesktop){throw 'Unexpected desktop shortcut state'}
    $shell=New-Object -ComObject WScript.Shell
    $start=$shell.CreateShortcut($link)
    if(!(Test-Path -LiteralPath $link) -or $start.TargetPath -ne $path){throw 'Wrong Start menu shortcut target'}
    if($ExpectedDesktop){
        $shortcut=$shell.CreateShortcut($desktop)
        if($shortcut.TargetPath -ne $path -or $shortcut.WorkingDirectory.TrimEnd('\') -ne $target){throw 'Wrong desktop shortcut target or working directory'}
        $icon=($shortcut.IconLocation -split ',')[0]
        if(!$icon -or !(Test-Path -LiteralPath $icon) -or $shortcut.IconLocation -ne $start.IconLocation){throw 'Missing or incorrect desktop icon'}
    }
    Write-Output "Start menu OK, desktop shortcut requested = $ExpectedDesktop"
}
function Test-WallSwitchUninstall {
    if((Test-Path -LiteralPath $path) -or (Test-Path -LiteralPath $link) -or (Test-Path -LiteralPath $desktop) -or (Get-InstalledWallSwitch)){throw 'Incomplete uninstall'}
    if(Get-ItemPropertyValue -LiteralPath $marker -Name DesktopShortcut -ErrorAction SilentlyContinue){throw 'Desktop shortcut marker left behind'}
    if($prior -and $prior -ne (Get-FileHash -LiteralPath $config).Hash){throw 'Library changed during test'}
    Write-Output 'Uninstall cleanup and library preservation OK'
}
$prior=if(Test-Path -LiteralPath $config){(Get-FileHash -LiteralPath $config).Hash}
Invoke-WallSwitchSetup '/i' $fixture 'install-fixture'
if((Get-InstalledWallSwitch).DisplayVersion -ne $PreviousVersion){throw 'Fixture registration missing'}
Invoke-WallSwitchSetup '/i' $release 'upgrade'
$installed=@(Get-InstalledWallSwitch)
if($installed.Count -ne 1 -or $installed[0].DisplayVersion -ne $version){throw 'Invalid upgrade registration'}
Test-WallSwitchLinks $false
foreach($file in Get-ChildItem -File -Recurse 'bin/staged/win-x64'){
    $relative=[IO.Path]::GetRelativePath((Split-Path $staged),$file.FullName)
    if((Get-FileHash -LiteralPath (Join-Path $target $relative)).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash){throw "Mismatched $relative"}
}
Write-Output 'Payload, registration and Start menu shortcut OK'
& "$PSScriptRoot/Verify.ps1" -Executable $path
Invoke-WallSwitchSetup '/x' $release 'uninstall'
Test-WallSwitchUninstall
Invoke-WallSwitchSetup '/i' $release 'install-desktop' 'CREATE_DESKTOP_SHORTCUT=1'
try { Test-WallSwitchLinks $true }
finally { Invoke-WallSwitchSetup '/x' $release 'uninstall-desktop' }
Test-WallSwitchUninstall

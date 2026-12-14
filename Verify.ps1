param([string]$Executable='bin/check/WallSwitch.exe',[switch]$TwoDisplays)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
function Invoke-WallSwitchCheck([string]$Flag,[string]$File){
    Set-Content -LiteralPath $File 'pending'
    $proc=Start-Process -FilePath $Executable -ArgumentList $Flag -PassThru -WindowStyle Hidden
    if(!$proc.WaitForExit(240000)){throw "Timed out on $Flag"}
    $log=Get-Content -LiteralPath $File -Raw
    Write-Host $log
    if($proc.ExitCode -ne 0 -or $log -notmatch 'PASS' -or $log -match 'Exception|pending'){throw "$Flag failed"}
}
Invoke-WallSwitchCheck '--startup-check' 'Tools/startup-test.txt'
Invoke-WallSwitchCheck '--update-checks' 'Tools/update-test.txt'
Invoke-WallSwitchCheck '--test' 'Tools/test.txt'
Invoke-WallSwitchCheck '--stability-check' 'Tools/stability.txt'
if($TwoDisplays){
    Invoke-WallSwitchCheck '--display-check' 'Tools/display-test.txt'
    if((Get-Content 'Tools/display-test.txt' -Raw) -notmatch 'PASS failure retention'){throw "Incomplete display checks"}
    Invoke-WallSwitchCheck '--stress' 'Tools/stress.txt'
    if((Get-Content 'Tools/stress.txt' -Raw) -notmatch 'PASS 100 transitions'){throw "Incomplete stress run"}
}

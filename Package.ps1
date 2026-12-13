param(
    [string]$Source = "bin/staged",
    [string]$Publisher = "CN=WallSwitch",
    [string]$CertificateThumbprint,
    [string]$Feed,
    [string]$TimestampUrl,
    [string[]]$Architectures = @('x64','arm64','x86')
)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" | Sort-Object FullName -Descending | Select-Object -First 1
if(!$kit){throw "Install the Windows SDK packaging tools."}
if($Feed -and (!$CertificateThumbprint -or $Feed -notmatch '^https://[\w./-]+$')){throw "Update feeds require a signing certificate and HTTPS base URL."}
if($CertificateThumbprint) {
    $cert=Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
    if($cert.Subject -ne $Publisher -or !$cert.HasPrivateKey -or $cert.NotAfter -lt (Get-Date)){throw "Publisher and valid local signing certificate must match."}
}
$escaped=[Security.SecurityElement]::Escape($Publisher)
$null=New-Item -ItemType Directory -Path 'release' -Force
Add-Type -AssemblyName System.Drawing
foreach($arch in $Architectures){
    if($arch -notin 'x86','x64','arm64'){throw "Unsupported architecture"}
    $base=(Resolve-Path "$Source/win-$arch").Path
    $version=(Get-Item "$base/WallSwitch.exe").VersionInfo.FileVersion
    $folder="bin/msix/$arch-"+[guid]::NewGuid().ToString('N')
    $null=New-Item -ItemType Directory -Path "$folder/Brand" -Force
    foreach($entry in 'WallSwitch.exe','README.md','LICENSE.txt','Notices','Northern Drift.mp4','Assets'){
        Copy-Item -LiteralPath "$base/$entry" -Destination $folder -Recurse
    }
    foreach($size in 44,50,150){
        $icon=[Drawing.Icon]::new((Resolve-Path Assets/app.ico).Path,256,256)
        $bitmap=$icon.ToBitmap()
        $tile=[Drawing.Bitmap]::new($bitmap,$size,$size)
        $tile.Save((Join-Path $PWD "$folder/Brand/Logo$size.png"),[Drawing.Imaging.ImageFormat]::Png)
        $tile.Dispose();$bitmap.Dispose();$icon.Dispose()
    }
    @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap rescap">
<Identity Name="WallSwitch.Desktop" Publisher="$escaped" Version="$version" ProcessorArchitecture="$arch"/>
<Properties><DisplayName>WallSwitch</DisplayName><PublisherDisplayName>WallSwitch</PublisherDisplayName><Logo>Brand\Logo50.png</Logo></Properties>
<Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0"/></Dependencies>
<Resources><Resource Language="en-us"/></Resources>
<Applications><Application Id="WallSwitch" Executable="WallSwitch.exe" EntryPoint="Windows.FullTrustApplication">
<uap:VisualElements DisplayName="WallSwitch" Description="Personalize each display" BackgroundColor="#161720" Square44x44Logo="Brand\Logo44.png" Square150x150Logo="Brand\Logo150.png"/>
</Application></Applications>
<Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
</Package>
"@ |Set-Content "$folder/AppxManifest.xml" -Encoding utf8
    $suffix=if($CertificateThumbprint){""}else{".unsigned"}
    $name="WallSwitch-$version-$arch$suffix.msix"
    & $kit.FullName pack /o /d $folder /p "release/$name" /h SHA256 |Select-Object -Last 5
    if($LASTEXITCODE){throw "MakeAppx failed on $arch"}
    if($CertificateThumbprint){
        $tool=Join-Path $kit.DirectoryName 'signtool.exe'
        $options=@('sign','/sha1',$CertificateThumbprint,'/fd','SHA256')
        if($TimestampUrl){$options+=@('/tr',$TimestampUrl,'/td','SHA256')}
        & $tool @options "release/$name"
        if($LASTEXITCODE){throw 'Signing failed'}
        & $tool verify /pa "release/$name"
        if($LASTEXITCODE){throw 'Signature verification failed'}
    }
    if($Feed){
        $url=$Feed.TrimEnd('/')
        @"
<AppInstaller xmlns="http://schemas.microsoft.com/appx/appinstaller/2018" Version="$version" Uri="$url/WallSwitch-$arch.appinstaller">
<MainPackage Name="WallSwitch.Desktop" Publisher="$escaped" Version="$version" ProcessorArchitecture="$arch" Uri="$url/$name" />
<UpdateSettings><OnLaunch HoursBetweenUpdateChecks="12" ShowPrompt="true"/><ForceUpdateFromAnyVersion>true</ForceUpdateFromAnyVersion></UpdateSettings>
</AppInstaller>
"@ |Set-Content "release/WallSwitch-$arch.appinstaller" -Encoding utf8
    }
}

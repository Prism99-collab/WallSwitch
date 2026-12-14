# Sign only a complete set of release packages. Never generate a new key on a build host.
param([string]$Directory='release')
$ErrorActionPreference='Stop'
$version=([xml](Get-Content "$PSScriptRoot/WallSwitch.csproj" -Raw)).Project.PropertyGroup.Version
$files=[ordered]@{}
$installer=New-Object -ComObject WindowsInstaller.Installer
foreach ($arch in 'x64','arm64','x86') {
    $msi=Get-Item -LiteralPath (Join-Path $Directory "WallSwitch-Setup-$arch.msi")
    $zip=Get-Item -LiteralPath (Join-Path $Directory "WallSwitch-win-$arch.zip")
    $exe=Get-Item -LiteralPath "$PSScriptRoot/bin/staged/win-$arch/WallSwitch.exe"
    if ($exe.VersionInfo.FileVersion -ne "$version.0") {throw "Incorrect build for $arch"}
    $db=$installer.OpenDatabase($msi.FullName,0)
    $query=$db.OpenView("SELECT Value FROM Property WHERE Property='ProductVersion'")
    try {
        $null=$query.Execute()
        if ($query.Fetch().StringData(1) -ne $version) {throw "Incorrect installer version for $arch"}
    } finally {
        $null=$query.Close()
        $null=[Runtime.InteropServices.Marshal]::FinalReleaseComObject($query)
        $null=[Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
    }
    $archive=[IO.Compression.ZipFile]::OpenRead($zip.FullName)
    try {
        $stream=$archive.GetEntry('WallSwitch.exe').Open()
        try {
            if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash $exe.FullName).Hash) {throw "Incorrect ZIP payload for $arch"}
        } finally { $stream.Dispose() }
    } finally { $archive.Dispose() }
    foreach ($item in $msi,$zip) {
        $files[$item.Name]=@{ size=$item.Length; sha256=(Get-FileHash -LiteralPath $item.FullName).Hash }
    }
}
$key=[Security.Cryptography.CngKey]::Open('WallSwitch.UpdateSigning.v1')
$signer=[Security.Cryptography.ECDsaCng]::new($key)
try {
    $public=[Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
    if ($public -cne (Get-Content "$PSScriptRoot/UpdateKey.txt" -Raw).Trim()) { throw 'Signing key does not match the pinned public key.' }
    $payload=[Text.Encoding]::UTF8.GetBytes((@{version=$version;files=$files} | ConvertTo-Json -Depth 5 -Compress))
    $sig=$signer.SignData($payload,[Security.Cryptography.HashAlgorithmName]::SHA256)
    @{payload=[Convert]::ToBase64String($payload);signature=[Convert]::ToBase64String($sig)} |
        ConvertTo-Json -Compress | Set-Content -LiteralPath (Join-Path $Directory 'WallSwitch-update.json') -Encoding ascii
    "Signed WallSwitch $version update manifest for $($files.Count) packages"
} finally { $signer.Dispose();$key.Dispose() }

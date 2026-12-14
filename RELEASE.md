# WallSwitch release process

## Build and test

Use Windows with the .NET 10 SDK, Windows SDK packaging tools, FFmpeg and FFprobe. Stay in a signed-in interactive desktop session for UI tests.

1. Run `dotnet build -o bin/check` followed by `./Verify.ps1`. The startup check verifies that the native window stays hidden until requested, then checks Glass, the rotation timer and delayed desktop recovery using an off-screen host.
2. On a machine with two displays run `./Verify.ps1 -TwoDisplays`. This briefly places test content behind the desktop icons. The persistent Windows wallpaper, library and preferences are isolated from these tests.
3. Save the preceding release's x64 MSI before running `./build.ps1` and `./Installer.ps1`. These produce portable ZIPs, per-user MSI installers and SHA256SUMS.txt using WiX 5.0.2 installed under bin. On a test account without an existing MSI installation or WallSwitch shortcuts, run `./TestInstaller.ps1 -PreviousMsi bin/release-archive/v1.0.1/WallSwitch-Setup-x64.msi -PreviousVersion 1.0.1` with the appropriate path and version. The script installs, upgrades, tests and removes the app.
4. Run `./Verify.ps1 -Executable bin/staged/win-x64/WallSwitch.exe -TwoDisplays`. Inspect Tools/stress.txt for dispatch intervals, process working set and handles. A completed stress run alone does not certify smooth playback.
5. Run the same verification on native ARM64 and x86 hardware. Check real monitor hot-plugging, a sleeping display, high-DPI changes, standby, Explorer restart, full-screen games, desktop icon interaction and battery transitions.
6. Verify an in-place upgrade using a backup. Confirm matching files, favorite states, playlists, profile rules, colors and monitor assignments. Keep the preceding release and JSON backup available until rollback is verified.

## Desktop shortcut

The per-user installer always creates the Start menu entry. **Create a desktop shortcut** starts unchecked. For silent installs, pass `CREATE_DESKTOP_SHORTCUT=1` to opt in. Uninstall removes the shortcuts created by the installer.

To test without replacing existing release packages, run `./Installer.ps1 -OutputDirectory bin/shortcut-preview` with staged builds. Use `-ReleaseMsi bin/shortcut-preview/WallSwitch-Setup-x64.msi` with the upgrade test above. The test checks the default upgrade, an opted-in install, both uninstall paths and library preservation. Also run the interactive installer with each choice and verify the license gate and the separate **Open WallSwitch** option on the finish screen.

## Distribution

Use PowerShell 7 on the release account. Increment the three-part project version and matching four-part manifest version. Run `./build.ps1 -OutputDirectory bin/candidate` followed by `./Installer.ps1 -OutputDirectory bin/candidate -SignUpdates`. Signing requires all six packages and the original Windows user CNG key `WallSwitch.UpdateSigning.v1`. Keep an encrypted offline backup of the key separate from the repository. The app trusts the public key in UpdateKey.txt. A different key requires a planned trust migration. The update signature is separate from Windows Authenticode.

Upload all three MSI files, all three ZIP files, SHA256SUMS.txt and **WallSwitch-update.json** to a draft GitHub release tagged `vMAJOR.MINOR.PATCH`. Rebuild the signed metadata if any package changes. Check the uploaded digests against the local files before publishing. Use a short plain-text first paragraph for the in-app release summary. Keep the asset names stable and mark the stable release as latest. Confirm that the website shows the new version and the download links resolve to the right tag. Check the offer from a previous updater-enabled build, including installation, relaunch, shortcut preference and library preservation. Older 1.0.x builds require a manual upgrade.

The V1 release distributes MSI and ZIP packages. The MSIX and App Installer workflow below is optional.

- Use the published ZIP for portable testing. Keep binaries and personal data out of the Git tree.
- For packaged distribution, set the final application identity, publisher and a monotonically increasing four-part file version. Use an existing trusted Windows code-signing certificate from the current user's certificate store. Keep key material outside this repository.
- Run `./Package.ps1 -Publisher $publisher -CertificateThumbprint $thumbprint -TimestampUrl $timestamp -Feed $httpsBase` after the portable builds. The script signs the MSIX files and writes an architecture-specific App Installer feed descriptor. Signing the MSIX container does not sign the standalone portable executable.
- Host each signed package beside its descriptor at the configured HTTPS URL. Retain previous signed packages. The descriptor supports checking for updates on launch and offering a previous version through a revised feed. This is a publisher-operated rollback. Verify the update and rollback flows on clean Windows installations before distribution. Uninstall a packaged installation in Windows Settings → Apps. Portable builds have no registration to remove.
- Validate the publisher name, timestamp, package integrity and update origin before shipping. See [Microsoft package signing](https://learn.microsoft.com/en-us/windows/msix/package/sign-app-package-using-signtool) and [App Installer update settings](https://learn.microsoft.com/en-us/windows/msix/app-installer/update-settings).

## Release checks still requiring external setup

- A trusted certificate, the publisher identity, a hosted HTTPS feed, and an actual install, update and rollback test.
- Keep LICENSE.txt, Assets/OFL.txt and Notices with every release. The app calls a separate FFmpeg installation. Review the [Open-Meteo usage terms](https://open-meteo.com/en/terms) before commercial distribution.
- French and Arabic cover primary library navigation and actions. Complete secondary screen localization, Arabic layout and screen reader testing before advertising full translations.
- Physical device verification for each target architecture and a sustained performance test with large 4K collections.

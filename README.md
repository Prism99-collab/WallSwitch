# WallSwitch

I wanted a still photo on one monitor and a playlist of live wallpapers on the other. I also wanted to change my mind without setting up both screens again. That's why I built WallSwitch.

**[Download WallSwitch for Windows](https://github.com/Prism99-collab/WallSwitch/releases/latest/download/WallSwitch-Setup-x64.msi)** · [All downloads](https://github.com/Prism99-collab/WallSwitch/releases/latest) · [Website](https://wallswitchapp.github.io/) · [Report a problem](https://github.com/Prism99-collab/WallSwitch/issues)

![WallSwitch showing Ember Ridge, the wallpaper collection and the shuffle countdown](docs/images/library.png)

## Try it in a minute

1. Download the installer and open it. Most Intel and AMD PCs use **x64**. For a Windows on Arm PC, choose [ARM64](https://github.com/Prism99-collab/WallSwitch/releases/latest/download/WallSwitch-Setup-arm64.msi). There's also a [32-bit build](https://github.com/Prism99-collab/WallSwitch/releases/latest/download/WallSwitch-Setup-x86.msi). Select **Create a desktop shortcut** if you'd like one.
2. Open **WallSwitch** from Start. Pick one of the four included landscapes, or drop in your own photos and videos.
3. Choose a display at the top and click **Set**. You can also drag a card straight onto a display button.

**Already using WallSwitch?** From version 1.1.0, open **Settings → System → Check for updates** or click **Update available** in the title bar. Choose **Install & restart** when you're ready. WallSwitch checks the signed release information and the download before closing. It keeps your library, display settings and installation type. Portable users need write access to the app folder.

Version 1.0.x needs one last manual upgrade. Exit WallSwitch from the tray, then run the latest installer or extract the new portable ZIP into your existing app folder. Leave your Data folder and portable.flag in place if you use them.

Windows 10 build 19041 or later and Windows 11 are supported targets. The installer includes the .NET runtime and installs for your Windows account. The installer has no Windows code-signing certificate, so Windows may show an unknown-publisher warning. Download from this repository and check the [SHA-256 hashes](https://github.com/Prism99-collab/WallSwitch/releases/latest/download/SHA256SUMS.txt) if you're unsure.

**Prefer a ZIP?** Extract the whole folder and open WallSwitch.exe. Leave the Assets folder in place. For a quick video test, drop the included Northern Drift.mp4 into the library.

Closing the window keeps WallSwitch running in the system tray, even with a single photo. Double-click its tray icon to reopen it. To quit, right-click the icon and choose **Exit WallSwitch**.

## Give each screen its own playlist

Ctrl-click a few wallpapers, choose **Use selection** and drag them into order. Shuffle goes through the collection before starting over. Each display can have its own timer, framing and countdown. You can also stretch one panorama across your desk or keep all screens in sync.

Right-click a wallpaper and choose **Play next** to give it the next turn on the selected display. Synced screens share one choice. You can pick something outside the playlist, change your mind with the × beside the thumbnail, or press Next to play it now.

![Two monitors with different wallpapers and rotation settings](docs/images/displays.png)

## Adjust the wallpaper without touching the original

Open **Studio** to crop, mirror, soften the background or adjust the colors. For video, you can trim a loop and change its speed. WallSwitch saves the edits separately. Keep your original files in place.

![Wallpaper Studio with a live preview of color adjustments to Jade Valley](docs/images/studio.png)

Photos and standard Windows-compatible MP4 files work out of the box. Studio, custom frame rates, fragmented MP4 and additional formats such as WebM, MKV, GIF, HEVC and AV1 use [FFmpeg and FFprobe](https://ffmpeg.org/download.html). Install both on your PATH and restart WallSwitch. The first conversion can take a while. WallSwitch caches the result locally.

## A few things worth trying

- **Running low on RAM?** Set a single photo on all displays, then exit WallSwitch from the tray. Windows keeps the photo and WallSwitch uses no background memory. Live playback, rotation, widgets and separate monitor assignments need the app running.
- **Playing a game?** Settings → Performance lets you pause playback for full-screen apps or when windows cover the desktop. Synchronized displays share a video decoder.
- **Switching between work and home?** Save a profile in Workspace and trigger it by time, weekday, foreground app or monitor setup.
- **Changed your mind?** Press Ctrl+Z to undo the last wallpaper assignment. Ctrl+O imports files, Ctrl+F searches and Ctrl+wheel resizes thumbnails.
- **Moving to another PC?** Export a backup in Settings → System. It includes your settings and file links. Copy the media separately.

## Your files and privacy

WallSwitch asks GitHub for the latest stable version at startup and daily while running. Failed checks retry after an hour. GitHub receives your IP address and WallSwitch version. No wallpaper or library data is sent. Turn off **Check automatically** in Settings → System to check only when you choose.

Your library stays on your PC. WallSwitch stores settings, cached renders and optional diagnostic logs in %LOCALAPPDATA%\WallSwitch. Online weather and daylight are off by default. If enabled, coordinates rounded to three decimal places go to [Open-Meteo](https://open-meteo.com/en/docs) every 30 minutes. Foreground app rules match process names locally.

To uninstall, exit WallSwitch and remove it in Windows Settings → Apps. Your library and original media stay in place.

## License

WallSwitch is free to install and use. The source is public for inspection. Reusing the code in another project, modifying or redistributing it requires written permission, subject to GitHub's terms and applicable law. Read the [license](LICENSE.txt) for details.

Manrope is distributed under the [SIL Open Font License](Assets/OFL.txt). Microsoft components have [separate notices](Notices).

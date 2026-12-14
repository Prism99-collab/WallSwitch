using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using static WallSwitch.Library;
namespace WallSwitch;

public partial class MainWindow
{
    void EndLive(bool reuse = false)
    {
        Retire(stillCover, reuse); stillCover = null;
        lib.ResumeLive = false;
        Retire(live, reuse); live = null;
        if (!reuse && pins.Count == 0) TakeSpare()?.Close();
    }
    void StopLive(object s, RoutedEventArgs e)
    {
        if (busy || restoring || syncing) return;
        if (targetId != "") { SyncDisplay(targetId); return; }
        lib.Change?.Cancel(); lib.ClearWarm(); EndLive(); lib.Current = null; lib.Running = false; UpdateGlass(); Controls(); SyncPreview(); Save(); Say("Video stopped. Rotation paused.");
    }
    async void LockImage(object s, RoutedEventArgs e)
    {
        if (busy || selected is not string f || Video(f)) return;
        busy = true; Controls();
        try
        {
            var path = await Task.Run(() => Export(f, true));
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            await Windows.System.UserProfile.LockScreen.SetImageFileAsync(file);
            Say("Lock screen set to " + Path.GetFileName(f));
        }
        catch (Exception ex)
        {
            Say("Lock screen unavailable. " + ex.Message);
            if (MessageBox.Show(this, "Windows couldn't set this image automatically. Open lock screen settings and show the source file?", "WallSwitch", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("ms-settings:lockscreen") { UseShellExecute = true });
                    Process.Start("explorer.exe", "/select,\"" + Resolve(f) + "\"");
                }
                catch (Exception err) { Say(err.Message); }
            }
        }
        finally { busy = false; Controls(); SyncPreview(); }
    }
}

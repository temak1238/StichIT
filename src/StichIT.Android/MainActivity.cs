using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using AndroidX.Core.View;
using Avalonia;
using Avalonia.Android;

namespace StichIT.Droid;

[Activity(Label = "StichIT", Theme = "@style/StichIT", Icon = "@drawable/icon", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.Density)]
public class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        StichIT.App.App.DarkChanged += ShowBars;
        ShowBars(StichIT.App.App.IsDark);
    }

    protected override void OnDestroy()
    {
        StichIT.App.App.DarkChanged -= ShowBars;
        base.OnDestroy();
    }

    /// <summary>Uhr und Akku auf hellem Grund dunkel zeichnen und umgekehrt.</summary>
    private void ShowBars(bool dark)
    {
        if (Window is not { } w || WindowCompat.GetInsetsController(w, w.DecorView) is not { } bars) return;
        bars.AppearanceLightStatusBars = bars.AppearanceLightNavigationBars = !dark;
    }
}

[Application]
public class MainApplication(nint handle, JniHandleOwnership transfer) : AvaloniaAndroidApplication<StichIT.App.App>(handle, transfer)
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) => base.CustomizeAppBuilder(builder).WithInterFont();
}

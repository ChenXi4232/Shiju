using Microsoft.Maui;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.ApplicationModel;

namespace Shiju;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp() => MauiApp.CreateBuilder().UseMauiApp<DesktopApp>().Build();
}

public sealed class DesktopApp : Application
{
    public DesktopApp() => UserAppTheme=AppTheme.Light;
    protected override Window CreateWindow(IActivationState? activationState)
    {
#if SHIJU_DESKTOP_CHECK
        if(Environment.GetEnvironmentVariable("SHIJU_CHECK_DARK")=="1")
        {NotebookPage.UseDarkPalette();UserAppTheme=AppTheme.Dark;}
#else
        try
        {
            if(Settings.Load().Dark){NotebookPage.UseDarkPalette();UserAppTheme=AppTheme.Dark;}
        }
        catch{ /* Full initialization shows the preference read error to the user. */ }
#endif
        var page=new NotebookPage();
        var window=new Window(page){Title="拾句",Width=1220,Height=840,MinimumWidth=930,MinimumHeight=590};
#if SHIJU_DESKTOP_CHECK
        if(Environment.GetEnvironmentVariable("SHIJU_CHECK_COMPACT")=="1"){window.Width=930;window.Height=590;}
#endif
        window.Destroying+=(_,_)=>page.Release();
        return window;
    }
}

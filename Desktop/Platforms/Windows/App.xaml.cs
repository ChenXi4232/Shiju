using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace Shiju.WinUI;

public partial class App : MauiWinUIApplication
{
    public App()
    {
#if SHIJU_DESKTOP_CHECK
        UnhandledException+=(_,args)=>System.IO.File.WriteAllText(
            System.IO.Path.Combine(AppContext.BaseDirectory,"startup.log"),args.Message+"\n"+args.Exception);
        AppDomain.CurrentDomain.UnhandledException+=(_,args)=>System.IO.File.WriteAllText(
            System.IO.Path.Combine(AppContext.BaseDirectory,"runtime.log"),args.ExceptionObject.ToString());
#endif
        InitializeComponent();
    }
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}

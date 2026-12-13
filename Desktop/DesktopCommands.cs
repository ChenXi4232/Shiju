using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace Shiju;

internal enum DesktopCommand { Capture, Paste, Show, Settings, Quit }
internal sealed record DesktopSelection(string Quote,string Link="",bool IsCodex=false);

// The OS layer has no model, vault or account logic. Every command uses the same page and draft.
internal sealed partial class NotebookPage
{
    DesktopIntegration? desktop;
    bool shortcutActive,readingSelection;
    int activeTab;
#if WINDOWS
    Mutex? instance;
    EventWaitHandle? restoreSignal;
    RegisteredWaitHandle? restoreWait;
#endif
    bool TryOwnInstance()
    {
#if WINDOWS
        // Use the original single-instance marker, even if a 1.3 or 1.4 tray is running.
        instance=new Mutex(false,@"Local\Shiju.Local.Notebook.1",out var created);
        if(!created)
        {
            if(EventWaitHandle.TryOpenExisting(@"Local\Shiju.Show.1",out var signal))
                using(signal)signal.Set();
            instance.Dispose();instance=null;
            return false;
        }
        restoreSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Shiju.Show.1");
        restoreWait=ThreadPool.RegisterWaitForSingleObject(restoreSignal,(_,_)=>Dispatch(DesktopCommand.Show),null,-1,false);
#endif
        return true;
    }
    void StartIntegration()
    {
        try
        {
            desktop=new DesktopIntegration(Window!,Dispatch);
            shortcutActive=desktop.Register(cfg.Hotkey);
        }
        catch{shortcutActive=false;}
    }
    void ReleaseIntegration()
    {
        desktop?.Dispose();desktop=null;
#if WINDOWS
        restoreWait?.Unregister(null);restoreWait=null;
        restoreSignal?.Dispose();restoreSignal=null;
        instance?.Dispose();instance=null;
#endif
    }
    static string ShortcutLabel(string text)=>OperatingSystem.IsMacCatalyst()?
        text.Replace("Ctrl","Control",StringComparison.OrdinalIgnoreCase).Replace("Alt","Option",StringComparison.OrdinalIgnoreCase):text;
    bool HasDraft=>new[]{excerpt.Text,idea.Text,link.Text,supplement.Text,project.Text}.Any(x=>!string.IsNullOrWhiteSpace(x));
    void Dispatch(DesktopCommand command)
    {
        // Queue out of native menu/window procedures before showing a modal.
        Dispatcher.Dispatch(async()=>{
            if(stop.IsCancellationRequested||desktop==null)return;
            try{await HandleDesktop(command);}
            catch(Exception e)
            {
                if(stop.IsCancellationRequested)return;
                desktop?.Show();
                SetStatus(e is IOException?e.Message:"未能读取当前选区，可复制后在新摘录中粘贴。",true);
            }
        });
    }
    async Task HandleDesktop(DesktopCommand command)
    {
        if(command==DesktopCommand.Show){desktop?.Show();return;}
        if(busy||savingResult||readingSelection||Navigation.ModalStack.Count>0)
        {
            desktop?.Show();SetStatus("请先完成当前操作。",true);return;
        }
        if(command==DesktopCommand.Quit)
        {
            if(HasDraft||IsOrganizing)
            {
                desktop?.Show();
                if(!await DisplayAlertAsync("退出拾句？","尚未保存的草稿将丢失。尚在整理的原句已保存，下次可手动重试。","退出","取消"))return;
            }
            if(savingResult||busy)return;
            ReleaseIntegration();Application.Current?.Quit();return;
        }
        if(command==DesktopCommand.Settings){desktop?.Show();Show(3);return;}
        readingSelection=true;
        try
        {
            DesktopSelection value;
            try
            {
                value=command==DesktopCommand.Paste?new(await Clipboard.Default.GetTextAsync()??""):
                    await desktop!.ReadSelectionAsync();
            }
            catch{value=new("");}
            if(stop.IsCancellationRequested)return;
            desktop?.Show();
            if(busy||savingResult){SetStatus("正在保存，请稍后再摘录。",true);return;}
            await FillCapture(value);
        }
        finally{readingSelection=false;}
    }
    async Task FillCapture(DesktopSelection capture)
    {
        var text=capture.Quote.Trim();
        if(HasDraft)
        {
            Show(1);
            if(text==""||text==excerpt.Text){SetStatus("已有草稿，继续编辑即可。");return;}
            var extra=origin.SelectedIndex==0?new[]{"追加到上下文","替换草稿"}:new[]{"替换草稿"};
            string? action=await DisplayActionSheetAsync("已有未保存的摘录","保留草稿",null,extra);
            if(action=="追加到上下文")
            {
                style.SelectedIndex=1;
                supplement.Text=string.IsNullOrWhiteSpace(supplement.Text)?text:supplement.Text.TrimEnd()+"\n\n"+text;
                supplement.Focus();SetStatus("已追加选区，原句和想法保持不变。");return;
            }
            if(action!="替换草稿")return;
        }
        ResetDraft();
        var uri=capture.Link.Trim();
        bool remote=ChatLinks.RemoteHint(uri);
        bool chat=ChatLinks.Web(uri);
        origin.SelectedIndex=remote?2:chat?0:capture.IsCodex||ChatLinks.ThreadFrom(uri)!=""?1:0;
        if(remote)
        {
            var alias=ChatLinks.Alias(uri);
            connection.SelectedItem=connection.ItemsSource?.OfType<RemoteProfile>().FirstOrDefault(p=>
                p.Alias.Equals(alias,StringComparison.OrdinalIgnoreCase));
        }
        link.Text=chat?ChatLinks.CleanWeb(uri):ChatLinks.ThreadFrom(uri)!=""?uri:"";
        excerpt.Text=text;
        Show(1);
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(90),()=>{
            if(activeTab==1&&!stop.IsCancellationRequested)(text==""?excerpt:idea).Focus();
        });
        SetStatus(text==""?"未获取选区，请粘贴原句。":remote&&OriginAlias()==""?"请核对并选择来源服务器。":
            "已带入选区。核对对话来源和保存位置后保存。",text==""||remote&&OriginAlias()=="");
    }

    View PreferencesPane()
    {
        var hotkey=Input("Ctrl+Alt+J",cfg.Hotkey);
        string PlatformStatus()
        {
            string tray=desktop?.TrayAvailable==true?(OperatingSystem.IsWindows()?"托盘已启用":"菜单栏已启用"):"系统图标暂不可用";
            return (shortcutActive?"当前快捷键  "+ShortcutLabel(cfg.Hotkey):"快捷键未注册，请检查是否与其他程序冲突")+"  ·  "+tray+
                (!string.IsNullOrWhiteSpace(desktop?.Hint)?"\n"+desktop.Hint:"");
        }
        var hint=Text(PlatformStatus(),13,Faint);
        var change=Run("应用快捷键",()=>{
            if(desktop==null)throw new IOException("系统快捷键未就绪，仍可手动粘贴。");
            var next=(hotkey.Text??"").Trim().Replace("Control","Ctrl",StringComparison.OrdinalIgnoreCase).Replace("Option","Alt",StringComparison.OrdinalIgnoreCase);
            if(!desktop.Register(next))
            {
                hint.Text=PlatformStatus();
                throw new IOException("组合无效或已被占用。请使用 Ctrl 或 Alt，可加 Shift，最后加一个英文字母。");
            }
            string prior=cfg.Hotkey;cfg.Hotkey=next;
            try{cfg.Save();}catch{cfg.Hotkey=prior;shortcutActive=desktop.Register(prior);throw;}
            shortcutActive=true;hint.Text=PlatformStatus();
            SetStatus("已启用 "+ShortcutLabel(cfg.Hotkey));return Task.CompletedTask;
        });
        var actions=Row(9,Act("新手指引",()=>Show(4)));
        if(desktop?.TrayAvailable==true)
            actions.Children.Add(Act(OperatingSystem.IsWindows()?"隐藏到托盘":"隐藏到菜单栏",()=>desktop.Hide()));
        actions.Children.Add(Act("退出拾句",()=>Dispatch(DesktopCommand.Quit)));
        var dark=new CheckBox{IsChecked=cfg.Dark,Color=Main};
        dark.CheckedChanged+=async(_,_)=>{
            if(cfg.Dark==dark.IsChecked)return;
            await Guard(()=>{
                var prior=cfg.Dark;cfg.Dark=dark.IsChecked;
                try{cfg.Save();}catch{cfg.Dark=prior;dark.IsChecked=prior;throw;}
                SetStatus("已保存界面偏好，重新启动拾句后生效。");return Task.CompletedTask;
            });
        };
        var shortcuts=Column(10,Text("全局摘录快捷键",17,Main,true),
            Split(hotkey,change,GridLength.Star,GridLength.Auto),hint,
            Row(7,dark,Text("深色界面  ·  下次启动生效",13,Faint)),
            Text(OperatingSystem.IsWindows()?"从 Codex 或 ChatGPT 选中文字后按快捷键。关闭窗口会在托盘可用时隐藏拾句。":
                "Control 对应 Ctrl，Option 对应 Alt。需允许菜单栏助手读取辅助功能选区，未授权时可手动粘贴。",13,Faint));
        var layout=Column(16,Split(Text("设置",25,Ink,true),actions,GridLength.Star,GridLength.Auto),
            Box(shortcuts,Mint),Box(ServicePane()),ContextSettings(),
            Text("拾句 1.5.1   ·   账户与凭据保留在当前设备，资料库可在「存储与同步」中管理。",12,Faint));
#if WINDOWS
        var appDir=new DirectoryInfo(AppContext.BaseDirectory);
        if(appDir.Name.Equals("app",StringComparison.OrdinalIgnoreCase) && appDir.Parent is DirectoryInfo folder)
        {
            bool installed=File.Exists(Path.Combine(folder.FullName,".shiju-install.json"));
            string tool=installed?Path.Combine(folder.FullName,"Uninstall.exe"):Path.Combine(appDir.FullName,"移除便携版.exe");
            if(File.Exists(tool))
                layout.Children.Add(Column(6,
                    Run(installed?"定位卸载程序":"定位便携版移除工具",()=>{
                        var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                        using var window=Process.Start(new ProcessStartInfo(explorer,"/select,\""+tool+"\""){UseShellExecute=true});
                        return Task.CompletedTask;
                    }),
                    Text("打开所在文件夹后，请先从托盘退出拾句，再双击选中的程序。移除会保留资料库、登录信息和设置。",12,Faint)));
        }
#endif
        layout.Padding=new Thickness(26,20,26,36);layout.MaximumWidthRequest=900;
        return new ScrollView{Content=layout};
    }
}

using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

[assembly: AssemblyTitle("随手投屏 Air")]
[assembly: AssemblyProduct("SuiShouAir")]
[assembly: AssemblyDescription("iPhone 与 iPad 无线镜像接收端")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.3")]
[assembly: AssemblyInformationalVersion("1.0.0-beta.3")]

internal partial class Wizard {
    static readonly string DisplayVersion="v"+typeof(Wizard).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
    const string Repo="https://github.com/PurpleScorpion/SuiShouAir";
    readonly Window win;
    bool closed;
    [STAThread] public static int Main(string[] args){
        var app=new Application();
#if TEST
        try{
            if(Array.IndexOf(args,"--mock-window")>=0){
                var dummy=new Window{Title="Air Test",ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,Width=310,Height=550};
                var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(25)};
                timer.Tick+=delegate{dummy.Close();};timer.Start();return app.Run(dummy);
            }
            bool pairing=Array.IndexOf(args,"pairing")>=0;
            return AirChecks(pairing||Array.IndexOf(args,"receiver")>=0,pairing,Array.IndexOf(args,"ble")>=0);
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
#else
        try{
            using(var gate=new Mutex(false,@"Local\SuiShouAir-Instance")){
                bool owner;
                try{owner=gate.WaitOne(0);}catch(AbandonedMutexException){owner=true;}
                if(!owner){
                    for(int i=0;i<12;i++){if(WakeOther())return 0;Thread.Sleep(100);}
                    throw new InvalidOperationException("请从托盘打开正在运行的随手投屏 Air。");
                }
                var shell=new Wizard();
                shell.win.SourceInitialized+=delegate{shell.TraySetup();};
                return app.Run(shell.win);
            }
        }catch(Exception e){
            var panel=new StackPanel{Margin=new Thickness(24)};
            var dialog=new Window{Title="随手投屏 Air",Content=panel,SizeToContent=SizeToContent.Height,
                Width=435,WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=C("F4F8F9"),FontFamily=new FontFamily("Microsoft YaHei UI")};
            panel.Children.Add(Txt("启动遇到问题",21,"143936",true));
            var message=Txt(e.GetBaseException().Message);message.TextWrapping=TextWrapping.Wrap;
            message.Margin=new Thickness(0,14,0,20);panel.Children.Add(message);
            var close=Btn("关闭",dialog.Close,true);close.Padding=new Thickness(16,9,16,9);
            close.BorderThickness=new Thickness(0);close.HorizontalAlignment=HorizontalAlignment.Right;panel.Children.Add(close);
            dialog.ShowDialog();return 1;
        }
#endif
    }
    T Find<T>(string name) where T:FrameworkElement{return (T)win.FindName(name);}
    Wizard(){
        using(var content=typeof(Wizard).Assembly.GetManifestResourceStream("air.xaml"))win=(Window)XamlReader.Load(content);
        win.Title="随手投屏 Air "+DisplayVersion;
        Find<TextBlock>("Version").Text=DisplayVersion;
        win.MaxHeight=SystemParameters.WorkArea.Height;win.MaxWidth=SystemParameters.WorkArea.Width;
        win.MinHeight=Math.Min(win.MinHeight,win.MaxHeight);win.MinWidth=Math.Min(win.MinWidth,win.MaxWidth);
        Find<Button>("Help").Click+=delegate{Help(true);};
        Find<Button>("CloseHelp").Click+=delegate{Help(false);};
        win.PreviewKeyDown+=(sender,e)=>{if(e.Key==Key.Escape&&Find<Grid>("HelpLayer").Visibility==Visibility.Visible){e.Handled=true;Help(false);}};
        Find<Button>("Repo").Click+=delegate{
            try{Process.Start(new ProcessStartInfo(Repo){UseShellExecute=true});}
            catch(Exception){Note("无法打开浏览器，请手动访问右侧网址。");}
        };
        win.Closed+=delegate{closed=true;CloseControl();StopAir();};
        AirSetup();
        SetupControl();
    }
    void Help(bool open){
        Find<Grid>("MainContent").IsEnabled=!open;
        Find<Grid>("HelpLayer").Visibility=open?Visibility.Visible:Visibility.Collapsed;
        Find<Button>(open?"CloseHelp":"Help").Focus();
    }
    void Note(string text,bool error=true){
        var t=Find<TextBlock>("Message");t.Text=text==""?"关闭后收进托盘，右键退出":text;t.Foreground=C(error?"A24A19":"315B5B");
    }
    static SolidColorBrush C(string color){
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString("#"+color);b.Freeze();return b;
    }
    static TextBlock Txt(string text,double size=14,string color="274646",bool bold=false){
        return new TextBlock{Text=text,FontSize=size,LineHeight=Math.Ceiling(size*1.55),Foreground=C(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
    }
    static Button Btn(string text,Action fn,bool primary=false){
        var b=new Button{Content=text,Foreground=C(primary?"FFFFFF":"12665D"),Background=C(primary?"08796B":"EAF3F0")};
        b.Click+=delegate{fn();};return b;
    }
}

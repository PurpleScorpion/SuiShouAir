using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;

internal partial class Wizard {
    AirReceiver air;
    readonly DispatcherTimer airWatch=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
    string airMessage="",airFault="",btSummary="未检查";
    bool btPending;
    bool airPin,airSound=true,airSoftware,preparingAir;
    TextBlock airName,airCode,airStatus,airTip;
    Button airToggle,airTop,airFocus;
    CheckBox airAudioBox,airSoftwareBox;
    static string AirCache {
        get{
#if TEST
            return Path.Combine(dir,"apple-test");
#else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SuiShouAir");
#endif
        }
    }
    void AirSetup(){
        airName=Find<TextBlock>("AirName");airCode=Find<TextBlock>("AirCode");
        airStatus=Find<TextBlock>("AirStatus");airTip=Find<TextBlock>("AirTip");
        airToggle=Find<Button>("AirToggle");airTop=Find<Button>("AirTop");airFocus=Find<Button>("AirFocus");
        airAudioBox=Find<CheckBox>("AirAudio");airSoftwareBox=Find<CheckBox>("AirSoftware");
        airAudioBox.Click+=delegate{airSound=airAudioBox.IsChecked==true;};
        airSoftwareBox.Click+=delegate{airSoftware=airSoftwareBox.IsChecked==true;};
        Find<Button>("Bt").Click+=delegate{CheckBluetooth();};
        Find<Button>("Copy").Click+=delegate{CopyAirReport();};
        airToggle.Click+=delegate{if(air==null)StartAir();else StopAir();};
        airTop.Click+=delegate{ToggleAirPin();};airFocus.Click+=delegate{FocusAir();};
        airWatch.Tick+=delegate{AirTick();};
        UpdateAir();
    }
    async void StartAir(){
        if(air!=null||preparingAir||closed||quit)return;
        airFault=airMessage="";Note("",false);
        var current=new AirReceiver(airSound,airSoftware);
        air=current;preparingAir=true;UpdateAir();
        try{
            var bin=await Task.Run(()=>AirReceiver.Prepare(AirCache));
            if(current!=air||closed||quit)return;
            current.Launch(bin,delegate(string line){
                if(!win.Dispatcher.HasShutdownStarted)win.Dispatcher.BeginInvoke((Action)delegate{
                    if(air==current&&!closed)current.Receive(line);
                });
            });
            airWatch.Start();
        }catch(Exception e){
#if TEST
            Console.WriteLine(e);
#endif
            if(air==current){
                airFault=e is InvalidDataException?e.Message:"无法启动接收端，请检查剩余空间和文件完整性，重新解压后再试。";
                StopAir();
            }
        }finally{preparingAir=false;if(!closed)UpdateAir();}
    }
    void AirTick(){
        var a=air;if(a==null||a.Client==null)return;
        try{
            if(a.Failure!=null)airFault=a.Failure;
            else if(a.Ended)airMessage="镜像已结束。点「开始接收」可重新连接。";
            else if(!a.Alive){
                if(a.Streaming)airMessage="投屏窗口已关闭，可重新开始接收。";
                else airFault="接收端已退出。请检查系统版本和局域网发现设置，或尝试软件解码。";
            }else if(!a.Ready&&(DateTime.UtcNow-a.Launched).TotalSeconds>35)
                airFault="接收端启动超时。请检查是否连接局域网，稍后再试。";
            else{
                if(a.Streaming&&!Belongs(a.Window,a.Client.Id))airMessage="镜像已断开。请检查 Wi-Fi，点「开始接收」可重新连接。";
                else{
                    if(!a.Streaming&&a.Ready&&a.VideoStarted){
                        a.Client.Refresh();var h=a.Client.MainWindowHandle;
                        if(h==IntPtr.Zero)h=hidden.FirstOrDefault(x=>x.Value==a.Client.Id).Key;
                        if(Belongs(h,a.Client.Id)){
                            a.SetWindow(h);
                            if(airPin&&!PinWindow(h,true))airPin=false;
                            if(concealed)HideProjection(a.Client);
                        }
                    }
                    UpdateAir();return;
                }
            }
        }catch(InvalidOperationException){airFault="接收端意外中断，请重新开始接收。";}
        StopAir();
    }
    void StopAir(){
        if(air!=null)CloseControl();
        airWatch.Stop();
        var old=air;air=null;
        if(old!=null&&airFault==""&&airMessage=="")airMessage="接收已停止。再次接收时请确认新名称和验证码。";
        if(old!=null){
            if(old.Client!=null)foreach(var pair in hidden.Where(x=>x.Value==old.Client.Id).ToList())hidden.Remove(pair.Key);
            old.Dispose();
        }
        if(!closed&&!quit)UpdateAir();
    }
    void ToggleAirPin(){
        if(air!=null&&air.Streaming&&(!air.Alive||!Belongs(air.Window,air.Client.Id)||!PinWindow(air.Window,!airPin))){Note("窗口暂时不可用，请稍后再试。");return;}
        airPin=!airPin;UpdateAir();
    }
    void FocusAir(){
        if(air==null||!air.Streaming||!air.Alive||!Belongs(air.Window,air.Client.Id))return;
        if(IsIconic(air.Window))ShowWindow(air.Window,9);
        SetForegroundWindow(air.Window);
    }
    string AirState(){
        return air==null?(airFault!=""?"需要检查":airMessage!=""?"已断开":"未开始"):
            !air.Ready?"正在准备":air.Streaming?"正在镜像":air.VideoStarted?"正在显示":air.PairRejected?"验证未通过":air.PairRequested?"等待验证":"等待连接";
    }
    async void CheckBluetooth(){
        if(btPending)return;
        btPending=true;Note("正在检查本机蓝牙外设能力…",false);
        try{
            await PrepareHid();
        }catch(Exception){btSummary="系统未提供蓝牙自检结果，请检查蓝牙开关及驱动。";}
        finally{btPending=false;}
        if(!closed)Note(btSummary,false);
    }
    string AirReport(){
        return "随手投屏 Air "+DisplayVersion+"\r\nWindows x64 / "+Environment.OSVersion.Version+
            "\r\nUxPlay 1.73.7-pin1-frame1 · "+AirState()+" · "+(airSound?"声音开启":"静音")+" · "+(airSoftware?"软件解码":"自动解码")+
            "\r\n服务发现 "+(air!=null&&air.Ready?"已注册":"未注册")+" · 视频 "+(air!=null&&air.VideoStarted?"已收到":"未收到")+
            "\r\n蓝牙自检 "+btSummary+"\r\n蓝牙反控 "+controlSummary+
            "\r\n定位 "+(PreferAbsolute?"绝对":"相对")+" · 绝对通道 "+(peer!=null&&peer.Absolute!=null?"已订阅":"未订阅")+
            " · 画面比例 "+(air!=null&&air.FrameAspect>0?air.FrameAspect.ToString("0.000"):"未知")+"\r\n"+airFault+airMessage+"\r\niPhone 型号 / iOS 版本 / 出现问题的步骤：";
    }
    void CopyAirReport(){
        try{Clipboard.SetText(AirReport());Note("诊断信息已复制，不含 IP、手机名称或验证码。",false);}
        catch(System.Runtime.InteropServices.COMException){Note("剪贴板正被占用，请再试一次。");}
    }
    void UpdateAir(){
        var a=air;bool live=a!=null&&a.Streaming,ready=a!=null&&a.Ready;
        var state=AirState();
        Find<TextBlock>("Connection").Text="AirPlay   ·   "+state;
        Find<System.Windows.Shapes.Ellipse>("Led").Fill=C(ready?"83EAC4":"B7D4E1");
        airName.Text=ready?a.Name:a==null?"iPhone 屏幕镜像":"正在准备接收端…";
        airCode.Visibility=ready&&!live?Visibility.Visible:Visibility.Collapsed;
        airCode.Text=ready&&!live?string.Join(" ",a.Pin.ToCharArray()):"— — — —";
        airStatus.Text=live?(output!=null?"正在反控，按 Esc 暂停":"画面已连接，可开启蓝牙反控"):ready?"选择此名称，按提示输入下方验证码":a==null?"无线接收画面与声音，无需安装手机 App":"正在解压并校验组件，请稍候";
        airTip.Text=airFault!=""?airFault:airMessage!=""?airMessage:live?
            (a.AudioIssue?"未能播放声音。请检查 Windows 默认音频设备。":"手机点「停止镜像」或在此结束。老板键隐藏窗口后声音仍会播放。"):
            ready&&a.PairRejected?"验证未通过。请核对上方四位码后重试。若反复提示，请复制诊断信息。":
            ready?"找不到电脑？检查是否在同一局域网，避开访客 Wi-Fi，确认防火墙允许接收端。验证失败可停止后重试。":
            "镜像无需蓝牙。想用电脑鼠标和键盘操作手机，可点「蓝牙反控」按提示配对。";
        airTip.Foreground=C(airFault!=""?"A34A1B":"486564");
        airAudioBox.IsEnabled=airSoftwareBox.IsEnabled=a==null;
        airFocus.Visibility=live?Visibility.Visible:Visibility.Collapsed;
        airTop.Content=airPin?"取消置顶":"投屏置顶";
        airToggle.Content=a!=null?(live?"结束投屏":"停止接收"):preparingAir?"请稍候…":"开始接收";
        airToggle.IsEnabled=a!=null||!preparingAir;
        airToggle.Background=C(a==null?"A2F4D4":"FFE2D3");
        airToggle.Foreground=C(a==null?"083937":"852F24");
        airTop.Background=C(airPin?"0B7169":"DFEEEF");
        airTop.Foreground=C(airPin?"FFFFFF":"0E615A");
    }
}

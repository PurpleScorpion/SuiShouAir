using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;

internal partial class Wizard {
    readonly HidRadio radio=new HidRadio();
    Task<bool> preparingHid;
    string controlSummary="未开启";
    Window control;
    Border pad;
    Button power,arm;
    TextBlock state,detail,padTitle,padHint;
    readonly DispatcherTimer controlTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
    HidRadio.Peer peer;
    string peerName,controlMessage;
    HidQueue output;
    Task releasing=Task.CompletedTask;
    bool starting,stopping,resolving;
    int epoch;
    int ticks;
    Point? lastPoint;

    async Task<bool> PrepareHid(){
        if(preparingHid==null||preparingHid.IsCompleted)preparingHid=radio.Prepare();
        var task=preparingHid;
        if(await Task.WhenAny(task,Task.Delay(10000))!=task){
            btSummary="蓝牙准备超时，请检查驱动。";return false;
        }
        bool ok=await task;
        btSummary=ok?"支持 BLE 外设，键鼠服务已就绪。":radio.Error;
        return ok;
    }
    void SetupControl(){
        Find<Button>("Remote").Click+=delegate{OpenControl();};
        controlTimer.Tick+=delegate{RefreshControl();};
        win.StateChanged+=delegate{if(win.WindowState==WindowState.Minimized)PauseInput();};
    }
    void OpenControl(){
        if(control!=null){control.Activate();return;}
        using(var data=typeof(Wizard).Assembly.GetManifestResourceStream("control.xaml"))
            control=(Window)XamlReader.Load(data);
        control.Resources[typeof(Button)]=win.Resources[typeof(Button)];
        control.Owner=win;
#if TEST
        control.WindowStartupLocation=WindowStartupLocation.Manual;
        control.Left=-12000;control.Top=-12000;control.ShowActivated=false;
#endif
        control.MaxHeight=SystemParameters.WorkArea.Height;
        ((TextBlock)control.FindName("Local")).Text=Environment.MachineName;
        power=(Button)control.FindName("Power");arm=(Button)control.FindName("Arm");
        state=(TextBlock)control.FindName("State");detail=(TextBlock)control.FindName("Detail");
        padTitle=(TextBlock)control.FindName("PadTitle");padHint=(TextBlock)control.FindName("PadHint");
        pad=(Border)control.FindName("Pad");
        power.Click+=delegate{if(radio.Running||starting)StopControl();else StartControl();};
        arm.Click+=delegate{if(output!=null)PauseInput();else BeginInput();};
        control.Closed+=delegate{StopControl();control=null;};
        control.Deactivated+=delegate{PauseInput();};
        control.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){PauseInput();e.Handled=true;}
        };
        pad.LostKeyboardFocus+=delegate{PauseInput();};
        pad.PreviewKeyDown+=(s,e)=>HandleKey(e,true);
        pad.PreviewKeyUp+=(s,e)=>HandleKey(e,false);
        pad.MouseLeave+=delegate{lastPoint=null;};
        pad.MouseMove+=(s,e)=>{
            if(!CanInput()||peer.Mouse==null)return;
            var p=e.GetPosition(pad);
            if(lastPoint.HasValue){
                var delta=p-lastPoint.Value;
                output.Input.Move((int)Math.Round(delta.X),(int)Math.Round(delta.Y));
            }
            lastPoint=p;
        };
        pad.MouseDown+=(s,e)=>HandleButton(e,true);
        pad.MouseUp+=(s,e)=>HandleButton(e,false);
        pad.MouseWheel+=(s,e)=>{if(CanInput()){output.Input.Scroll(e.Delta);e.Handled=true;}};
        pad.LostMouseCapture+=delegate{if(dragging!=0){dragging=0;PauseInput();}};
        RenderControl();
        control.Show();
    }
    bool CanInput(){
        return output!=null&&control!=null&&control.IsActive&&pad.IsKeyboardFocused&&!concealed&&!inTray;
    }
    void HandleKey(KeyEventArgs e,bool down){
        if(!CanInput()||peer.Keyboard==null)return;
        if((Keyboard.Modifiers&(ModifierKeys.Alt|ModifierKeys.Windows))!=0)return;
        if(down&&e.IsRepeat){e.Handled=true;return;}
        e.Handled=output.Input.Type(e.Key,down);
    }
    byte dragging;
    void HandleButton(MouseButtonEventArgs e,bool down){
        if(!CanInput()||peer.Mouse==null)return;
        byte bit=(byte)(e.ChangedButton==MouseButton.Left?1:e.ChangedButton==MouseButton.Right?2:e.ChangedButton==MouseButton.Middle?4:0);
        if(bit==0)return;
        if(down){
            if(!pad.CaptureMouse())return;
            dragging|=bit;
        }else dragging&=(byte)~bit;
        output.Input.Button(bit,down);e.Handled=true;
        if(dragging==0)pad.ReleaseMouseCapture();
    }
    async void StartControl(){
        if(control==null||starting||stopping||radio.Running)return;
        int session=++epoch;
        starting=true;controlMessage=null;RenderControl();
        try{
            bool ok=await PrepareHid();
            if(session!=epoch||control==null)return;
            if(!ok){controlMessage=btSummary;return;}
            radio.Start();ticks=0;controlTimer.Start();
        }catch(Exception ex){controlMessage="启动失败（0x"+ex.HResult.ToString("X8")+"），请检查蓝牙开关。";}
        finally{
            if(session==epoch){
                starting=false;
                if(!radio.Running)controlSummary=controlMessage;
                RefreshControl();
            }
        }
    }
    async void RefreshControl(){
        if(control==null||stopping)return;
        if(!radio.Running){RenderControl();return;}
        int session=epoch;
        try{
            if(!radio.Advertising&&++ticks>20){StopControl(radio.Status.Contains("失败")?radio.Status:"广播未就绪，请检查电脑蓝牙。");return;}
            bool multiple;
            var candidate=radio.Current(out multiple);
            if(candidate==null||!candidate.Matches(peer)){
                bool lost=peer!=null;
                PauseInput();peer=candidate;peerName=null;
                controlMessage=multiple?"检测到多台设备，请仅保留目标手机连接":lost&&peer==null?"蓝牙已断开，等待手机重新连接":null;
            }
            if(peer!=null&&peerName==null&&!resolving){
                resolving=true;
                var target=peer;
                try{
                    var lookup=HidRadio.PairedName(target.Id);
                    if(await Task.WhenAny(lookup,Task.Delay(3500))==lookup){
                        string name=await lookup;
                        if(session==epoch&&target==peer)peerName=name;
                    }
                }catch(Exception){/* Windows may still be completing pairing. */}
                finally{resolving=false;}
            }
            if(session!=epoch||control==null)return;
            controlSummary=peer==null?controlMessage??radio.Status:
                peerName==null?"已订阅，等待系统配对":peer.Channels+(output==null?"已就绪":"控制中");
            RenderControl();
        }catch(Exception ex){
            if(session==epoch)StopControl("蓝牙连接中断（0x"+ex.HResult.ToString("X8")+"），请重试。");
        }
    }
    void BeginInput(){
        if(peer==null||peerName==null||!releasing.IsCompleted||!radio.Running||output!=null||!control.IsActive)return;
        var target=peer;
        try{
            bool multiple;var current=radio.Current(out multiple);
            if(!target.Matches(current)){RefreshControl();return;}
        }catch(Exception){StopControl("连接已变化，请重新配对。");return;}
        ActivatePad((id,bytes)=>radio.Send(target,id,bytes));
    }
    void ActivatePad(Func<byte,byte[],Task> send){
        controlMessage=null;
        output=new HidQueue(send,delegate{
            controlMessage="发送失败，已暂停。请检查手机蓝牙连接。";PauseInput();
        });
        RenderControl();
        if(!pad.Focus())PauseInput();
    }
    void PauseInput(){
        if(output==null)return;
        var queue=output;output=null;lastPoint=null;dragging=0;
        if(pad.IsMouseCaptured)pad.ReleaseMouseCapture();
        releasing=queue.Release();
        RenderControl();
    }
    async void StopControl(string reason=null){
        if(stopping)return;
        ++epoch;starting=false;stopping=true;controlTimer.Stop();
        PauseInput();peer=null;peerName=null;
        if(!closed&&!quit&&!releasing.IsCompleted)await Task.WhenAny(releasing,Task.Delay(400));
        radio.Stop();stopping=false;
        controlMessage=reason??radio.Error;
        controlSummary=controlMessage??"已关闭";
        RenderControl();
    }
    void CloseControl(){
        if(control!=null)control.Close();
        else if(radio.Running||starting)StopControl();
    }
    void RenderControl(){
        if(closed)return;
        Find<Button>("Remote").Content=starting?"蓝牙准备中":radio.Running?(output!=null?"反控中":"反控面板"):"蓝牙反控";
        if(control==null)return;
        bool active=output!=null;
        power.Content=starting?"取消开启":radio.Running?"停止广播":"开启蓝牙广播";
        power.IsEnabled=!stopping;
        power.Background=C(radio.Running?"93461F":"08796B");
        state.Text=starting?"正在准备键鼠服务":!radio.Running?"广播已关闭":peer==null?"等待连接":peerName??"等待系统配对";
        state.ToolTip=peerName;
        detail.Text=controlMessage??(starting?"请稍候":!radio.Running?"蓝牙配对与屏幕镜像相互独立":peer==null?radio.Status:
            peerName==null?"请在两端确认配对，确认后再开始控制":peer.Channels+(active?" · 正在控制":" · 请核对设备后开始"));
        arm.IsEnabled=!stopping&&radio.Running&&peerName!=null&&releasing.IsCompleted;
        arm.Content=active?"暂停控制":"开始控制";
        arm.Focusable=false;
        pad.IsEnabled=active;pad.Background=C(active?"103D49":"DFEBED");
        padTitle.Foreground=C(active?"FFFFFF":"183945");padHint.Foreground=C(active?"C5EAE5":"416569");
        padTitle.Text=active?"控制中   ·   Esc 暂停":"触控板";
        padHint.Text=!active?"开始控制后，在这里移动鼠标或使用键盘":
            peer.Keyboard==null?"移动指针、单击、拖动或滚动":peer.Mouse==null?"请用电脑键盘输入":"移动、单击、拖动、滚动或使用键盘";
    }
}

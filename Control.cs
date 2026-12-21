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
    Button power,arm;
    RadioButton absoluteOption;
    bool PreferAbsolute {get{return absoluteOption==null||absoluteOption.IsChecked==true;}}
    string ModeIssue(){
        if(!PreferAbsolute||peer==null||peer.Mouse==null)return null;
        if(peer.Absolute==null)return "手机未订阅绝对定位，请重新配对或选相对定位。";
        return air==null||air.FrameAspect<=0?"等候画面尺寸，也可选相对定位。":null;
    }
    TextBlock state,detail;
    readonly DispatcherTimer controlTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
    HidRadio.Peer peer;
    string peerName,controlMessage;
    HidQueue output;
    Task releasing=Task.CompletedTask;
    bool starting,stopping,resolving;
    int epoch;
    int ticks;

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
        follow.Tick+=delegate{ProjectionTick();};
        controlTimer.Tick+=delegate{RefreshControl();};
        win.StateChanged+=delegate{if(win.WindowState==WindowState.Minimized)PauseInput();};
    }
    void OpenControl(){
        if(control!=null){PauseInput(true);control.Show();control.Activate();return;}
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
        absoluteOption=(RadioButton)control.FindName("Absolute");
        absoluteOption.Checked+=delegate{controlMessage=null;RenderControl();};
        absoluteOption.Unchecked+=delegate{controlMessage=null;RenderControl();};
        power.Click+=delegate{if(radio.Running||starting)StopControl();else StartControl();};
        arm.Click+=delegate{if(output!=null)PauseInput();else BeginInput();};
        control.Closed+=delegate{StopControl();control=null;};
        RenderControl();
        control.Show();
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
        if(ModeIssue()!=null){RenderControl();return;}
        EnterProjection((id,bytes)=>radio.Send(target,id,bytes),target.Mouse!=null,target.Keyboard!=null,PreferAbsolute);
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
        ((TextBlock)control.FindName("ModeHint")).Text=PreferAbsolute?
            "直接点击投屏画面中的目标，黑边不响应。先移动鼠标确认手机指针跟随，若无响应或偏移，切到相对定位。":
            "电脑光标会隐藏。移动鼠标，看手机指针的位置点击或拖动。按 Esc 恢复电脑光标。";
        detail.Text=controlMessage??(starting?"请稍候":!radio.Running?"蓝牙配对与屏幕镜像相互独立":peer==null?radio.Status:
            peerName==null?"请在两端确认配对，确认后再开始控制":!VideoAvailable()?"请先连接并显示投屏画面":ModeIssue()??peer.Channels+(active?" · 正在控制":" · 请核对手机名称"));
        arm.IsEnabled=!stopping&&radio.Running&&peerName!=null&&releasing.IsCompleted&&VideoAvailable()&&ModeIssue()==null;
        arm.Content=active?"暂停控制":"进入投屏控制";
    }
}

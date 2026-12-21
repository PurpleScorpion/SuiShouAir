using System;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Input;

internal partial class Wizard {
    static void Assert(bool condition,string label){
        if(!condition)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static string dir=AppDomain.CurrentDomain.BaseDirectory;
    static void Spin(int ms){
        var frame=new System.Windows.Threading.DispatcherFrame();
        var t=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        t.Tick+=delegate{t.Stop();frame.Continue=false;};
        t.Start();System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
    void Draw(string name,int width=810,int height=628){
        var el=(Grid)win.Content;
        el.Measure(new Size(width,height));el.Arrange(new Rect(0,0,width,height));el.UpdateLayout();
        Assert(airToggle.ActualWidth>80&&airToggle.ActualHeight>30,"primary control visible "+name);
        var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bmp.Render(el);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var file=File.Create(Path.Combine(dir,name+".png")))enc.Save(file);
    }
    static void WriteIcon(FrameworkElement logo){
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(new VisualBrush(logo),null,new Rect(0,0,256,256));
        }
        var bmp=new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);bmp.Render(visual);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var mem=new MemoryStream()){
            enc.Save(mem);
            using(var writer=new BinaryWriter(File.Create(Path.Combine(dir,"Air.ico")))){
                writer.Write(new byte[]{0,0,1,0,1,0,0,0,0,0,1,0,32,0});
                writer.Write((int)mem.Length);writer.Write(22);writer.Write(mem.ToArray());
            }
        }
    }
    static void PairCheck(AirReceiver receiver,string scenario){
        var start=new ProcessStartInfo("python.exe","test-pairing.py "+scenario){
            WorkingDirectory=dir,UseShellExecute=false,RedirectStandardInput=true};
        using(var p=Process.Start(start)){
            p.StandardInput.WriteLine(receiver.Port+" "+receiver.Pin);
            p.StandardInput.Close();
            for(int i=0;i<200&&!p.HasExited;i++)Spin(100);
            if(!p.HasExited){p.Kill();throw new TimeoutException("Pairing timed out");}
            Assert(p.ExitCode==0,"AirPlay PIN and pair-verify "+scenario);
        }
    }
    static void InputChecks(){
        var sent=new List<byte[]>();
        var input=new HidInput((id,data)=>{
            if((id==1&&data.Length!=4)||(id==2&&data.Length!=8))throw new Exception("report size");
            sent.Add(data);
        });
        input.Move(-20,300);
        Assert(sent.Last().SequenceEqual(new byte[]{0,236,127,0}),"signed relative mouse, no ID prefix");
        input.Button(1,true);input.Move(11,-7);
        Assert(sent.Last().SequenceEqual(new byte[]{1,11,249,0}),"mouse drag retains button");
        input.Button(1,false);input.Scroll(-60);input.Scroll(-60);
        Assert(sent.Last().SequenceEqual(new byte[]{0,0,0,255}),"high resolution wheel accumulates");
        input.Type(Key.LeftShift,true);input.Type(Key.A,true);input.Type(Key.B,true);
        Assert(sent.Last().SequenceEqual(new byte[]{2,0,4,5,0,0,0,0}),"keyboard modifiers and simultaneous keys");
        input.Type(Key.A,false);input.Type(Key.LeftShift,false);
        Assert(sent.Last().SequenceEqual(new byte[]{0,0,5,0,0,0,0,0}),"key release preserves other keys");
        int count=sent.Count;
        input.Type(Key.B,true);input.Type(Key.Escape,true);input.Type(Key.LWin,true);
        Assert(sent.Count==count,"ignore duplicates, Escape and OS keys");
        input.Reset();
        Assert(sent.Last().All(x=>x==0)&&sent[sent.Count-2].All(x=>x==0),"mouse and keyboard neutral reports");
        var wait=new TaskCompletionSource<bool>();
        sent.Clear();
        var q=new HidQueue((id,data)=>{sent.Add(data);return wait.Task;},()=>{throw new Exception("queue");});
        q.Input.Button(1,true);q.Input.Move(5,3);q.Input.Move(5,4);q.Input.Type(Key.Z,true);
        Assert(sent.Count==1,"one notification in flight");
        var release=q.Release();q.Input.Type(Key.A,true);wait.SetResult(true);
        for(int i=0;i<30&&!release.IsCompleted;i++)Spin(20);
        Assert(release.Status==TaskStatus.RanToCompletion&&sent.Count==3&&sent[1].All(b=>b==0)&&sent[2].All(b=>b==0),"pause drops backlog and releases both channels");
        bool failed=false;
        var error=new HidQueue((id,data)=>Task.FromException(new IOException()),()=>failed=true);
        error.Input.Move(1,0);
        Assert(failed,"notification error signalled");
    }
    void ControlChecks(bool ble){
        new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle();
        OpenControl();Spin(150);
        try{
            Assert(!radio.Running&&surface==null&&!arm.IsEnabled,"opening panel does not advertise or forward input");
            Assert(control.FindName("Pad")==null&&arm.ActualWidth>90&&control.ActualHeight<540,"pairing dialog has no trackpad");
            ((TextBlock)control.FindName("Local")).Text="DESKTOP-AIR";
            var el=(Grid)control.Content;
            el.UpdateLayout();
            var bmp=new RenderTargetBitmap((int)el.ActualWidth,(int)el.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(el);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            using(var file=File.Create(Path.Combine(dir,"control.png")))enc.Save(file);
            peerName="Test phone";peer=new HidRadio.Peer{Id="private-device-id"};
            RenderControl();
            Assert(!AirReport().Contains(peerName)&&!AirReport().Contains(peer.Id),"diagnostic excludes bluetooth identity");
            Assert(!peer.Matches(new HidRadio.Peer{Id=peer.Id,Revision=1})&&!peer.Matches(new HidRadio.Peer{Id="other"}),"never reuse approval after resubscription or device change");
            EnterProjection((kind,bytes)=>Task.CompletedTask,true,true);
            Assert(output==null&&surface==null,"never control without a live video window");
            peer=null;peerName=null;
            if(ble){
                CheckBluetooth();
                for(int i=0;i<120&&btPending;i++)Spin(100);
                Assert(radio.Ready&&!radio.Running,"real HID service and report descriptors created without advertising");
                StartControl();
                for(int i=0;i<100&&!radio.Advertising;i++)Spin(100);
                Console.WriteLine("BLE: "+radio.Status);
                Assert(radio.Advertising&&radio.Running,"Windows started real BLE HID advertising");
                Assert(output==null&&surface==null,"advertising alone cannot activate input");
                StopControl();Spin(300);
                Assert(!radio.Running&&radio.Error==null,"stop advertising without error");
                StartControl();
                for(int i=0;i<100&&!radio.Advertising;i++)Spin(100);
                Assert(radio.Advertising,"restart real BLE advertising");
            }
        }finally{CloseControl();Spin(200);}
        Assert(control==null&&output==null&&!radio.Running&&!controlTimer.IsEnabled,"closing panel stops radio and timer");
    }
    NativePoint simulatedCursor;
    bool GetCursorPos(out NativePoint p){p=simulatedCursor;return true;}
    bool SetCursorPos(int x,int y){simulatedCursor=new NativePoint(x,y);return true;}
    void ProjectionChecks(){
        var initial=new NativePoint(415,238);
        simulatedCursor=initial;
        var sent=new List<byte[]>();
        Func<byte,byte[],Task> send=(kind,bytes)=>{sent.Add(bytes);return Task.CompletedTask;};
        Action activate=()=>{
            control.Activate();Spin(90);
            // Tests run offscreen. Simulate foreground ownership without taking focus from desktop apps.
            foreground=()=>surfaceHandle;
            EnterProjection(send,true,true);Spin(160);
            Assert(CanInput()&&!control.IsVisible&&surface.Cursor==Cursors.None,"input follows projection, pairing dialog hidden: "+controlMessage);
        };
        activate();
        NativeRect actual,client;
        Assert(VideoBounds(out client)&&GetWindowRect(surfaceHandle,out actual)&&client.Equals(actual),"input covers client area only");
        Assert(GetWindow(surfaceHandle,4)==air.Window,"input belongs to the receiver HWND");
        Assert(simulatedCursor.Equals(anchor),"cursor centers on video when armed");
        surface.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseMoveEvent});
        Assert(sent.Count==0,"centering never sends a movement");
        simulatedCursor=new NativePoint(anchor.X+7,anchor.Y-3);
        surface.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseMoveEvent});
        Assert(simulatedCursor.Equals(anchor),"mouse move recenters the pointer");
        Assert(sent.Last().SequenceEqual(new byte[]{0,7,253,0}),"relative HID motion from screen coordinates");
        var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.MouseWheelEvent};
        surface.RaiseEvent(wheel);
        Assert(wheel.Handled&&sent.Last()[3]==255,"wheel over projection");
        var down=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.MouseDownEvent};
        surface.RaiseEvent(down);
        Assert(down.Handled&&sent.Last()[0]==1&&surface.IsMouseCaptured,"button down captures drag");
        ForwardMotion(new NativePoint(anchor.X+10,anchor.Y));
        Assert(sent.Last().SequenceEqual(new byte[]{1,10,0,0}),"drag moves with held button");
        var up=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.MouseUpEvent};
        surface.RaiseEvent(up);
        Assert(up.Handled&&sent.Last()[0]==0&&!surface.IsMouseCaptured,"button released over projection");
        var original=bounds;
        Assert(SetWindowPos(air.Window,IntPtr.Zero,-12500,-12100,590,340,0x14),"external receiver accepts resize");
        for(int i=0;i<40&&CanInput();i++){
            Spin(50);
            if(VideoBounds(out client)&&!original.Equals(client)&&GetWindowRect(surfaceHandle,out actual)&&client.Equals(actual))break;
        }
        if(!CanInput())Console.WriteLine("Input interrupted during resize: layer="+(surface!=null)+", visible="+VideoAvailable()+", message="+controlMessage);
        Assert(CanInput()&&VideoBounds(out client)&&!original.Equals(client)&&GetWindowRect(surfaceHandle,out actual)&&client.Equals(actual),"follows move, resize and orientation change");
        var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(surface),Environment.TickCount,Key.A);
        key.RoutedEvent=Keyboard.PreviewKeyDownEvent;surface.RaiseEvent(key);
        Assert(key.Handled&&sent.Last()[2]==4,"typing on projection");
        var esc=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(surface),Environment.TickCount,Key.Escape);
        esc.RoutedEvent=Keyboard.PreviewKeyDownEvent;surface.RaiseEvent(esc);Spin(120);
        Assert(esc.Handled&&output==null&&surface==null&&control.IsVisible&&!follow.IsEnabled&&sent.Last().All(b=>b==0),"Escape restores pairing and releases keys");
        Assert(simulatedCursor.Equals(initial),"Escape returns the PC pointer to its original position");
        activate();
        output.Input.Button(1,true);
        foreground=()=>IntPtr.Zero;Spin(170);
        Assert(output==null&&surface==null&&sent[sent.Count-2].All(b=>b==0),"focus loss releases held mouse");
        activate();
        ShowWindowAsync(air.Window,6);Spin(200);
        Assert(surface==null&&output==null&&!follow.IsEnabled,"minimize pauses forwarding");
        ShowWindowAsync(air.Window,9);Spin(200);
        Assert(surface==null&&output==null,"restore does not resume control");
        activate();
    }
    static int AirChecks(bool live,bool pairing,bool ble){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var w=new Wizard();
        InputChecks();
        w.ControlChecks(ble);
        w.Note("");
        Assert(w.air==null&&!w.airWatch.IsEnabled,"no network listener until manual start");
        Assert(w.win.Title.Contains(DisplayVersion)&&w.Find<TextBlock>("Version").Text==DisplayVersion,"version visible in window and header");
        Assert(w.airAudioBox.IsChecked==true&&w.airSoftwareBox.IsChecked==false,"sound on and automatic decoding");
        Assert(w.airToggle.IsEnabled&&w.airFocus.Visibility==Visibility.Collapsed,"only show window after actual video");
        w.Draw("home");
        Assert(w.Find<ScrollViewer>("ContentScroll").ScrollableHeight==0,"default layout fits without scroll");
        WriteIcon(w.Find<Border>("Logo"));
        w.Draw("compact",680,480);
        w.ToggleAirPin();Assert(w.airPin,"can choose pin before projection");w.ToggleAirPin();
        w.Help(true);w.Draw("help");w.Help(false);
        Assert(w.Find<Grid>("HelpLayer").Visibility==Visibility.Collapsed,"return from help");
        var sim=new AirReceiver(true,false);
        sim.Receive("SSM-DNS _raop._tcp 45000 0");Assert(!sim.Ready,"one service does not indicate ready");
        sim.Receive("SSM-DNS _airplay._tcp 45000 0");Assert(sim.Ready&&sim.Port==45000&&!sim.Streaming,"both services ready without video");
        w.air=sim;w.UpdateAir();w.Draw("waiting");
        Assert(w.airCode.Text.Replace(" ","")==sim.Pin&&!w.AirReport().Contains(sim.Name),"pairing code available locally");
        sim.Receive("client sent PAIR-PIN-START request");Assert(sim.PairRequested&&!sim.Streaming,"no false connection during verification");
        sim.Receive("*** ERROR: Client Authentication Failure (client proof not validated)");
        Assert(sim.PairRejected&&sim.Failure==null,"wrong code permits retry");
        w.UpdateAir();w.Draw("retry");
        Assert(w.airTip.Text.Contains("核对")&&w.AirReport().Contains("验证未通过"),"safe retry instructions and diagnostic");
        w.StopAir();
        var incompatible=new AirReceiver(true,false);
        incompatible.Receive("*** ERROR: Client Authentication Failure (client_proof_len 20 invalid)");
        Assert(incompatible.Failure!=null&&incompatible.Failure.Contains("不兼容"),"distinguish incompatible data from incorrect PIN");
        sim.Receive("Begin streaming to GStreamer video pipeline");Assert(sim.VideoStarted&&!sim.Streaming,"first video packet still awaits actual window");
        Assert(!sim.PairRejected,"streaming clears the retry hint");
        sim.Receive("GStreamer error (audio): test");Assert(sim.AudioIssue&&sim.Failure==null,"audio problem does not disable video");
        sim.Receive("pair-pin-setup (step 3): client authentication failed");Assert(sim.Failure!=null,"pairing failure message");
        var fail=new AirReceiver(true,false);fail.Receive("SSM-DNS _raop._tcp 44000 5");Assert(!fail.Ready&&fail.Failure!=null,"discovery failure");
        var lost=new AirReceiver(false,true);lost.Receive("*** ERROR lost connection with client (network problem?)");Assert(lost.Failure!=null,"network loss message");
        var mock=Process.Start(new ProcessStartInfo(typeof(Wizard).Assembly.Location,
            "--mock-window"){UseShellExecute=false,CreateNoWindow=true});
        try{
            w.air=new AirReceiver(true,false);w.air.AttachMock(mock);
            for(int i=0;i<60&&!w.air.Streaming;i++){Spin(80);w.AirTick();}
            Assert(w.air.Streaming&&w.airFocus.Visibility==Visibility.Visible,"active receiver window recognized");
            w.ToggleAirPin();Assert(IsPinned(w.air.Window),"pin iPhone projection");
            w.ToggleAirPin();Assert(!IsPinned(w.air.Window),"unpin iPhone projection");
            w.OpenControl();w.ProjectionChecks();
            w.ToggleAll();Spin(200);Assert(w.concealed&&!IsWindowVisible(w.air.Window)&&w.control==null&&w.surface==null&&w.output==null,"boss key hides iPhone projection and closes control panel");
            w.ToggleAll();Spin(200);Assert(!w.concealed&&IsWindowVisible(w.air.Window),"boss key restores iPhone projection");
            w.Draw("air-active");
            w.OpenControl();w.control.Activate();Spin(90);
            w.EnterProjection((id,data)=>Task.CompletedTask,true,true);Spin(120);
            Assert(w.CanInput(),"control can resume after restoring receiver");
            mock.CloseMainWindow();Spin(600);w.AirTick();
            Assert(w.air==null&&w.control==null&&w.surface==null&&w.output==null&&!w.follow.IsEnabled,"closing receiver during control cleans up state");
        }finally{w.StopAir();}
        if(live){
            w.CheckBluetooth();
            for(int i=0;i<80&&w.btPending;i++)Spin(100);
            Console.WriteLine(w.btSummary);
            Assert(!w.btPending&&w.btSummary!="未检查","optional Bluetooth preflight completes");
            try{
                w.StartAir();
                for(int i=0;i<400&&w.air!=null&&!w.air.Ready;i++)Spin(100);
                Console.WriteLine("receiver state: "+w.AirState()+" "+w.airFault);
                Assert(w.air!=null&&w.air.Ready&&w.air.Alive,"receiver reports both services ready");
                Assert(w.air.Pin.Length==4&&!w.AirReport().Contains(w.air.Name)&&!w.AirReport().Contains("验证码 "+w.air.Pin),"feedback omits PIN");
                Assert(!w.air.Streaming,"listening does not imply connected");
                Console.WriteLine("READY "+w.air.Name);Console.Out.Flush();
                w.UpdateAir();
                Assert(w.airName.Text==w.air.Name&&w.airCode.Text.Replace(" ","")==w.air.Pin,"name and pairing code shown only in local UI");
                if(pairing){
                    PairCheck(w.air,"wrong");
                    for(int i=0;i<20&&w.air!=null&&!w.air.PairRejected;i++)Spin(100);
                    Assert(w.air!=null&&w.air.PairRejected&&w.air.Alive,"real rejection reaches diagnostics without stopping");
                    PairCheck(w.air,"retry");
                    Assert(w.air!=null&&!w.air.PairRejected&&!w.air.Streaming,"retry clears rejection without claiming video");
                }
                Spin(700);
                // Monitor the original Windows process handle, including asynchronous job teardown.
                using(var receiver=Process.GetProcessById(w.air.Client.Id)){
                    var handle=receiver.Handle;
                    var elapsed=Stopwatch.StartNew();
                    w.StopAir();
                    Assert(w.air==null&&receiver.WaitForExit(5000),"receiver stopped");
                    Console.WriteLine("Receiver exit confirmed after "+elapsed.ElapsedMilliseconds+" ms");
                }
                Assert(w.airCode.Text=="— — — —"&&w.airAudioBox.IsEnabled,"reset PIN and options");
                w.airSound=false;w.airSoftware=true;w.StartAir();
                for(int i=0;i<400&&w.air!=null&&!w.air.Ready;i++)Spin(100);
                Assert(w.air!=null&&w.air.Ready&&w.air.Alive,"reconnect with software decoding and no sound");
                if(pairing)PairCheck(w.air,"restart");
            }finally{w.StopAir();}
        }
        w.win.Close();
        var trayTest=new Wizard();
        Directory.CreateDirectory(AirCache);
        File.WriteAllText(ShortcutFile,"off");
        trayTest.win.WindowStartupLocation=WindowStartupLocation.Manual;
        trayTest.win.ShowActivated=false;trayTest.win.Left=-12000;trayTest.win.Top=-12000;
        trayTest.win.SourceInitialized+=delegate{trayTest.TraySetup();};
        try{
            trayTest.win.Show();Spin(120);
            Assert(trayTest.tray.Visible&&!trayTest.configured,"independent tray and shortcut config");
            Assert(trayTest.ApplyKey(7,118,true,false),"system hotkey registered");
            trayTest.win.Close();Spin(100);
            Assert(!trayTest.win.IsVisible&&trayTest.inTray,"close keeps tray alive");
            trayTest.ShowMain();Spin(100);
            Assert(trayTest.win.IsVisible&&!trayTest.inTray,"restore from tray");
        }finally{trayTest.quit=true;trayTest.win.Close();File.Delete(ShortcutFile);}
        Assert(!trayTest.tray.Visible,"tray disposed on exit");
        return 0;
    }
}

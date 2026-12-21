using System;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Diagnostics;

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
    static int AirChecks(bool live,bool pairing){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var w=new Wizard();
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
            w.ToggleAll();Spin(200);Assert(w.concealed&&!IsWindowVisible(w.air.Window),"boss key hides iPhone projection");
            w.ToggleAll();Spin(200);Assert(!w.concealed&&IsWindowVisible(w.air.Window),"boss key restores iPhone projection");
            w.Draw("air-active");
            mock.CloseMainWindow();Spin(600);w.AirTick();
            Assert(w.air==null,"closing receiver window cleans up state");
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
                int pid=w.air.Client.Id;
                if(pairing){
                    PairCheck(w.air,"wrong");
                    for(int i=0;i<20&&w.air!=null&&!w.air.PairRejected;i++)Spin(100);
                    Assert(w.air!=null&&w.air.PairRejected&&w.air.Alive,"real rejection reaches diagnostics without stopping");
                    PairCheck(w.air,"retry");
                    Assert(w.air!=null&&!w.air.PairRejected&&!w.air.Streaming,"retry clears rejection without claiming video");
                }
                Spin(700);
                w.StopAir();Spin(400);
                Assert(w.air==null&&!Process.GetProcessesByName("uxplay").Any(q=>q.Id==pid),"receiver stopped");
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

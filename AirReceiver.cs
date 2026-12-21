using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

// Only owns the independently launched AirPlay receiver.
internal sealed class AirReceiver : IDisposable {
    public readonly string Name,Pin;
    public Process Client {get;private set;}
    public bool Ready {get;private set;}
    public bool Streaming {get;private set;}
    public double FrameAspect {get;private set;}
    public bool VideoStarted {get;private set;}
    public bool AudioIssue {get;private set;}
    public bool PairRequested {get;private set;}
    public bool PairRejected {get;private set;}
    public int Port {get;private set;}
    public string Failure {get;private set;}
    public readonly bool Sound,Software;
    public bool Alive {get{return Client!=null&&!Client.HasExited;}}
    public DateTime Launched;
    bool raop,mirror;
    public IntPtr Window;
    SafeFileHandle job;
    public AirReceiver(bool sound,bool software){
        Sound=sound;Software=software;
        var bytes=new byte[8];
        using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
        Pin=(1000+BitConverter.ToUInt32(bytes,0)%9000).ToString();
        Name="SuiShouAir-"+BitConverter.ToString(bytes,4,2).Replace("-","");
    }
    static string Hash(Stream file){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
    }
    static Stream Archive(){
#if TEST
        return File.OpenRead(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"air-pin.zip"));
#else
        return typeof(AirReceiver).Assembly.GetManifestResourceStream("air.zip");
#endif
    }
    public static string Prepare(string cache){
        string root=Path.Combine(cache,"AirPlay-1.73.7-103-pin1-frame1");
        string bin=Path.Combine(root,"bin");
        using(var file=Archive()){
            if(file==null||Hash(file)!=ReceiverBuild.ArchiveHash)throw new InvalidDataException("接收组件校验失败，请重新解压完整测试包。");
            file.Position=0;
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                foreach(var entry in zip.Entries){
                    if(entry.Name=="")continue;
                    // Extract only the pinned archive. Never use paths from a phone.
                    string dest=Path.GetFullPath(Path.Combine(root,entry.FullName));
                    if(!dest.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                    using(var data=entry.Open())Install(data,dest,entry.Length);
                }
            }
        }
        using(var dns=typeof(AirReceiver).Assembly.GetManifestResourceStream("air-dnssd.dll"))Install(dns,Path.Combine(bin,"dnssd.dll"),dns.Length);
        return bin;
    }
    static void Install(Stream data,string path,long length){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if(File.Exists(path)&&new FileInfo(path).Length==length){
            using(var existing=File.OpenRead(path)){
                // Zip entry streams do not seek. Buffer one file at a time.
                using(var buffer=new MemoryStream()){
                    data.CopyTo(buffer);buffer.Position=0;
                    if(Hash(existing)==Hash(buffer))return;
                    buffer.Position=0;existing.Close();Write(buffer,path);return;
                }
            }
        }
        Write(data,path);
    }
    static void Write(Stream input,string path){
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var target=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))input.CopyTo(target);
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    // Close the private job on exit (also covers abnormal termination and plugin scanner).
    [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle CreateJobObject(IntPtr attr,string name);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(SafeFileHandle h,IntPtr process);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(SafeFileHandle h,int type,byte[] info,int length);
    public void Launch(string bin,Action<string> line){
        string root=Path.GetDirectoryName(bin);
        var start=new ProcessStartInfo(Path.Combine(bin,"uxplay.exe"),
            "-n "+Name+" -nh -m -pin "+Pin+" -vs d3d11videosink -reset 12"+(Sound?"":" -as 0")+(Software?" -avdec":"")){
            WorkingDirectory=bin,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardError=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        var env=start.EnvironmentVariables;
        env.Remove("UXPLAYRC");env["XDG_CONFIG_HOMEDIR"]=root;
        env["GST_REGISTRY"]=Path.Combine(root,"registry.bin");
        env["GST_PLUGIN_SYSTEM_PATH_1_0"]=Path.Combine(root,@"lib\gstreamer-1.0");
        env["GST_PLUGIN_SCANNER_1_0"]=Path.Combine(root,@"libexec\gstreamer-1.0\gst-plugin-scanner.exe");
        env.Remove("GST_PLUGIN_PATH");env.Remove("GST_PLUGIN_PATH_1_0");
        job=CreateJobObject(IntPtr.Zero,null);
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on Win64, BasicLimitInformation.LimitFlags.
        var limits=new byte[144];limits[17]=0x20;
        if(job.IsInvalid||!SetInformationJobObject(job,9,limits,limits.Length))throw new IOException("无法创建接收会话。");
        var p=new Process{StartInfo=start};
        DataReceivedEventHandler read=delegate(object sender,DataReceivedEventArgs e){
            if(e.Data!=null&&e.Data.Length<1024&&Relevant(e.Data))line(e.Data);
        };
        p.OutputDataReceived+=read;p.ErrorDataReceived+=read;
        if(!p.Start())throw new IOException("无法启动接收组件。");
        Client=p;Launched=DateTime.UtcNow;
        if(!AssignProcessToJobObject(job,p.Handle))throw new IOException("接收进程无法独立管理，请关闭其他实例后重试。");
        p.BeginErrorReadLine();p.BeginOutputReadLine();
    }
    static bool Relevant(string s){
        return s.StartsWith("SSM-FRAME ")||s.StartsWith("SSM-DNS ")||s.Contains("PAIR-PIN-START")||s.Contains("Begin streaming to GStreamer video")||
            s.Contains("lost connection with client")||s.Contains("GStreamer error")||s.Contains("End-Of-Stream (video)")||
            s.Contains("dnssd_register_")||s.Contains("Client Authentication Failure")||PairError(s);
    }
    static bool PairError(string s){
        return s.Contains("authentication failed")||s.Contains("pin failed")||s.Contains("incorrect PIN")||
            s.Contains("failed to create user")||s.Contains("Incorrect pair-verify signature");
    }
    public void Receive(string s){
        if(s.StartsWith("SSM-FRAME ")){
            FrameAspect=0;
            var parts=s.Split(' ');
            int w,h,n,d;
            if(parts.Length==5&&int.TryParse(parts[1],out w)&&int.TryParse(parts[2],out h)&&
               int.TryParse(parts[3],out n)&&int.TryParse(parts[4],out d)&&
               w>=16&&w<=32768&&h>=16&&h<=32768&&n>0&&d>0){
                double ratio=((double)w*n)/((double)h*d);
                if(ratio>=0.1&&ratio<=10)FrameAspect=ratio;
            }
        }else if(s.StartsWith("SSM-DNS ")){
            var m=Regex.Match(s,@"^SSM-DNS _(airplay|raop)\._tcp (\d+) 0$");
            if(!m.Success){Failure="局域网发现服务未能注册。请检查 Windows 网络、DNS 客户端和组播设置，再重试。";return;}
            if(m.Groups[1].Value=="airplay"){mirror=true;Port=int.Parse(m.Groups[2].Value);}else raop=true;
            Ready=raop&&mirror;
        }else if(s.Contains("dnssd_register_"))Failure="无法广播接收名称。请检查当前网络能否使用局域网设备发现。";
        else if(s.Contains("PAIR-PIN-START")){PairRequested=true;PairRejected=false;}
        else if(s.Contains("Client Authentication Failure (client_proof_len"))Failure="配对数据格式不兼容。请复制诊断信息并反馈手机型号和系统版本。";
        else if(s.Contains("Client Authentication Failure"))PairRejected=true;
        else if(s.Contains("Begin streaming to GStreamer video")){VideoStarted=true;PairRejected=false;}
        else if(s.Contains("GStreamer error (audio)"))AudioIssue=true;
        else if(s.Contains("GStreamer error (video)")&&!s.Contains("Output window was closed"))Failure="画面解码失败。请勾选「软件解码」后重试，并先用照片测试。";
        else if(s.Contains("lost connection with client"))Failure="与手机的连接已中断，请检查 Wi-Fi 后重新开始接收。";
        else if(PairError(s))Failure="配对未通过。重新开始接收后，请使用新验证码。";
        else if(s.Contains("End-Of-Stream (video)")||s.Contains("Output window was closed"))Ended=true;
    }
    public bool Ended;
#if TEST
    public void AttachMock(Process p){
        Client=p;Launched=DateTime.UtcNow;
        Receive("SSM-DNS _raop._tcp 45000 0");
        Receive("SSM-DNS _airplay._tcp 45000 0");
        Receive("Begin streaming to GStreamer video pipeline");
    }
#endif
    public void SetWindow(IntPtr h){Window=h;Streaming=h!=IntPtr.Zero;}
    public void Dispose(){
        if(job!=null){job.Dispose();job=null;}
        var p=Client;Client=null;
        if(p!=null){
            try{if(!p.HasExited&&!p.WaitForExit(300)){p.Kill();p.WaitForExit(800);}}
            catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            p.Dispose();
        }
        Window=IntPtr.Zero;Streaming=Ready=false;
    }
}

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

internal partial class Wizard {
    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint {
        public int X,Y;
        public NativePoint(int x,int y){X=x;Y=y;}
    }
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr hwnd,out NativeRect bounds);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hwnd,out NativeRect bounds);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr hwnd,ref NativePoint point);
#if !TEST
    [DllImport("user32.dll")]static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")]static extern bool SetCursorPos(int x,int y);
#endif

    // UxPlay owns the video HWND. Cover only its client area while explicitly armed.
    // The thin frame and hint are local and never change the mirrored stream.
    Window surface;
    IntPtr surfaceHandle,videoHandle;
    NativeRect bounds;
    NativePoint anchor,returnPoint;
    bool absoluteMode;
    NativePoint lastDrag;
    double dragAspect;
    bool canRestore,mouseChannel,keyChannel,positioning;
    byte dragging;
    readonly DispatcherTimer follow=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
    bool VideoAvailable(){
        return !closed&&!quit&&!concealed&&!inTray&&air!=null&&air.Streaming&&air.Alive&&
            Belongs(air.Window,air.Client.Id)&&IsWindowVisible(air.Window)&&!IsIconic(air.Window);
    }
    bool VideoBounds(out NativeRect rect){
        rect=new NativeRect();
        var origin=new NativePoint();
        if(!VideoAvailable()||air.Window!=videoHandle||!GetClientRect(videoHandle,out rect)||
           !ClientToScreen(videoHandle,ref origin)||rect.Right<48||rect.Bottom<48)return false;
        rect.Left=origin.X;rect.Top=origin.Y;rect.Right+=origin.X;rect.Bottom+=origin.Y;
        return true;
    }
    bool FollowVideo(){
        NativeRect rect,actual;
        if(surfaceHandle==IntPtr.Zero||!VideoBounds(out rect)||!GetWindowRect(surfaceHandle,out actual))return false;
        if(rect.Equals(bounds)&&rect.Equals(actual))return true;
        positioning=true;
        try{
            if(!SetWindowPos(surfaceHandle,IntPtr.Zero,rect.Left,rect.Top,
                rect.Right-rect.Left,rect.Bottom-rect.Top,0x14))return false; // no activation or z-order change
            bounds=rect;
            var screen=System.Windows.Forms.Screen.FromHandle(videoHandle).Bounds;
            int left=Math.Max(rect.Left,screen.Left),right=Math.Min(rect.Right,screen.Right);
            int top=Math.Max(rect.Top,screen.Top),bottom=Math.Min(rect.Bottom,screen.Bottom);
#if TEST
            // The regression receiver lives offscreen and never moves the user's cursor.
            left=rect.Left;right=rect.Right;top=rect.Top;bottom=rect.Bottom;
#endif
            if(right-left<32||bottom-top<32)return false;
            anchor=new NativePoint((left+right)/2,(top+bottom)/2);
            if(mouseChannel&&!absoluteMode&&output!=null&&!CenterPointer())return false;
            return true;
        }finally{positioning=false;}
    }
    bool CenterPointer(){
        return ForegroundSurface()&&SetCursorPos(anchor.X,anchor.Y);
    }
    Func<IntPtr> foreground=GetForegroundWindow;
    bool ForegroundSurface(){
        return surface!=null&&surface.IsActive&&foreground()==surfaceHandle;
    }
    bool CanInput(){
        return output!=null&&!positioning&&ForegroundSurface()&&surface.IsKeyboardFocusWithin&&
            VideoAvailable()&&videoHandle==air.Window;
    }
    void ProjectionTick(){
        if(!CanInput()||!FollowVideo()){PauseInput();return;}
        if(absoluteMode&&(air.FrameAspect==0||(dragging!=0&&dragAspect!=air.FrameAspect))){
            controlMessage="投屏尺寸已变化，请重新进入控制。";PauseInput();
        }
    }
    void EnterProjection(Func<byte,byte[],Task> send,bool mouse,bool keyboard,bool absolute){
        if(output!=null||surface!=null||control==null||!VideoAvailable()||(!mouse&&!keyboard))return;
        if(absolute&&mouse&&air.FrameAspect==0)return;
        absoluteMode=mouse&&absolute;
        controlMessage=null;
        mouseChannel=mouse;keyChannel=keyboard;videoHandle=air.Window;
        canRestore=mouse&&!absoluteMode&&GetCursorPos(out returnPoint);
        var layer=new Window{
            Title="随手投屏 Air · 反控中",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,AllowsTransparency=true,WindowStartupLocation=WindowStartupLocation.Manual,
            Background=C("01000000"),Width=100,Height=80,Left=-16000,Top=-16000,
            Cursor=mouse&&!absoluteMode?Cursors.None:Cursors.Arrow,Focusable=true,FontFamily=win.FontFamily
        };
        surface=layer;
        InputMethod.SetIsInputMethodEnabled(layer,false);
        var hint=Txt((!mouse?"键盘":absoluteMode?"绝对定位":"相对定位")+"   ·   Esc 暂停",12,"FFFFFF",true);
        var badge=new Border{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,
            Background=C("DA096C60"),Padding=new Thickness(10,3,10,4),CornerRadius=new CornerRadius(0,0,7,7),Child=hint};
        layer.Content=new Border{BorderBrush=C("C429C69E"),BorderThickness=new Thickness(2),Child=badge};
        layer.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;PauseInput(true);}
            else HandleKey(e,true);
        };
        layer.PreviewKeyUp+=(s,e)=>HandleKey(e,false);
        layer.MouseMove+=delegate{
            if(!mouseChannel||!CanInput())return;
            NativePoint p;
            if(!GetCursorPos(out p)){PauseInput();return;}
            ForwardMotion(p);
        };
        layer.MouseDown+=(s,e)=>HandleButton(e,true);
        layer.MouseUp+=(s,e)=>HandleButton(e,false);
        layer.MouseWheel+=(s,e)=>{
            if(!CanInput()||!mouseChannel)return;
            if(absoluteMode){
                NativePoint p;
                if(dragging!=0||!GetCursorPos(out p)||!Aim(p))return;
            }
            e.Handled=true;output.Input.Scroll(e.Delta);
        };
        layer.LostMouseCapture+=delegate{if(surface==layer&&dragging!=0)PauseInput();};
        layer.Deactivated+=delegate{if(surface==layer&&output!=null)PauseInput();};
        layer.Closed+=delegate{if(surface==layer){surface=null;PauseInput();}};
        try{
            // Raise the video above the main window without moving keyboard focus to UxPlay.
            if(!SetWindowPos(videoHandle,IntPtr.Zero,0,0,0,0,0x13)){
                controlMessage="请先恢复投屏窗口后重试。";PauseInput();return;
            }
            var helper=new WindowInteropHelper(layer){Owner=videoHandle};
            surfaceHandle=helper.EnsureHandle();
            layer.Show();
            control.Hide();
            layer.Activate();layer.Focus();
            if(!ForegroundSurface()||!layer.IsKeyboardFocusWithin||!FollowVideo()||(mouse&&!absoluteMode&&!CenterPointer())){
                controlMessage="无法接管画面，请恢复投屏窗口后重试。";PauseInput(true);return;
            }
            output=new HidQueue(send,delegate{
                controlMessage="发送失败，已暂停。请检查手机蓝牙连接。";PauseInput();
            });
            follow.Start();
            RenderControl();
        }catch(Exception){
            controlMessage="无法接管画面，请恢复投屏窗口后重试。";PauseInput(true);
        }
    }
    // Mirror the aspect-preserving fit of the video sink. Work entirely in screen
    // coordinates so a resized window or a monitor left of the origin is valid.
    static bool MapPoint(NativeRect rect,double aspect,NativePoint p,out NativePoint target){
        target=new NativePoint();
        int w=rect.Right-rect.Left,h=rect.Bottom-rect.Top;
        if(!(aspect>0)||w<2||h<2)return false;
        int width=w,height=h;
        if(w>h*aspect)width=(int)Math.Round(h*aspect);
        else height=(int)Math.Round(w/aspect);
        int x=p.X-rect.Left-(w-width)/2,y=p.Y-rect.Top-(h-height)/2;
        if(width<2||height<2||x<0||y<0||x>=width||y>=height)return false;
        target=new NativePoint((int)Math.Round((double)x*HidInput.Maximum/(width-1)),
            (int)Math.Round((double)y*HidInput.Maximum/(height-1)));
        return true;
    }
    bool TargetAt(NativePoint point,out NativePoint target){
        target=new NativePoint();
        NativeRect current;
        return VideoBounds(out current)&&current.Equals(bounds)&&MapPoint(bounds,air.FrameAspect,point,out target);
    }
    bool Aim(NativePoint point){
        NativePoint target;
        if(!TargetAt(point,out target))return false;
        output.Input.Point(target.X,target.Y);
        return CanInput();
    }
    void ForwardMotion(NativePoint point){
        if(!CanInput()||!mouseChannel)return;
        if(absoluteMode){
            if(dragging==0){Aim(point);return;}
            // Keep the held button and drag motion on the same relative mouse report.
            NativePoint target;
            if(air.FrameAspect!=dragAspect||!TargetAt(point,out target)){PauseInput();return;}
            output.Input.Move(point.X-lastDrag.X,point.Y-lastDrag.Y);
            lastDrag=point;
            return;
        }
        int dx=point.X-anchor.X,dy=point.Y-anchor.Y;
        if(dx==0&&dy==0)return;
        NativeRect current;
        if(!VideoBounds(out current)||!current.Equals(bounds))return;
        if(!CenterPointer()){PauseInput();return;}
        output.Input.Move(dx,dy);
    }
    void HandleKey(KeyEventArgs e,bool down){
        if(!CanInput()||!keyChannel)return;
        if(down&&(Keyboard.Modifiers&(ModifierKeys.Alt|ModifierKeys.Windows))!=0)return;
        if(down&&e.IsRepeat){e.Handled=true;return;}
        e.Handled=output.Input.Type(e.Key,down);
    }
    void HandleButton(MouseButtonEventArgs e,bool down){
        if(!CanInput()||!mouseChannel)return;
        byte bit=(byte)(e.ChangedButton==MouseButton.Left?1:e.ChangedButton==MouseButton.Right?2:e.ChangedButton==MouseButton.Middle?4:0);
        if(bit==0)return;
        var layer=surface;
        if(down){
            if(absoluteMode&&dragging==0){
                NativePoint p;
                if(!GetCursorPos(out p)||!Aim(p))return;
                lastDrag=p;dragAspect=air.FrameAspect;
            }
            // WPF can synthesize MouseMove during capture. Do not send a second target.
            positioning=true;
            try{if(!layer.CaptureMouse())return;}
            finally{positioning=false;}
            if(!CanInput()){if(layer.IsMouseCaptured)layer.ReleaseMouseCapture();return;}
            dragging|=bit;
        }else{
            if((dragging&bit)==0)return;
            dragging&=(byte)~bit;
        }
        e.Handled=true;
        output.Input.Button(bit,down);
        if(dragging==0&&layer.IsMouseCaptured)layer.ReleaseMouseCapture();
    }
    void PauseInput(bool resumePanel=false){
        if(output==null&&surface==null&&videoHandle==IntPtr.Zero)return;
        var queue=output;output=null;
        var layer=surface;
        bool restore=canRestore&&resumePanel&&ForegroundSurface();
        surface=null;surfaceHandle=videoHandle=IntPtr.Zero;bounds=new NativeRect();
        follow.Stop();dragging=0;mouseChannel=keyChannel=canRestore=absoluteMode=false;
        if(queue!=null)releasing=queue.Release();
        if(layer!=null){
            if(layer.IsMouseCaptured)layer.ReleaseMouseCapture();
            // Deactivation and close can themselves originate inside WPF's native window procedure.
            layer.Dispatcher.BeginInvoke((Action)delegate{
                if(new WindowInteropHelper(layer).Handle!=IntPtr.Zero)layer.Close();
            });
        }
        if(restore)SetCursorPos(returnPoint.X,returnPoint.Y);
        if(!stopping&&!closed&&!quit&&control!=null&&!control.IsVisible){
            control.ShowActivated=resumePanel;
            control.Show();
            if(resumePanel)control.Activate();
        }
        RenderControl();
    }
}

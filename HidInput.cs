using System;
using System.Collections.Generic;
using System.Windows.Input;

// Report protocol only. Report IDs live in the GATT Report Reference descriptors,
// not in the notification payload. Mouse: buttons, dx, dy, wheel. Keyboard: 6KRO.
internal sealed class HidInput {
    internal const byte MouseId=1,KeyboardId=2,AbsoluteId=3;
    internal const int Maximum=32767;
    internal static readonly byte[] Map={
        0x05,1,0x09,2,0xA1,1,0x85,MouseId,0x09,1,0xA1,0,
        0x05,9,0x19,1,0x29,3,0x15,0,0x25,1,0x95,3,0x75,1,0x81,2,
        0x95,1,0x75,5,0x81,3,
        0x05,1,0x09,0x30,0x09,0x31,0x09,0x38,0x15,0x81,0x25,0x7F,
        0x75,8,0x95,3,0x81,6,0xC0,0xC0,
        0x05,1,0x09,6,0xA1,1,0x85,KeyboardId,
        0x05,7,0x19,0xE0,0x29,0xE7,0x15,0,0x25,1,0x75,1,0x95,8,0x81,2,
        0x95,1,0x75,8,0x81,3,
        0x95,5,0x75,1,0x05,8,0x19,1,0x29,5,0x91,2,
        0x95,1,0x75,3,0x91,3,
        0x95,6,0x75,8,0x15,0,0x25,0x65,0x05,7,0x19,0,0x29,0x65,0x81,0,0xC0,
        // Absolute pointer. Button transitions and wheel still use MouseId.
        0x05,1,0x09,2,0xA1,1,0x85,AbsoluteId,0x09,1,0xA1,0,
        0x05,9,0x19,1,0x29,3,0x15,0,0x25,1,0x95,3,0x75,1,0x81,2,
        0x95,1,0x75,5,0x81,3,
        0x05,1,0x09,0x30,0x09,0x31,0x16,0,0,0x26,0xFF,0x7F,
        0x75,16,0x95,2,0x81,2,0xC0,0xC0
    };
    readonly List<byte> keys=new List<byte>();
    byte modifiers,buttons;
    int wheel;
    readonly Action<byte,byte[]> emit;
    public HidInput(Action<byte,byte[]> send){emit=send;}
    static byte Usage(Key key){
        if(key>=Key.A&&key<=Key.Z)return (byte)(4+key-Key.A);
        if(key>=Key.D1&&key<=Key.D9)return (byte)(30+key-Key.D1);
        switch(key){
            case Key.D0:return 39; case Key.Enter:return 40;
            case Key.Back:return 42; case Key.Tab:return 43; case Key.Space:return 44;
            case Key.OemMinus:return 45; case Key.OemPlus:return 46;
            case Key.OemOpenBrackets:return 47; case Key.OemCloseBrackets:return 48;
            case Key.OemPipe:return 49; case Key.OemSemicolon:return 51;
            case Key.OemQuotes:return 52; case Key.OemTilde:return 53;
            case Key.OemComma:return 54; case Key.OemPeriod:return 55; case Key.OemQuestion:return 56;
            case Key.Delete:return 76; case Key.Right:return 79; case Key.Left:return 80;
            case Key.Down:return 81; case Key.Up:return 82;
            case Key.LeftCtrl:return 224; case Key.LeftShift:return 225;
            case Key.RightCtrl:return 228; case Key.RightShift:return 229;
            default:return 0;
        }
    }
    public bool Type(Key key,bool down){
        byte code=Usage(key);
        if(code==0)return false;
        if(code>=224){
            byte mask=(byte)(1<<(code-224));
            if(((modifiers&mask)!=0)==down)return true;
            modifiers=(byte)(down?modifiers|mask:modifiers&~mask);
        }else if(down){
            if(keys.Count==6||keys.Contains(code))return true;
            keys.Add(code);
        }else if(!keys.Remove(code))return true;
        byte[] report=new byte[8];report[0]=modifiers;keys.CopyTo(report,2);
        emit(KeyboardId,report);return true;
    }
    static byte Delta(int v){return unchecked((byte)Math.Max(-127,Math.Min(127,v)));}
    public void Point(int x,int y){
        if(x<0||x>Maximum||y<0||y>Maximum)throw new ArgumentOutOfRangeException();
        emit(AbsoluteId,new byte[]{0,(byte)x,(byte)(x>>8),(byte)y,(byte)(y>>8)});
    }
    public void Move(int x,int y){
        if(x!=0||y!=0)emit(MouseId,new byte[]{buttons,Delta(x),Delta(y),0});
    }
    public void Scroll(int delta){
        wheel+=delta;
        if(wheel/120!=0){emit(MouseId,new byte[]{buttons,0,0,Delta(wheel/120)});wheel%=120;}
    }
    public void Button(byte mask,bool down){
        buttons=(byte)(down?buttons|mask:buttons&~mask);
        emit(MouseId,new byte[]{buttons,0,0,0});
    }
    public void Reset(){
        keys.Clear();modifiers=buttons=0;wheel=0;
        emit(MouseId,new byte[4]);emit(KeyboardId,new byte[8]);
    }
}

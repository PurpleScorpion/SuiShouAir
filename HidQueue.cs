using System;
using System.Collections.Generic;
using System.Threading.Tasks;

// UI dispatcher owns this queue. Serialize notifications, never merge button or key transitions.
internal sealed class HidQueue {
    sealed class Packet {
        public byte Kind;
        public byte[] Bytes;
        public bool Motion {get{return Kind==HidInput.MouseId&&Bytes[3]==0&&(Bytes[1]!=0||Bytes[2]!=0);}}
    }
    readonly Queue<Packet> pending=new Queue<Packet>();
    readonly Func<byte,byte[],Task> send;
    readonly Action failed;
    Packet tail;
    bool running,accept=true;
    Task drain=Task.CompletedTask;
    public readonly HidInput Input;
    public HidQueue(Func<byte,byte[],Task> send,Action failed){
        this.send=send;this.failed=failed;
        Input=new HidInput(Enqueue);
    }
    void Enqueue(byte kind,byte[] bytes){
        if(!accept)return;
        var p=new Packet{Kind=kind,Bytes=bytes};
        // A new hover supersedes the last one, but never cross a press, release or wheel.
        if(tail!=null&&tail.Kind==HidInput.AbsoluteId&&kind==HidInput.AbsoluteId){
            tail.Bytes=bytes;return;
        }
        if(tail!=null&&tail.Motion&&p.Motion&&tail.Bytes[0]==bytes[0]){
            int x=unchecked((sbyte)tail.Bytes[1]+(sbyte)bytes[1]);
            int y=unchecked((sbyte)tail.Bytes[2]+(sbyte)bytes[2]);
            if(Math.Abs(x)<=127&&Math.Abs(y)<=127){
                tail.Bytes[1]=unchecked((byte)x);tail.Bytes[2]=unchecked((byte)y);
                return;
            }
        }
        if(pending.Count>=40){failed();return;}
        pending.Enqueue(p);tail=p;
        if(!running)drain=Drain();
    }
    async Task Drain(){
        running=true;
        try{
            while(pending.Count!=0){
                var p=pending.Dequeue();
                if(pending.Count==0)tail=null;
                try{await send(p.Kind,p.Bytes);}
                catch(Exception){
                    if(accept)failed();
                }
            }
        }finally{running=false;}
    }
    public Task Release(){
        if(accept){
            pending.Clear();tail=null;
            accept=false;
            pending.Enqueue(new Packet{Kind=HidInput.MouseId,Bytes=new byte[4]});
            pending.Enqueue(new Packet{Kind=HidInput.KeyboardId,Bytes=new byte[8]});
            if(!running)drain=Drain();
        }
        return drain;
    }
}

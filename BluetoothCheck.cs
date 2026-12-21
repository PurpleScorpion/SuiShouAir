using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

internal sealed class HidRadio {
    static Task<T> Result<T>(IAsyncOperation<T> op){
        var task=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        op.Completed=(sender,status)=>{
            try{task.TrySetResult(sender.GetResults());}
            catch(Exception e){task.TrySetException(e);}
        };
        return task.Task;
    }
    static IBuffer Buffer(byte[] bytes,int offset=0){
        using(var writer=new DataWriter()){
            writer.WriteBytes(offset==0?bytes:bytes.Skip(offset).ToArray());
            return writer.DetachBuffer();
        }
    }
    GattServiceProvider hid,battery;
    GattLocalCharacteristic mouse,keyboard,absolute;
    volatile byte leds;
    volatile string suspended;
    int revision;
    void SubscriptionChanged(GattLocalCharacteristic ch,object args){
        System.Threading.Interlocked.Increment(ref revision);
    }
    public bool Running { get; private set; }
    public string Stage {get;private set;}
    public string Error {get;private set;}
    public bool Ready {get{return mouse!=null&&keyboard!=null&&absolute!=null&&Stage=="就绪";}}
    public bool Advertising {get{
        if(!Running)return false;
        var status=hid.AdvertisementStatus;
        return status==GattServiceProviderAdvertisementStatus.Started||
               status==GattServiceProviderAdvertisementStatus.StartedWithoutAllAdvertisementData;
    }}
    public string Status {
        get{
            if(!Running)return "已关闭";
            switch(hid.AdvertisementStatus){
                case GattServiceProviderAdvertisementStatus.Aborted:return "广播失败，请检查蓝牙及驱动";
                case GattServiceProviderAdvertisementStatus.StartedWithoutAllAdvertisementData:return "广播数据受限，若搜不到请关闭其他蓝牙广播";
                case GattServiceProviderAdvertisementStatus.Started:return "正在广播，等待手机连接";
                default:return "正在启动蓝牙广播";
            }
        }
    }
    static Guid Uuid(int shortId){return new Guid(shortId.ToString("x8")+"-0000-1000-8000-00805f9b34fb");}
    const GattCharacteristicProperties Read=GattCharacteristicProperties.Read;
    const GattCharacteristicProperties Notify=GattCharacteristicProperties.Notify;
    const GattCharacteristicProperties Write=GattCharacteristicProperties.WriteWithoutResponse;

    async Task<GattLocalCharacteristic> Add(int uuid,GattCharacteristicProperties props,byte[] value,byte id=0,byte type=1){
        Stage="特征 "+uuid.ToString("X4");
        var settings=new GattLocalCharacteristicParameters{
            CharacteristicProperties=props,ReadProtectionLevel=GattProtectionLevel.EncryptionRequired,
            WriteProtectionLevel=GattProtectionLevel.EncryptionRequired
        };
        if(value!=null)settings.StaticValue=Buffer(value);
        var result=await Result(hid.Service.CreateCharacteristicAsync(Uuid(uuid),settings));
        if(result.Error!=BluetoothError.Success)throw new InvalidOperationException(result.Error.ToString());
        var ch=result.Characteristic;
        if(id!=0){
            Stage="报告引用";
            var descriptor=await Result(ch.CreateDescriptorAsync(Uuid(0x2908),new GattLocalDescriptorParameters{
                ReadProtectionLevel=GattProtectionLevel.EncryptionRequired,StaticValue=Buffer(new byte[]{id,type})
            }));
            if(descriptor.Error!=BluetoothError.Success)throw new InvalidOperationException(descriptor.Error.ToString());
        }
        return ch;
    }
    // Return neutral input on reads. Only targeted notifications carry actual input.
    static async void ReadValue(GattReadRequestedEventArgs args,byte[] value){
        var deferral=args.GetDeferral();
        try{
            var request=await Result(args.GetRequestAsync());
            if(request==null)return;
            if(request.Offset>value.Length)request.RespondWithProtocolError(7);
            else request.RespondWithValue(Buffer(value,(int)request.Offset));
        }catch(Exception){/* The peer can disconnect while the request is pending. */}
        finally{deferral.Complete();}
    }
    async void WriteValue(GattLocalCharacteristic ch,GattWriteRequestedEventArgs args){
        var deferral=args.GetDeferral();
        try{
            var request=await Result(args.GetRequestAsync());
            if(request==null)return;
            bool response=request.Option==GattWriteOption.WriteWithResponse;
            if(request.Offset!=0||request.Value.Length!=1){
                if(response)request.RespondWithProtocolError(13);
                return;
            }
            byte value;
            using(var reader=DataReader.FromBuffer(request.Value))value=reader.ReadByte();
            if(ch.Uuid==Uuid(0x2a4d))leds=value;
            else if(value<=1){
                string id=args.Session.DeviceId.Id;
                if(value==0)suspended=id;
                else if(suspended==id)suspended=null;
                System.Threading.Interlocked.Increment(ref revision);
            }
            if(response)request.Respond();
        }catch(Exception){/* Disconnected. */}
        finally{deferral.Complete();}
    }
    async Task CreateBattery(){
        var result=await Result(GattServiceProvider.CreateAsync(Uuid(0x180f)));
        if(result.Error!=BluetoothError.Success)return;
        var level=await Result(result.ServiceProvider.Service.CreateCharacteristicAsync(Uuid(0x2a19),
            new GattLocalCharacteristicParameters{CharacteristicProperties=Read,ReadProtectionLevel=GattProtectionLevel.EncryptionRequired}));
        if(level.Error!=BluetoothError.Success)return;
        level.Characteristic.ReadRequested+=(ch,args)=>{
            float p=System.Windows.Forms.SystemInformation.PowerStatus.BatteryLifePercent;
            ReadValue(args,new byte[]{(byte)(p<0||p>1?100:Math.Round(p*100))});
        };
        battery=result.ServiceProvider;
    }
    public async Task<bool> Prepare(){
        if(Ready)return true;
        Error=null;
        try{
            Stage="蓝牙适配器";
            var adapter=await Result(BluetoothAdapter.GetDefaultAsync());
            if(adapter==null||!adapter.IsLowEnergySupported||!adapter.IsPeripheralRoleSupported){
                Error="未检测到支持 BLE 外设模式的蓝牙适配器。";return false;
            }
            Stage="HID 服务";
            var result=await Result(GattServiceProvider.CreateAsync(Uuid(0x1812)));
            if(result.Error!=BluetoothError.Success)throw new InvalidOperationException(result.Error.ToString());
            hid=result.ServiceProvider;
            await Add(0x2a4a,Read,new byte[]{0x11,0x01,0,2});
            await Add(0x2a4b,Read,HidInput.Map);
            var control=await Add(0x2a4c,Write,null);
            control.WriteRequested+=WriteValue;
            mouse=await Add(0x2a4d,Read|Notify,null,HidInput.MouseId);
            mouse.ReadRequested+=(ch,args)=>ReadValue(args,new byte[4]);
            mouse.SubscribedClientsChanged+=SubscriptionChanged;
            keyboard=await Add(0x2a4d,Read|Notify,null,HidInput.KeyboardId);
            keyboard.ReadRequested+=(ch,args)=>ReadValue(args,new byte[8]);
            keyboard.SubscribedClientsChanged+=SubscriptionChanged;
            var output=await Add(0x2a4d,Read|Write|GattCharacteristicProperties.Write,null,HidInput.KeyboardId,2);
            output.ReadRequested+=(ch,args)=>ReadValue(args,new byte[]{leds});
            output.WriteRequested+=WriteValue;
            absolute=await Add(0x2a4d,Read|Notify,null,HidInput.AbsoluteId);
            absolute.ReadRequested+=(ch,args)=>ReadValue(args,new byte[5]);
            absolute.SubscribedClientsChanged+=SubscriptionChanged;
            try{await CreateBattery();}catch(Exception){battery=null;}
            Stage="就绪";return true;
        }catch(Exception ex){
            Error=Stage+"不可用（0x"+ex.HResult.ToString("X8")+"）。请检查蓝牙及驱动。";
#if TEST
            Console.WriteLine(ex);
#endif
            return false;
        }
    }
    public void Start(){
        if(!Ready||Running)return;
        Error=null;suspended=null;
        System.Threading.Interlocked.Increment(ref revision);
        Running=true;
        try{
            hid.StartAdvertising(new GattServiceProviderAdvertisingParameters{IsDiscoverable=true,IsConnectable=true});
            if(battery!=null){
                try{battery.StartAdvertising(new GattServiceProviderAdvertisingParameters{IsDiscoverable=false,IsConnectable=true});}
                catch(Exception){/* Optional battery service may already be provided by Windows. */}
            }
        }catch{Stop();throw;}
    }
    public void Stop(){
        if(!Running)return;
        Running=false;
        try{hid.StopAdvertising();}catch(Exception){Error="无法确认广播已停止，请从托盘退出。";}
        try{if(battery!=null)battery.StopAdvertising();}catch(Exception){Error="无法确认服务已停止，请从托盘退出。";}
    }

    public sealed class Peer {
        public string Id;
        public int Revision;
        public GattSubscribedClient Mouse,Keyboard,Absolute;
        public string Channels {get{return Mouse==null?"仅键盘":Keyboard==null?"仅鼠标":"鼠标和键盘";}}
        public bool Matches(Peer other){
            return other!=null&&Id==other.Id&&Revision==other.Revision&&Channels==other.Channels&&(Absolute!=null)==(other.Absolute!=null);
        }
    }
    // Never broadcast reports to all clients. Refuse ambiguous subscriptions.
    public Peer Current(out bool multiple){
        multiple=false;
        if(!Advertising)return null;
        int before=System.Threading.Volatile.Read(ref revision);
        var a=mouse.SubscribedClients.Where(Active).ToArray();
        var b=keyboard.SubscribedClients.Where(Active).ToArray();
        var positions=absolute.SubscribedClients.Where(Active).ToArray();
        if(a.Length+b.Length==0)return null;
        string id=(a.FirstOrDefault()??b[0]).Session.DeviceId.Id;
        if(string.IsNullOrEmpty(id)||a.Length>1||b.Length>1||positions.Length>1||b.Concat(positions).Any(c=>c.Session.DeviceId.Id!=id)){
            multiple=true;return null;
        }
        if(id==suspended||before!=System.Threading.Volatile.Read(ref revision))return null;
        return new Peer{Id=id,Revision=before,Mouse=a.FirstOrDefault(),Keyboard=b.FirstOrDefault(),Absolute=positions.FirstOrDefault()};
    }
    static bool Active(GattSubscribedClient c){return c.Session.SessionStatus==GattSessionStatus.Active;}
    public static async Task<string> PairedName(string id){
        using(var device=await Result(BluetoothLEDevice.FromIdAsync(id))){
            if(device==null||!device.DeviceInformation.Pairing.IsPaired)return null;
            return string.IsNullOrWhiteSpace(device.Name)?null:device.Name;
        }
    }
    public async Task Send(Peer peer,byte kind,byte[] data){
        GattSubscribedClient client;
        GattLocalCharacteristic characteristic;
        switch(kind){
            case HidInput.MouseId:client=peer.Mouse;characteristic=mouse;break;
            case HidInput.KeyboardId:client=peer.Keyboard;characteristic=keyboard;break;
            case HidInput.AbsoluteId:client=peer.Absolute;characteristic=absolute;break;
            default:throw new ArgumentException("Unknown report");
        }
        bool release=kind!=HidInput.AbsoluteId&&data.All(value=>value==0);
        if(client==null&&release)return;
        if(client==null||(!release&&peer.Revision!=System.Threading.Volatile.Read(ref revision)))throw new InvalidOperationException();
        if(!Running||!Active(client)||client.Session.DeviceId.Id!=peer.Id)throw new InvalidOperationException();
        var operation=characteristic.NotifyValueAsync(Buffer(data),client);
        var sending=Result(operation);
        if(await Task.WhenAny(sending,Task.Delay(2500))!=sending){
            operation.Cancel();
            throw new TimeoutException();
        }
        var result=await sending;
        if(result.Status!=GattCommunicationStatus.Success)throw new InvalidOperationException();
    }
}

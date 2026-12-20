using System;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Foundation;

// Optional, local preflight. No advertising, scanning, pairing or input reports.
internal static class BluetoothCheck {
    static Task<T> Result<T>(IAsyncOperation<T> op){
        var result=new TaskCompletionSource<T>();
        op.Completed=(sender,status)=>{
            try{result.TrySetResult(sender.GetResults());}
            catch(Exception e){result.TrySetException(e);}
        };
        return result.Task;
    }
    public static async Task<string> Run(){
        var a=await Result(BluetoothAdapter.GetDefaultAsync());
        if(a==null)return "未检测到蓝牙适配器。";
        if(!a.IsLowEnergySupported||!a.IsPeripheralRoleSupported)return "此适配器未报告支持 BLE 外设模式。";
        var result=await Result(GattServiceProvider.CreateAsync(new Guid("00001812-0000-1000-8000-00805f9b34fb")));
        return result.Error==BluetoothError.Success&&result.ServiceProvider!=null?
            "支持 BLE 外设，HID 服务可创建。尚未验证 iPhone 反控。":
            "支持 BLE 外设，HID 服务创建失败（"+result.Error+"）。";
    }
}

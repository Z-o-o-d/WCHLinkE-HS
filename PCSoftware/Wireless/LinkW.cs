using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Microsoft.Win32;

namespace LinkE.Wireless;

// USB supplies a stable public BLE address and the expected serial. Never pair by RSSI/name.
internal sealed class Binding
{
    public string Id {get;}
    public ulong Address {get;}
    const string Root = @"Software\LinkE-HS\LinkW";
    public Binding(string id,ulong address)
    {
        if(id.Length!=10 || !id.All(Uri.IsHexDigit) || address==0 || address>0xffffffffffff)
            throw new InvalidDataException("LinkW ID 或蓝牙地址无效。");
        Id=id.ToUpperInvariant();
        Address=address;
    }
    static IEnumerable<Binding> History()
    {
        using var k=Registry.CurrentUser.OpenSubKey(Root);
        if(k==null) yield break;
        foreach(var id in k.GetValueNames())
            if(id.Length==10 && id.All(Uri.IsHexDigit) && k.GetValue(id) is long addr && addr>0 && addr<=0xffffffffffff)
                yield return new Binding(id,(ulong)addr);
    }
    // Registry entries remember the USB identity only. Removing the Bluetooth device in
    // Windows must immediately revoke eligibility for connection, even for an offline probe.
    public bool Verified {get;}=true;
    Binding(ulong address,string id)
    {
        Address=address;
        Id=id??address.ToString("X12");
        Verified=false;
    }
    public static Binding Remembered(string id)=>History().SingleOrDefault(b=>b.Id.Equals(id,StringComparison.OrdinalIgnoreCase));

    internal static Binding[] Resolve(IEnumerable<Binding> history,IEnumerable<(ulong address,string name)> paired,IEnumerable<Probe> usb)
    {
        var remembered=history.ToLookup(b=>b.Address);
        var result=new List<Binding>();
        foreach(var item in paired.GroupBy(p=>p.address).Select(g=>g.First())){
            ulong address=item.address;
            var saved=remembered[address].ToArray();
            if(saved.Length==1){result.Add(saved[0]);continue;}
            // A system-only bond may predate this Windows profile. List it but never
            // grant debug access on the strength of a Bluetooth display name.
            var wired=usb.FirstOrDefault(p=>p.LinkWAddress==address);
            if(wired!=null||string.Equals(item.name,"LinkW-BLE "+address.ToString("X12"),StringComparison.OrdinalIgnoreCase))
                result.Add(new Binding(address,wired?.Serial));
        }
        return result.GroupBy(b=>b.Id).Select(g=>g.OrderByDescending(b=>b.Verified).First()).ToArray();
    }

    static async Task<List<(ulong address,DeviceInformation device)>> PairedDevices()
    {
        const string prop="System.Devices.Aep.DeviceAddress";
        var devices=await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            new[]{prop},DeviceInformationKind.AssociationEndpoint);
        var paired=new List<(ulong,DeviceInformation)>();
        foreach(var d in devices){
            if(!d.Pairing.IsPaired||!d.Properties.TryGetValue(prop,out var value)||value is not string raw)continue;
            var hex=raw.Replace(":","").Replace("-","");
            if(hex.Length!=12||!hex.All(Uri.IsHexDigit))continue;
            ulong address=Convert.ToUInt64(hex,16);
            if(address!=0)paired.Add((address,d));
        }
        return paired;
    }
    public static async Task<Binding[]> Known(IEnumerable<Probe> usb)
    {
        var paired=await PairedDevices();
        return Resolve(History(),paired.Select(p=>(p.address,p.device.Name)),usb);
    }

    // Forget only the address shown at confirmation. A stale local mapping can
    // also be removed after Windows Settings already removed the system bond.
    public async Task Forget()
    {
        var paired=await PairedDevices();
        var matches=paired.Where(p=>p.address==Address).ToArray();
        if(matches.Length>1)throw new IOException("Windows 有多个相同地址的设备，请先在系统设置中核对。");
        var saved=Remembered(Id);
        if(saved!=null && saved.Address!=Address)throw new IOException("蓝牙绑定已更改，请刷新后重新核对。");
        if(matches.Length==1){
            var known=Resolve(History(),paired.Select(p=>(p.address,p.device.Name)),Probe.Find().ToArray());
            if(!known.Any(b=>b.Id==Id&&b.Address==Address))
                throw new IOException("蓝牙设备身份已变化，请刷新后重试。");
            var result=await matches[0].device.Pairing.UnpairAsync();
            if(result.Status!=DeviceUnpairingResultStatus.Unpaired && result.Status!=DeviceUnpairingResultStatus.AlreadyUnpaired)
                throw new IOException("Windows 取消配对失败 · "+result.Status+"。请在系统蓝牙设置中移除该设备后重试。");
            for(int i=0;(await PairedDevices()).Any(p=>p.address==Address);i++){
                if(i>=6)throw new IOException("Windows 仍显示已配对，已保留本机绑定。请稍后刷新。");
                await Task.Delay(250);
            }
        }
        using var key=Registry.CurrentUser.OpenSubKey(Root,true);
        if(key?.GetValue(Id) is long value && (ulong)value==Address)key.DeleteValue(Id,false);
    }
    public static async Task<Binding> Find(string id)
    {
        var known=await Known(Probe.Find().ToArray());
        return known.SingleOrDefault(b=>b.Verified&&b.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
    }
    public static Probe Usb(string id) => Probe.Find().SingleOrDefault(p=>p.LinkWAddress!=0 && p.Serial.Equals(id,StringComparison.OrdinalIgnoreCase));

    public static async Task<Binding> Pair(Probe usb,bool confirmed=false)
    {
        var target=new Binding(usb.Serial,usb.LinkWAddress);
        if(Remembered(target.Id) is Binding old && old.Address!=target.Address)
            throw new IOException("已有同 ID 的不同蓝牙设备，拒绝覆盖。");
        var found=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scan=new BluetoothLEAdvertisementWatcher { ScanningMode=BluetoothLEScanningMode.Active };
        scan.Received+=(_,ad)=>{if(ad.BluetoothAddress==target.Address)found.TrySetResult(true);};
        scan.Stopped+=(_,e)=>found.TrySetException(new IOException("蓝牙扫描停止 "+e.Error));
        scan.Start();
        try {
            if(await Task.WhenAny(found.Task,Task.Delay(12000))!=found.Task)
                throw new TimeoutException("未发现 USB 对应的 LinkW 广播，请检查电脑蓝牙。");
            await found.Task;
        } finally {scan.Stop();}
        if(Usb(target.Id)?.LinkWAddress!=target.Address)throw new IOException("配对期间 USB 已断开。");
        using var dev=await BluetoothLEDevice.FromBluetoothAddressAsync(target.Address);
        if(dev==null)throw new IOException("无法访问 LinkW 蓝牙设备。");
        var pairing=dev.DeviceInformation.Pairing;
        if(!pairing.IsPaired){
            // New builds require a 30-second window opened over the matching USB HID.
            // An older LinkW may reject this command but still permit first pairing.
            var cable=Usb(target.Id);
            if(cable?.LinkWAddress!=target.Address)throw new IOException("配对前 USB 已断开。");
            bool window=cable.TrySetLinkWPairing(true);
            try{
                DevicePairingResult result;
                if(confirmed){
                    // The GUI explicitly confirmed this USB serial and Bluetooth address.
                    var custom=pairing.Custom;
                    void Confirm(DeviceInformationCustomPairing sender,DevicePairingRequestedEventArgs e){
                        if(e.PairingKind==DevicePairingKinds.ConfirmOnly && e.DeviceInformation.Id==dev.DeviceInformation.Id &&
                           dev.BluetoothAddress==target.Address && Usb(target.Id)?.LinkWAddress==target.Address)e.Accept();
                    }
                    custom.PairingRequested+=Confirm;
                    try{result=await custom.PairAsync(DevicePairingKinds.ConfirmOnly,DevicePairingProtectionLevel.Encryption);}
                    finally{custom.PairingRequested-=Confirm;}
                }else result=await pairing.PairAsync(DevicePairingProtectionLevel.Encryption);
                if(result.Status!=DevicePairingResultStatus.Paired && result.Status!=DevicePairingResultStatus.AlreadyPaired)
                    throw new IOException("Windows 配对失败 · "+result.Status+(window?"":"。旧固件重新配对需要升级 LinkW。"));
            }finally{
                if(window){
                    try{cable.TrySetLinkWPairing(false);}catch(IOException){/* Also expires on timeout or detach. */}
                }
            }
        }
        using var verified=await LinkW.Open(target,true);
        if(Usb(target.Id)?.LinkWAddress!=target.Address)throw new IOException("USB 设备已变化，停止绑定。");
        using var key=Registry.CurrentUser.CreateSubKey(Root);
        key.SetValue(target.Id,(long)target.Address,RegistryValueKind.QWord);
        return target;
    }
}

internal sealed class PairingMissingException : IOException
{
    public PairingMissingException():base("Windows 配对已失效，请接入 USB 后重新配对。"){}
}

internal sealed class LinkW : IDisposable
{
    static Guid Uuid(int part)=>new Guid($"26ef71{part:x2}-e6e5-4a09-8681-7b1c02a03881");
    BluetoothLEDevice device;
    GattDeviceService service;
    GattSession session;
    GattCharacteristic tx,rx,indicator,locator,metrics;
    int signal=127,signalTime;
    public int Retries {get;private set;}
    public int? Rssi=>Online&&signal!=127&&unchecked((uint)(Environment.TickCount-signalTime))<6500u?signal:(int?)null;
    readonly SemaphoreSlim writer=new(1);
    readonly Fragments packets=new();
    volatile bool ended;
    public bool Online=>!ended && device.ConnectionStatus==BluetoothConnectionStatus.Connected;
    bool notifications;
    public static async Task<LinkW> Open(Binding target,bool verifyOnly=false,CancellationToken stop=default)
    {
        if(!target.Verified)throw new IOException("请先通过 USB 核对探针 ID。");
        var w=new LinkW();
        try {
            w.device=await BluetoothLEDevice.FromBluetoothAddressAsync(target.Address).AsTask(stop);
            if(w.device==null)throw new IOException("无法访问 LinkW，请检查电脑蓝牙。");
            if(!w.device.DeviceInformation.Pairing.IsPaired)throw new PairingMissingException();
            var services=await w.device.GetGattServicesForUuidAsync(Uuid(0),BluetoothCacheMode.Uncached).AsTask(stop);
            Check(services.Status);
            w.service=services.Services.Single();
            w.session=w.service.Session;
            if(w.session?.CanMaintainConnection==true)w.session.MaintainConnection=true;
            var chars=await w.service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(stop);
            Check(chars.Status);
            GattCharacteristic Get(int n){
                var c=chars.Characteristics.Single(x=>x.Uuid==Uuid(n));
                c.ProtectionLevel=GattProtectionLevel.EncryptionRequired;
                return c;
            }
            var id=await Get(1).ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(stop);
            Check(id.Status);
            if(Encoding.ASCII.GetString(id.Value.ToArray())!=target.Id)
                throw new IOException("LinkW 蓝牙身份与 USB 不一致。");
            w.locator=Get(5);
            if(chars.Characteristics.Any(c=>c.Uuid==Uuid(6)))w.metrics=Get(6);
            w.tx=Get(2);w.rx=Get(3);w.indicator=Get(4);
            w.device.ConnectionStatusChanged+=w.Status;
            if(!verifyOnly)await w.EnableDap(stop);
            return w;
        }catch{w.Dispose();throw;}
    }
    // Reuse an authenticated, idle GUI connection when wireless debugging starts.
    public async Task EnableDap(CancellationToken stop)
    {
        if(notifications)return;
        rx.ValueChanged+=Receive;
        try{
            Check(await rx.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(stop));
            notifications=true;
        }catch{rx.ValueChanged-=Receive;throw;}
    }
    void Status(BluetoothLEDevice sender,object unused)
    {
        if(!ended && sender.ConnectionStatus==BluetoothConnectionStatus.Disconnected)Fail();
    }
    void Fail(){ended=true;packets.Cancel();}
    void Receive(GattCharacteristic sender,GattValueChangedEventArgs e)
    {
        if(!ended)packets.Receive(e.CharacteristicValue.ToArray());
    }
    static void Check(GattCommunicationStatus status)
    {
        if(status!=GattCommunicationStatus.Success)throw new IOException("LinkW GATT · "+status);
    }
    async Task Send(GattCharacteristic c,byte[] data)
    {
        if(ended)throw new IOException("BLE 已断开。");
        using var stop=new CancellationTokenSource(3500);
        Check(await c.WriteValueAsync(data.AsBuffer(),GattWriteOption.WriteWithResponse).AsTask(stop.Token));
    }
    public async Task ReadSignal()
    {
        if(metrics==null||!Online||!await writer.WaitAsync(120))return;
        try{
            if(!Online)return;
            using var stop=new CancellationTokenSource(1200);
            var result=await metrics.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(stop.Token);
            if(result.Status!=GattCommunicationStatus.Success)return;
            var value=result.Value.ToArray();
            if(value.Length!=2||value[0]!=1)return;
            signal=unchecked((sbyte)value[1]);signalTime=Environment.TickCount;
        }catch(Exception ex) when(ex is OperationCanceledException or ObjectDisposedException or System.Runtime.InteropServices.COMException or InvalidOperationException){}
        finally{writer.Release();}
    }
    public async Task Locate(byte count)
    {
        await writer.WaitAsync();
        try{await Send(locator,new byte[]{count});}
        finally{writer.Release();}
    }
    public async Task Signal(byte state)
    {
        await writer.WaitAsync();
        try{await Send(indicator,new byte[]{state});}
        finally{writer.Release();}
    }
    public async Task<byte[]> Exchange(byte[] packet)
    {
        await writer.WaitAsync();
        try{
            return await packets.Transfer(packet,part=>Send(tx,part),metrics!=null,()=>Retries++);
        }catch{
            // Reject only this transaction. A missing reply should not tear
            // down the encrypted connection or force a second service search.
            packets.Cancel();
            throw;
        }finally{writer.Release();}
    }
    public void Dispose()
    {
        Fail();
        if(notifications)rx.ValueChanged-=Receive;
        if(device!=null)device.ConnectionStatusChanged-=Status;
        if(session!=null){
            try{if(session.CanMaintainConnection)session.MaintainConnection=false;}
            catch(Exception ex) when(ex is ObjectDisposedException or System.Runtime.InteropServices.COMException){}
            session.Dispose();
        }
        service?.Dispose();
        device?.Dispose();
    }
}

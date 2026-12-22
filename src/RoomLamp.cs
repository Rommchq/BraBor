using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

// VC-BLELIGHT (Raingel). Only send to an explicitly selected address.
sealed class RoomLamp:IDisposable
{
    static readonly Guid Service=new("0000ae30-0000-1000-8000-00805f9b34fb");
    static readonly Guid WriteId=new("0000ae01-0000-1000-8000-00805f9b34fb");
    internal static byte[] Packet(Color c)=>[3,c.R,c.G,c.B];
    readonly ulong address;
    readonly int slot;
    readonly CancellationTokenSource stop=new();
    readonly Task loop;
    BluetoothLEDevice device;
    GattDeviceService service;
    GattCharacteristic characteristic;
    volatile Strip scene;
    internal volatile Color[] Screen;
    internal volatile bool Enabled;
    internal volatile string Status="Пауза";
    internal int Writes;
    internal volatile int Level=100;
    volatile Strip applied;
    internal RoomLamp(ulong id,int index,bool enabled,Strip restore)
    {
        address=id;slot=index;Enabled=enabled;scene=restore;
        loop=Task.Run(Pump);
    }
    void Disconnect()
    {
        characteristic=null;
        service?.Dispose();service=null;
        device?.Dispose();device=null;
    }
    // After a cold boot Windows may have no cached entry for an unpaired lamp.
    async Task Discover(CancellationToken token)
    {
        var seen=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher=new BluetoothLEAdvertisementWatcher{ScanningMode=BluetoothLEScanningMode.Active};
        void Received(BluetoothLEAdvertisementWatcher _,BluetoothLEAdvertisementReceivedEventArgs e)
        {
            if(e.BluetoothAddress==address && e.Advertisement.LocalName=="VC-BLELIGHT")seen.TrySetResult();
        }
        watcher.Received+=Received;
        try
        {
            watcher.Start();
            await Task.WhenAny(seen.Task,Task.Delay(3000,token));
            token.ThrowIfCancellationRequested();
        }
        finally{watcher.Received-=Received;watcher.Stop();}
    }
    async Task Connect(CancellationToken token)
    {
        Disconnect();
        try{await Discover(token);}
        catch(Exception e) when(e is UnauthorizedAccessException or COMException)
        {
            // A previously cached device may still be usable without advertisement access.
        }
        device=await BluetoothLEDevice.FromBluetoothAddressAsync(address,BluetoothAddressType.Public).AsTask(token);
        if(device==null || device.BluetoothAddress!=address || device.Name!="VC-BLELIGHT")
            throw new IOException("Нет связи");
        var list=await device.GetGattServicesForUuidAsync(Service,BluetoothCacheMode.Uncached).AsTask(token);
        if(list.Status!=GattCommunicationStatus.Success || list.Services.Count!=1)
        {
            foreach(var s in list.Services)s.Dispose();
            throw new IOException("Сервис недоступен");
        }
        service=list.Services[0];
        var chars=await service.GetCharacteristicsForUuidAsync(WriteId,BluetoothCacheMode.Uncached).AsTask(token);
        if(chars.Status!=GattCommunicationStatus.Success||chars.Characteristics.Count!=1||
            !chars.Characteristics[0].CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse))
            throw new IOException("Неизвестный контроллер");
        characteristic=chars.Characteristics[0];
    }
    async Task Pump()
    {
        var token=stop.Token;
        Color? sent=null;
        try
        {
            while(!token.IsCancellationRequested)
            {
                var style=scene;
                var screen=Screen;
                if(!Enabled || (screen==null&&style==null))
                {
                    if(device!=null)Disconnect();
                    Status="Пауза";sent=null;
                    await Task.Delay(250,token);continue;
                }
                try
                {
                    if(characteristic==null || device.ConnectionStatus!=BluetoothConnectionStatus.Connected)
                    {
                        Status="Подключение…";
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                        timeout.CancelAfter(12500);
                        await Connect(timeout.Token);
                        sent=null;
                        if(device.ConnectionStatus!=BluetoothConnectionStatus.Connected)
                            throw new IOException("Нет связи");
                        continue;
                    }
                    Color next=screen!=null?screen[6+slot]:style.At(Strip.Now,slot);
                    next=SyncLighting.Scale(next,Level);
                    if(next!=sent)
                    {
                        using var writer=new DataWriter();
                        writer.WriteBytes(Packet(next));
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                        timeout.CancelAfter(3500);
                        var status=await characteristic.WriteValueAsync(writer.DetachBuffer(),GattWriteOption.WriteWithoutResponse).AsTask(timeout.Token);
                        if(status!=GattCommunicationStatus.Success)throw new IOException("Нет связи");
                        sent=next;
                        Interlocked.Increment(ref Writes);
                        if(Status!="Подключена")Audit.Write($"Raingel {slot+1} · RGB отправлен");
                        Status="Подключена";
                    }
                    applied=screen==null?style:null;
                    await Task.Delay(screen==null&&style?.Mode==1?220:120,token);
                }
                catch(Exception e) when(!token.IsCancellationRequested)
                {
                    Status=e is IOException?e.Message:"Нет связи";
                    Disconnect();
                    await Task.Delay(4500,token);
                }
            }
        }
        catch(OperationCanceledException){}
        catch(Exception e){Status="Отключена";Audit.Write("Raingel · "+e.GetType().Name);}
        finally{Disconnect();}
    }
    internal async Task<string> Apply(Strip value)
    {
        scene=value;

        for(int i=0;i<35;i++)
        {
            await Task.Delay(160);
            if(applied==value && Status=="Подключена")return "Raingel · RGB";
        }
        return "Проверьте Bluetooth";
    }

    public void Dispose()=>stop.Cancel();
}

partial class Shell
{
    readonly RoomLamp[] room=new RoomLamp[2];
    static readonly string[] lampNames=["Левая лампа","Задняя лампа"];
    void StartRoom()
    {
        for(int i=0;i<2;i++)
            if(cfg.LampIds[i]!=0)room[i]=new RoomLamp(cfg.LampIds[i],i,cfg.LampSync[i],cfg.RestoreLights?cfg.LampScenes[i]:null){Level=cfg.LampLevels[i]};
    }
    void RoomControls()
    {
        if(room.All(x=>x==null))return;
        for(int i=0;i<2;i++)
        {
            int id=i;
            var lamp=room[i];
            if(lamp==null)continue;
            var check=new CheckBox{IsChecked=lamp.Enabled,Content="Синхронизация",Foreground=White,VerticalAlignment=VerticalAlignment.Center,Margin=new(8)};
            check.Click+=(_,_)=>{lamp.Enabled=cfg.LampSync[id]=check.IsChecked==true;cfg.Save();};
            var status=T(lamp.Status,13,Mint);
            meters.Add(()=>status.Text=lamp.Status);
            var level=new Slider{Minimum=0,Maximum=100,Value=lamp.Level,Width=130,VerticalAlignment=VerticalAlignment.Center};
            var percent=T($"  {lamp.Level}%",13);percent.Width=48;
            level.ValueChanged+=(_,_)=>{lamp.Level=cfg.LampLevels[id]=(int)Math.Round(level.Value);percent.Text=$"  {lamp.Level}%";saveLater.Start();};
            Add(Row(lampNames[i],"Raingel · Bluetooth",Bar(status,check,level,percent)));
        }
        pulse.Start();
    }
}

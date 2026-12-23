using System.Text.Json;
public class CatalogTests
{
    [Fact]
    public void SameModelSeparateSlots()
    {
        var a=Catalog.Make("Оперативная память","slot0","DDR5","16");
        var b=Catalog.Make("Оперативная память","slot1","DDR5","16");
        Assert.NotEqual(a.Key,b.Key);
        Assert.Equal(a.Key,Catalog.Make(a.Category,"SLOT0",a.Name,"17").Key);
        var settings=new Settings();
        settings.Hidden[a.Key]=a.Name;
        var restored=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
        Assert.Contains(a.Key,restored.Hidden.Keys);
        Assert.DoesNotContain(b.Key,restored.Hidden.Keys);
        restored.Hidden.Remove(a.Key);
        Assert.Empty(restored.Hidden);
    }
    [Fact]
    public void BatteryServicesShareHiddenState()
    {
        Assert.Equal(Catalog.BatteryKey("BLE_Device/17"),Catalog.BatteryKey("BLE_Device/18"));
        Assert.NotEqual(Catalog.BatteryKey("BLE_Device/17"),Catalog.BatteryKey("BLE_Device2/17"));
        Assert.Equal(Catalog.Make("USB",@"USB\VID_046D&PID_0ADF\test","G435","").Key,Catalog.BatteryKey("usb-g435-test"));
        Assert.Equal(Catalog.Make("USB",@"USB\VID_379A&PID_3901\test","HATOR","").Key,Catalog.BatteryKey("mouse-htm680-test"));
    }
    [Fact]
    public void RadioNamesArePlainAndBounded()
    {
        Assert.Equal("Lamp",Catalog.Name("  La\u202Emp\n  "));
        Assert.Equal(80,Catalog.Name(new string('x',105)).Length);
    }
    [Fact]
    public void InventorySnapshot()
    {
        if(Environment.GetEnvironmentVariable("BRENIDO_CHECK_PARTS")!="1")return;
        var parts=Hardware.Inventory().ToList();
        Assert.Contains(parts,p=>p.Category=="Процессор");
        Assert.Contains(parts,p=>p.Category=="Накопитель");
        Assert.Contains(parts,p=>p.Category=="Видеокарта");
        Assert.Contains(parts,p=>p.Category=="Оперативная память");
        Assert.Equal(parts.Count,parts.Select(p=>p.Key).Distinct().Count());
    }

    [Fact]
    public async Task BluetoothDiscovery()
    {
        if(Environment.GetEnvironmentVariable("BRENIDO_CHECK_PARTS")!="1")return;
        var paired=await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        Assert.NotNull(paired);
        var watcher=new Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher{ScanningMode=Windows.Devices.Bluetooth.Advertisement.BluetoothLEScanningMode.Active};
        try
        {
            watcher.Received+=(sender,e)=>{_=Catalog.Name(e.Advertisement.LocalName);};
            watcher.Start();
            await Task.Delay(7000);
            Assert.Equal(Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcherStatus.Started,watcher.Status);
        }
        finally{watcher.Stop();}
    }
}

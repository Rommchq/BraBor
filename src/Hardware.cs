global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading.Tasks;
global using System.Runtime.InteropServices;
global using System.IO;
global using NAudio.CoreAudioApi;
global using Windows.Devices.Enumeration;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using System.Management;
using System.Net.Sockets;

record Battery(string Key, string Name, int? Value, string Status, long Tick, bool? Charging = null)
{
    public int? Fresh => Environment.TickCount64 - Tick <= 1200000 ? Value : null;
    public static int? Parse(byte[] b) => b.Length == 1 && b[0] <= 100 ? b[0] : null;
}
static class Hardware
{
    public static async Task<List<Battery>> Scan(BleWatch watch, HashSet<string> hidden)
    {
        var list = new List<Battery>();
        void Add(string id, string name, int? v, string s) => list.Add(new(id, name, v, s, Environment.TickCount64));
        var a = await BluetoothAdapter.GetDefaultAsync();
        var radio = a == null ? null : await a.GetRadioAsync();
        Add("radio", "Bluetooth", null, radio?.State switch { Windows.Devices.Radios.RadioState.On => "Включён", Windows.Devices.Radios.RadioState.Off => "Выключен", _ => "Недоступен" });
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), new[] { "System.Devices.Aep.IsConnected" }))
            Add(d.Id, d.Name + " · Classic", null, d.Properties.GetValueOrDefault("System.Devices.Aep.IsConnected") is true ? "Нет подтверждённых данных" : "Нет связи");
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), new[] { "System.Devices.Aep.IsConnected" }))
        {
            if(hidden.Contains(Catalog.BatteryKey(d.Id)))continue;
            if (d.Properties.GetValueOrDefault("System.Devices.Aep.IsConnected") is not true) { Add(d.Id, d.Name, null, "Нет связи"); continue; }
            int count = list.Count;
            try
            {
                await watch.Read(d, list);
                if (count == list.Count) Add(d.Id, d.Name, null, "Нет доступного чтения BLE");
            }
            catch (UnauthorizedAccessException) { Add(d.Id, d.Name, null, "Нет доступа"); }
            catch { Add(d.Id, d.Name, null, "Ошибка BLE"); }
        }
        return list;
    }
    public static IEnumerable<Part> Inventory()
    {
        foreach(var (cls,category) in new (string,string)[]{
            ("BaseBoard","Материнская плата"),("Processor","Процессор"),("VideoController","Видеокарта"),
            ("PhysicalMemory","Оперативная память"),("DiskDrive","Накопитель"),("NetworkAdapter","Сеть"),("PnPEntity","USB")})
        {
            using var q=new ManagementObjectSearcher("SELECT * FROM Win32_"+cls+(cls=="NetworkAdapter"?" WHERE PhysicalAdapter=True":cls=="PnPEntity"?" WHERE Present=True AND (PNPClass='USB' OR PNPClass='Monitor' OR DeviceID LIKE 'USB%')":""));
            using var rows=q.Get();
            foreach(ManagementObject m in rows)using(m)
            {
                string Value(string key)=>(m[key]+"").Trim();
                var id=m.Path.RelativePath;
                var kind=category;
                var name=Value("Name");
                string detail="";
                switch(cls)
                {
                    case "BaseBoard":name=Value("Product");detail=Value("Manufacturer");break;
                    case "PhysicalMemory":
                        name=Value("PartNumber");detail=Value("BankLabel").Replace("P0 CHANNEL ","Канал ")+" · "+Value("DeviceLocator")+" · "+((ulong)m["Capacity"]>>30)+" ГБ";
                        if(Value("ConfiguredClockSpeed") is string speed && speed!=""&&speed!="0")detail+=" · "+speed+" МТ/с";
                        break;
                    case "DiskDrive":
                        name=Value("Model");
                        if(ulong.TryParse(Value("Size"),out var bytes))detail=$"{bytes/1e9:0} ГБ";
                        break;
                    case "VideoController":
                        if(Value("CurrentHorizontalResolution")!="")detail=Value("CurrentHorizontalResolution")+" × "+Value("CurrentVerticalResolution");
                        if(detail!=""&&Value("CurrentRefreshRate")!="")detail+=" · "+Value("CurrentRefreshRate")+" Гц";
                        break;
                    case "PnPEntity":
                        id=Value("DeviceID");
                        if(id.Contains("&MI_",StringComparison.OrdinalIgnoreCase))continue;
                        if(Value("PNPClass")=="Monitor")kind="Монитор";
                        detail=string.Join(" ",id.Split('\\').Take(2));
                        break;
                }
                yield return Catalog.Make(kind,cls=="PnPEntity"?id:id+"|"+name,name==""?kind:name,detail);
            }
        }
    }
}
static class Ddc
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Physical { public IntPtr H; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name; }
    delegate bool Callback(IntPtr m, IntPtr dc, IntPtr r, IntPtr p);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Callback f, IntPtr p);
    [DllImport("dxva2")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr m, out uint n);
    [DllImport("dxva2")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr m, uint n, [Out] Physical[] a);
    [DllImport("dxva2")] static extern bool DestroyPhysicalMonitors(uint n, Physical[] a);
    [DllImport("dxva2")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint value, out uint max);
    [DllImport("dxva2")] static extern bool SetVCPFeature(IntPtr h, byte code, uint v);
    public static string Run(byte code, bool test = false, string expected = null, uint? target = null)
    {
        var displays = new List<IntPtr>(); EnumDisplayMonitors(0, 0, (m, _, _, _) => { displays.Add(m); return true; }, 0);
        if (displays.Count != 1 || !GetNumberOfPhysicalMonitorsFromHMONITOR(displays[0], out var n) || n != 1) return "Нужен один дисплей";
        var a = new Physical[1]; if (!GetPhysicalMonitorsFromHMONITOR(displays[0], 1, a)) return "Нет доступа";
        try
        {
            var h = a[0].H;
            uint Read(out uint max) { if (!GetVCPFeatureAndVCPFeatureReply(h, code, 0, out uint v, out max) || max == 0 || v > max) throw new IOException("Нет ответа DDC/CI"); return v; }
            bool Write(uint v) { if (!SetVCPFeature(h, code, v)) return false; System.Threading.Thread.Sleep(300); return Read(out _) == v; }
            uint old = Read(out var max); using var query = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity WHERE Present=True AND PNPClass='Monitor'");
            using var monitors = query.Get(); var ids = monitors.Cast<ManagementObject>().Select(m => m["DeviceID"] + "").ToList();
            if (ids.Count != 1 || ids[0].Length == 0) return "Неоднозначный монитор";
            string name = a[0].Name + " · " + Discovery.Hash(ids[0])[..10];
            if (expected != null && expected != name) return "Дисплей изменился";
            if (target is uint t) return t <= max && Write(t) ? "Применено" : "Ошибка проверки";
            var msg = $"{name} | {old}/{max}";
            if (!test) return msg;
            bool ok = false, back = false;
            try { ok = Write(old == max ? old - 1 : old + 1); } catch { } finally { try { back = Write(old); } catch { } }
            return msg + (back ? (ok ? " · шаг и возврат подтверждены" : " · шаг не подтверждён, возврат успешен") : $" · Верните {old} через меню монитора!");
        }
        finally { DestroyPhysicalMonitors(1, a); }
    }
}

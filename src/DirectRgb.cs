using HidSharp;
using System.Management;
using System.Xml.Linq;
using Microsoft.Win32;

static class DirectRgb
{
    internal const string Board = "B850 AORUS ELITE WIFI7";
    internal static HidDevice Device(bool keys)
    {
        var devices = DeviceList.Local.GetHidDevices(keys ? 0x0416 : 0x048d, keys ? 0xc345 : 0x5711)
            .Where(d => d.ReleaseNumberBcd == (keys ? 0 : 3)
                && (keys ? d.GetMaxInputReportLength() == 64 && d.GetMaxOutputReportLength() == 64 : d.GetMaxFeatureReportLength() == 64)
                && d.GetReportDescriptor().DeviceItems.First().Usages.GetAllValues().Contains(keys ? 0xff1b0091u : 0xff8900ccu)).ToArray();
        if (devices.Length != 1) throw new IOException("Ожидается один контроллер нужной ревизии");
        return devices[0];
    }
    static readonly Lazy<bool> matched = new(() =>
    {
        using var search = new ManagementObjectSearcher("SELECT Product FROM Win32_BaseBoard");
        using var rows = search.Get();
        return rows.Cast<ManagementObject>().Single()["Product"] as string == Board;
    });
    internal static Color Original()
    {
        if (!matched.Value) throw new IOException("Карта ARGB не соответствует плате");
        using var devices = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Lighting\Devices");
        using var key = devices.OpenSubKey(devices.GetSubKeyNames().Single(s => s.StartsWith("HID#VID_048D&PID_5711&MI_00",StringComparison.OrdinalIgnoreCase)));
        if (key.GetValue("AmbientLightingEnabled") is not 0) throw new IOException("Сначала отключите освещение Windows для IT5711");
        var param = XElement.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"GIGABYTE\Control Center\usdata2.xml")).Element("sync_setting").Element("param");
        if ((string)param.Attribute("mode") != "0" || (string)param.Attribute("bri") != "10") throw new IOException("Для возврата нужен статический SYNC в GCC с яркостью 10");
        return (Color)ColorConverter.ConvertFromString("#" + ((string)param.Attribute("color"))[^6..]);
    }
    internal static byte[] Effect(int zone, Color color)
    {
        if (zone is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(zone));
        byte[] b = new byte[64];
        b[0]=0xcc; b[1]=(byte)(0x25+zone); b[2]=(byte)(32<<zone);
        b[11]=1; b[12]=255; b[14]=color.B; b[15]=color.G; b[16]=color.R;
        return b;
    }

    // IT5711 has a controller-wide strip mode. Static colors are ignored in direct mode.
    // OpenRGB RGBFusion2USBController::SetStripBuiltinEffectState(-1, true).
    internal static List<byte[]> StaticReports(Dictionary<int,Color> colors)
        =>Reports(colors.ToDictionary(x=>x.Key,x=>Strip.From(x.Value)));
    internal static List<byte[]> Reports(Dictionary<int,Strip> colors,double? timestamp=null)
    {
        if(colors.Count==0) throw new ArgumentException("Выберите разъём",nameof(colors));
        var builtin=new byte[64]; builtin[0]=0xcc; builtin[1]=0x32;
        var commit=new byte[64]; commit[0]=0xcc; commit[1]=0x28;
        var reports=new List<byte[]> { builtin };
        double t=timestamp??Strip.Now;
        foreach(var (zone,color) in colors)
        {
            var cmd=Effect(zone,color.At(t,zone));
            commit[2]|=cmd[2];
            reports.Add(cmd);
        }
        reports.Add(commit);
        return reports;
    }

    internal static void Send(HidStream io, Dictionary<int,Strip> colors,bool initialize)
    {
        // Validate the entire selection before touching the controller.
        var reports=Reports(colors);
        // Mode switches restart the strip controller. A colour change only needs a batch commit.
        if(initialize){io.SetFeature(reports[0]);Thread.Sleep(50);}
        for(int i=1;i<reports.Count;i++) io.SetFeature(reports[i]);
    }
}

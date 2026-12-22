using HidSharp;
static class Pulsar
{
    internal static bool Valid(byte[] data, int op) => data.Length == 17 && data[0] == 8 && data[1] == op && (data.Sum(x => (int)x) & 255) == 85;
    static readonly object gate=new();
    internal static Battery Read(TextWriter log = null, bool details=false)
    {
        lock(gate) return Query(log,details);
    }
    internal static byte[] ColorPacket(byte[] rgb)
    {
        if(rgb.Length!=4 || (rgb.Sum(x=>(int)x)&255)!=85)throw new InvalidDataException();
        byte[] report=new byte[17];
        report[0]=8;report[1]=7;report[4]=60;report[5]=4;
        rgb.CopyTo(report,6);report[16]=unchecked((byte)(85-report.Sum(x=>(int)x)));
        return report;
    }
    internal static Battery Indicator(string color,TextWriter log=null)
    {
        lock(gate) return Query(log,false,color);
    }
    static Battery Query(TextWriter log, bool details,string indicator=null)
    {
        string key = "mouse-htm680";
        Battery Result(string s, int? level = null, bool? charge = null) => new(key, "HATOR Pulsar 3 Ultra 4K", level, s, Environment.TickCount64, charge);
        try
        {
            var list = DeviceList.Local.GetHidDevices(0x379a, 0x3901).Where(d => d.ReleaseNumberBcd == 0x215 && d.GetMaxInputReportLength() == 17 && d.GetMaxOutputReportLength() == 17 && d.GetReportDescriptor().DeviceItems.First().Usages.GetAllValues().Contains(0xff020002u)).ToList();
            if (list.Count == 0) return null; if (list.Count > 1) return Result("Выберите один приёмник");
            var dev = list.Single(); key += "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dev.DevicePath)))[..16];
            using var io = dev.Open(); io.WriteTimeout = 300;
            byte[] ReadReport(byte op,byte address=0,byte size=0)
            {
                byte[] request = new byte[17]; request[0] = 8; request[1] = op; request[4]=address; request[5]=size; request[16] = (byte)(85 - 8 - op-address-size);
                io.Write(request);
                long deadline = Environment.TickCount64 + 500;
                while (Environment.TickCount64 < deadline)
                {
                    io.ReadTimeout = (int)Math.Max(1, deadline - Environment.TickCount64);
                    var reply = new byte[17]; if (io.Read(reply, 0, 17) != 17 || reply.SequenceEqual(request) || !Valid(reply, op) || op==8 && (reply[4]!=address || reply[5]!=size)) continue;
                    log?.WriteLine(Convert.ToHexString(reply)); return reply;
                }
                throw new TimeoutException();
            }
            var link = ReadReport(3);
            if (link[6] != 1) return Result("Нет подтверждения связи");
            var p = ReadReport(4);
            if (p[6] > 100 || p[7] > 1) return Result("Ошибка данных");
            if(indicator!=null)
            {
                byte[] Get(byte address,byte length)=>ReadReport(8,address,length)[6..(6+length)];
                var h=Get(0,6);
                if(!h.SequenceEqual(Convert.FromHexString("0154064F0451")) || !Get(28,4).SequenceEqual(Convert.FromHexString("1B1B001F")))
                    throw new IOException("Ожидается ступень 5 · 1400 DPI · 1000 Гц");
                var original=Get(60,4);
                if((original.Sum(n=>(int)n)&255)!=85 || !original.SequenceEqual(Get(60,4))) throw new IOException("Нет стабильного чтения");
                Directory.CreateDirectory(Settings.Dir);
                var backup=Path.Combine(Settings.Dir,key+"-dpi5.json");
                byte[] next;
                if(indicator=="restore")
                {
                    var pair=JsonSerializer.Deserialize<byte[][]>(File.ReadAllText(backup));
                    if(pair.Length!=2 || pair[0].Length!=4 || (pair[0].Sum(x=>(int)x)&255)!=85 || !original.SequenceEqual(pair[1])) throw new IOException("Цвет изменился извне");
                    next=pair[0];
                }
                else
                {
                    var initial=original;
                    if(File.Exists(backup))
                    {
                        var pair=JsonSerializer.Deserialize<byte[][]>(File.ReadAllText(backup));
                        if(pair.Length!=2 || pair[0].Length!=4 || (pair[0].Sum(x=>(int)x)&255)!=85 || !original.SequenceEqual(pair[1])) throw new IOException("Цвет изменился извне");
                        initial=pair[0];
                    }
                    var rgb=Convert.FromHexString(indicator);
                    if(rgb.Length!=3)throw new InvalidDataException();
                    next=[..rgb,unchecked((byte)(85-rgb.Sum(n=>(int)n)))];
                    using(var file=new FileStream(backup+".tmp",FileMode.Create,FileAccess.Write))
                    {
                        JsonSerializer.Serialize(file,new[]{initial,next});file.Flush(true);
                    }
                    File.Move(backup+".tmp",backup,true);
                }
                log?.WriteLine($"before {Convert.ToHexString(original)} target {Convert.ToHexString(next)}"); log?.Flush();
                if(!original.SequenceEqual(next))
                {
                    var packet=ColorPacket(next);
                    io.Write(packet);
                    Thread.Sleep(180);
                }
                var readback=Get(60,4);
                if(!readback.SequenceEqual(next) || !Get(0,6).SequenceEqual(h) || !Get(28,4).SequenceEqual(Convert.FromHexString("1B1B001F")))
                    throw new IOException("Запись не подтверждена, проверьте состояние");
                if(indicator=="restore") File.Delete(backup);
                return Result("Цвет перечитан · #"+Convert.ToHexString(readback[..3]),p[6]);
            }

            if(details)
            {
                byte[] Block(byte addr, byte count)=>ReadReport(8,addr,count)[6..(6+count)];
                var h=Block(0,6);
                if(h[0] is not (1 or 2 or 4 or 8 or 16 or 32) || h[2] is <1 or >8 || h[4]>=h[2]) throw new InvalidDataException();
                var stages=new List<int>();
                for(int i=0;i<h[2];i++)
                {
                    var v=Block((byte)(12+4*i),4);
                    if(v[0]!=v[1] || v[2]!=0 || (v.Sum(x=>(int)x)&255)!=85) throw new InvalidDataException("Сложная ступень DPI · откройте SyncHUB");
                    stages.Add((v[0]+1)*50);
                }
                var slot=Block((byte)(44+4*h[4]),4);
                if((slot.Sum(x=>(int)x)&255)!=85) throw new InvalidDataException();
                var light=Block(76,8);
                var sleep=Block(173,2);
                return Result($"DPI {stages[h[4]]} · {string.Join(" / ", stages)} · {(h[0]<=8?1000/h[0]:125*h[0])} Гц\nЦвет индикатора · #{Convert.ToHexString(slot[..3])} · {(light[6]==1?"включён":"выключен")} · сон {10*sleep[0]} с",p[6],p[7]==1);
            }
            return Result("Радиоканал · " + (p[7] == 1 ? "Питание подключено · " : "") + DateTime.Now.ToString("HH:mm"), p[6], p[7] == 1);
        }
        catch (Exception e) { return Result("Нет ответа · " + e.Message); }
    }
}

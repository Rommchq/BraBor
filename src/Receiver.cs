using HidSharp;
static class Receiver
{
    static uint Usage(HidDevice d) => d.GetReportDescriptor().DeviceItems.First().Usages.GetAllValues().First();
    internal static int Estimate(int mv)
    {
        int[] points = [0, 5, 10, 15, 25, 35, 45, 55, 62, 70, 75, 80, 85, 90, 95, 100];
        double pos = mv < 3500 ? (mv - 3400) / 100d : 1 + (mv - 3500) / 50d;
        pos = Math.Clamp(pos, 0, 15); int k = Math.Min(14, (int)pos); return (int)Math.Round(points[k] + (pos - k) * (points[k + 1] - points[k]));
    }
    static byte[] Packet(byte op, byte[] body)
    {
        var data = new byte[65]; data[1] = op; data[2] = (byte)body.Length; body.CopyTo(data, 5);
        ushort check = 0;
        foreach (byte b in data.AsSpan(1))
        {
            check ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++) check = (ushort)((check << 1) ^ ((check & 32768) == 0 ? 0 : 0x1021));
        }
        data[3] = (byte)check; data[4] = (byte)(check >> 8); return data;
    }
    public static Battery Read(TextWriter log = null)
    {
        string key = "usb-g435";
        Battery Result(string s, int? n = null) => new(key, "G435 · LIGHTSPEED", n, s, Environment.TickCount64);
        try
        {
            var all = DeviceList.Local.GetHidDevices(0x046d, 0x0adf).Where(d => d.ReleaseNumberBcd == 0x0200 && d.GetMaxInputReportLength() == 65 && d.GetMaxOutputReportLength() == 65 && Usage(d) == 0xff000001).ToList();
            if (all.Count == 0) return null;
            if (all.Count != 1) return Result("Несколько приёмников");
            var d = all.Single();
            key += "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(d.DevicePath)))[..16];
            using var guard = new Mutex(true, @"Local\Brenido.Receiver.0ADF", out bool alone); if (!alone) return Result("Приёмник занят");
            using var io = d.Open(); io.WriteTimeout = 300;
            List<byte[]> Send(byte op, byte[] body, int ms)
            {
                io.Write(Packet(op, body)); var replies = new List<byte[]>(); var end = Environment.TickCount64 + ms;
                while (Environment.TickCount64 < end)
                {
                    io.ReadTimeout = (int)Math.Max(1, end - Environment.TickCount64);
                    try { var buf = new byte[65]; int n = io.Read(buf, 0, 65); if (n == 65) { replies.Add(buf); log?.WriteLine($"{op:X2}  " + Convert.ToHexString(buf.AsSpan(0, 34))); } } catch (TimeoutException) { break; }
                }
                return replies;
            }
            try
            {
                Send(0x84, [1], 50); Send(0x85, [1], 50);
                Send(0x80, Convert.FromHexString("504106010D002534125A5A01000000F0000000"), 450);
                var link = Send(0x80, [80, 65, 14, 1, 1, 0xe3], 200);
                var mode = Send(0x80, [80, 65, 14, 2, 1, 0xe0], 150);
                bool Match(List<byte[]> r, int seq, byte cmd, int v) => r.Any(b => b[1] == 25 && b[12] == 14 && b[13] == 128 + seq && b[23] == 2 && b[24] == 0 && b[25] == cmd && b[26] == v);
                if (!Match(link, 1, 0xe3, 1)) return Result(Match(link, 1, 0xe3, 0) ? "Нет радиосвязи" : "Неизвестный ответ");
                bool change = Match(mode, 2, 0xe0, 0);
                if (!change && !Match(mode, 2, 0xe0, 1)) return Result("Неизвестный режим");
                try
                {
                    if (change) Send(0x80, [80, 65, 14, 3, 2, 0xe1, 1], 150);
                    if (!Match(Send(0x80, [80, 65, 14, 4, 1, 0xe0], 150), 4, 0xe0, 1)) return Result("Нет доступа к батарее");
                    var bat = Send(0x80, [80, 65, 6, 5, 1, 0, 0x31], 320);
                    var response = bat.SingleOrDefault(b => b[1] == 17 && b[2] == 80 && b[3] == 73 && b[9] == 0 && b[10] == 7 && b[11] == 0 && b[12] == 6 && b[13] == 133 && b[14] == 0);
                    if (response == null) return Result("Нет ответа батареи");
                    int mv = response[15] + 256 * response[16];
                    if (mv < 3000 || mv > 4350) return Result("Некорректное напряжение");
                    return Result($"Оценка · {mv} мВ · {DateTime.Now:HH:mm}", Estimate(mv));
                }
                finally { if (change) { Send(0x80, [80, 65, 14, 6, 2, 0xe1, 0], 150); if (!Match(Send(0x80, [80, 65, 14, 7, 1, 0xe0], 150), 7, 0xe0, 0)) throw new IOException("Режим не подтверждён"); } }
            }
            finally { Send(0x85, [2], 50); }
        }
        catch (Exception e) { return Result("USB · " + e.Message); }
    }
}

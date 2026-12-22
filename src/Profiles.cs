partial class Shell
{
    Dictionary<byte, string> verified = [];
    Dictionary<string, Func<Task<string>>> revert = [];
    HashSet<string> retry = [];
    Preset failedPreset;
    bool applying;
    static string Summary(Preset p) => string.Join(" · ", new[] { p.Id != "" ? "Звук " + p.Volume + "%" : null, p.Brightness is uint v ? "Яркость " + v + "%" : null, p.Contrast is uint c ? "Контраст " + c + "%" : null, p.Hex }.Where(s => s != null));
    static Task<bool> HasDirect() => Task.Run(() => { try { DirectRgb.Original(); DirectRgb.Device(false); return true; } catch { return false; } });
    static async Task<string> FindLight()
    {
        if(await HasDirect()) return DirectId;
        return null;
    }
    async void UndoProfile()
    {
        if (applying) return; applying = true;
        try
        {
            var log = new List<string>();
            foreach (var (key, undo) in revert.ToArray())
            {
                try { var result = await undo(); log.Add(key + " · " + result); if (result == "Возвращено") revert.Remove(key); } catch { log.Add(key + " · ошибка"); }
            }
            retry.Clear(); MessageBox.Show(string.Join("\n", log), "Возврат"); Go(5);
        }
        finally { applying = false; }
    }
    async void Apply(Preset p, bool again = false)
    {
        if (applying || p == null) return;
        applying = true;
        try
        {
            if (MessageBox.Show(p.Name + "\n" + p.Device + "\n" + Summary(p) + "\nПрименить выбранные значения?", "BraBor", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            if (!again) { revert.Clear(); retry.Clear(); failedPreset = p; }
            var log = new List<string>();
            async Task Step(string key, Func<Task<string>> f)
            {
                if (again && !retry.Contains(key)) return;
                try { var result = await f(); log.Add(key + " · " + result); retry.Remove(key); }
                catch (Exception e) { log.Add(key + " · " + e.Message); retry.Add(key); }
            }
            MMDevice Output() { var d = audio.GetDevice(p.Id); if (d.State == DeviceState.Active && d.DataFlow == DataFlow.Render) return d; d.Dispose(); throw new IOException("Пропущено · нет выхода"); }
            if (!string.IsNullOrEmpty(p.Id)) await Step("Звук", () =>
            {
                using var d = Output();
                Manual(d.ID);
                var v = d.AudioEndpointVolume; var before = v.MasterVolumeLevelScalar;
                v.MasterVolumeLevelScalar = p.Volume / 100f; var now = v.MasterVolumeLevelScalar;
                revert["Звук"] = () =>
                {
                    using var dest = Output(); var cur = dest.AudioEndpointVolume;
                    if (Math.Abs(cur.MasterVolumeLevelScalar - now) > .001) return Task.FromResult("Сохранена внешняя правка");
                    cur.MasterVolumeLevelScalar = before; return Task.FromResult(Math.Abs(cur.MasterVolumeLevelScalar - before) < .001 ? "Возвращено" : "Ошибка");
                };
                return Task.FromResult(Math.Abs(now - p.Volume / 100f) < .01 ? "Применено" : "Команда отправлена, проверка недоступна");
            });
            foreach (var (code, pct, key) in new (byte, uint?, string)[] { (16, p.Brightness, "Яркость"), (18, p.Contrast, "Контраст") }) if (pct is uint target) await Step(key, async () =>
            {
                if (!verified.TryGetValue(code, out var monitor) || monitor != p.MonitorId) throw new IOException("Пропущено · проверьте управление монитором");
                async Task<(uint, uint)> Read()
                {
                    var info = await Display(code, "read"); var values = info.Split(" | ");
                    if (values.Length != 2 || values[0] != monitor) throw new IOException("Дисплей изменился");
                    var limits = values[1].Split('/'); return (uint.Parse(limits[0]), uint.Parse(limits[1]));
                }
                var (old, max) = await Read(); uint value = (uint)Math.Round(max * target / 100d);
                var result = await Display(code, "write", monitor, value.ToString());
                if (result != "Применено") throw new IOException(result);
                revert[key] = async () => { if ((await Read()).Item1 != value) return "Сохранена внешняя правка"; return await Display(code, "write", monitor, old.ToString()) == "Применено" ? "Возвращено" : "Ошибка"; };
                return result;
            });
            if (p.Hex != null) await Step("Корпус", async () =>
            {
                if(ambient!=null)throw new IOException("Включена живая подсветка");
                if (!Valid(p.Hex) || p.LampId == null || await FindLight() != p.LampId) throw new IOException("Пропущено · проверьте контроллер");
                if(p.LampId==DirectId)
                {
                    var before=headers.Snapshot();
                    var color=(Color)ColorConverter.ConvertFromString(p.Hex);
                    var version=await Task.Run(()=>headers.Apply(new(){[0]=Strip.From(color)}));
                    revert["Корпус"]=async()=>await Task.Run(()=>headers.Restore(before,version))?"Цвет возвращён":"Сохранена внешняя правка";
                    return "ARGB 1 · цвет отправлен";
                }
                throw new IOException("Недоступный контроллер");
            });
            MessageBox.Show(string.Join("\n", log), "Результат · " + p.Name); Go(5);
        }
        finally { applying = false; }
    }
}

using Windows.Devices.Enumeration;
using System.Security.Cryptography;
using System.Text;
record Item(string Key, string Model, string Interface, string Transport, string Features, int Page, bool Power, bool Light);
static class Discovery
{
    internal static string Hash(string id) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];
    static readonly Item[] known = [
    new("","Logitech G435","046D&PID_0ADF","LIGHTSPEED · беспроводной USB","Звук, микрофон и оценка заряда по напряжению. Аппаратное отключение микрофона не определяется.",2,true,false),
 new("","HATOR Pulsar 3 Ultra 4K","379A&PID_3901","Радиоканал · USB","Заряд, связь, чтение DPI и цвет индикатора пятой ступени.",4,true,true),
 new("","Dark Project KD68B","0416&PID_C345","USB","Прямая подсветка USB · общий цвет",4,false,true),
 new("","FIFINE","3142&PID_A008","USB","Звук и микрофон. Подсветка переключается кнопкой на корпусе.",2,false,false),
 new("","GIGABYTE IT5711","048D&PID_5711","USB · IT5711","Три разъёма ARGB для вентиляторов и водоблока.",4,false,true)];
    internal static bool Known(string code)=>known.Any(x=>x.Interface==code);
    public static async Task<List<Item>> Devices()
    {
        var results = new List<Item>();
        const string container = "System.Devices.ContainerId";
        var devices = await DeviceInformation.FindAllAsync("System.Devices.Present:=System.StructuredQueryType.Boolean#True", new[] { container }, DeviceInformationKind.Device);
        foreach (var m in known)
        {
            var rows = devices.Where(d => d.Id.StartsWith("USB\\VID_" + m.Interface + "\\", StringComparison.OrdinalIgnoreCase));
            foreach (var d in rows)
            {
                var key = d.Properties.GetValueOrDefault(container) is Guid g && g != Guid.Empty ? g.ToString() : d.Id;
                if (!results.Any(r => r.Key == Hash(key))) results.Add(m with { Key = Hash(key) });
            }
        }
        return results;
    }
}
static class Audit
{
    [System.Diagnostics.Conditional("DEBUG")]
    public static void Write(string action)=>System.Diagnostics.Debug.WriteLine(action);
}
partial class Shell
{
    List<Item> physical = [];
    int filter; bool details;
    double position;
    Battery BatteryFor(Item i) => cells.Find(b => b.Key.StartsWith(i.Interface.StartsWith("046D") ? "usb-g435" : "mouse-htm680"));
    void Dashboard()
    {
        details = false;
        var radio = cells.Find(b => b.Key == "radio");
        var readings=LiveCells(VisibleCells());
        if(filter is 0 or 1 && readings.Length>0)
        {
            var line=new System.Windows.Controls.Primitives.UniformGrid{Columns=Math.Min(2,readings.Length),Margin=new(0,0,0,12)};
            foreach(var b in readings)
            {
                var button=B("",()=>Go(1));button.Padding=new(0);button.Background=Brushes.Transparent;
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Content=ChargeCard(b);
                System.Windows.Automation.AutomationProperties.SetName(button,b.Name+" "+Number(b));line.Children.Add(button);
            }
            Add(line);
        }
        void Select(int mode)
        {
            filter=mode;Go(0);
            if(mode==3){_=Scan();_=Nearby();}
        }
        var buttons=Bar();
        string[] labels=["Все","Заряд","Подсветка","Bluetooth","Комплектующие"];
        for(int i=0;i<labels.Length;i++){int pick=i;buttons.Children.Add(B(labels[i],()=>Select(pick),filter==i));}
        buttons.Children.Add(IconButton("\uE72C","Обновить",async()=>{_=RefreshReadings();if(filter==3)_=Nearby();await Inventory();}));
        buttons.Margin=new(0,0,0,10);Add(buttons);
        HiddenList();
        if(filter==3){Wireless();return;}
        if(filter==4){Parts(false);return;}
        if(filter==0)Add(DeviceRow("Bluetooth",radio?.Status??"Проверка…",B("Поиск",()=>Select(3))));
        foreach(var i in physical.Where(i=>!cfg.Hidden.ContainsKey(Catalog.Key(i))&&(filter==0||filter==1&&i.Power||filter==2&&i.Light)))
        {
            var name = cfg.Aliases.GetValueOrDefault(i.Key, i.Model);
            var desc = i.Transport + (i.Power ? "   ·   " + Number(BatteryFor(i)) : "");
            Add(DeviceRow(name, desc, Bar(B(pages[i.Page], () => Go(i.Page)), B("Подробнее", () => Inspect(i)),RemoveEntry(Catalog.Key(i),name))));
        }
        if(filter!=1)Lamps();
        if(filter==0)
        {
            Group("Комплектующие",()=>Parts(false));
            Group("Другие USB-устройства",()=>{
                foreach(var p in parts.Where(p=>p.Category=="USB"&&!p.Key.StartsWith("usb:")&&!cfg.Hidden.ContainsKey(p.Key)))
                    Add(Row(p.Name,p.Data,RemoveEntry(p.Key,p.Name)));
            });
        }
        if(filter==2&&parts.Any(p=>p.Name.Contains("BL.9BWWR.327")&&!cfg.Hidden.ContainsKey(p.Key)))
            Add(DeviceRow("Predator Vesta II","DDR5",B("Подсветка",()=>Go(4))));
        foreach (var entry in cfg.Aliases.Where(x => !physical.Any(i => i.Key == x.Key))) Add(Row(entry.Value, "Сохранено · нет связи", B("Забыть", () => Forget(entry.Key))));
        Add(B("Всё оборудование", () => Go(6)));
    }
    void Forget(string key) { if (MessageBox.Show("Убрать локальное имя? Профили звука и сопряжения Windows сохранятся.", "Brenido", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { cfg.Aliases.Remove(key); cfg.Save(); Go(0); } }
    void Inspect(Item item)
    {
        details = true; position = scroll.VerticalOffset; body.Children.Clear(); scroll.ScrollToTop();
        Add(B("←  К устройствам", () => { Go(0); scroll.ScrollToVerticalOffset(position); }));
        Add(T(item.Model, 24, Mint)); Add(Row(item.Transport, "VID_" + item.Interface));
        Add(Row("Возможности", item.Features));
        if (item.Power && BatteryFor(item) is Battery b) Add(Row(Number(b), Detail(b), B("Батареи", () => Go(1))));
        var name = Box(cfg.Aliases.GetValueOrDefault(item.Key, item.Model), 240);
        Add(T("Имя в Brenido", 14, Gray)); Add(Bar(name, B("Сохранить", () => { if (name.Text.Trim().Length is > 0 and <= 60) { cfg.Aliases[item.Key] = name.Text.Trim(); cfg.Save(); Go(0); } }, true), B("Забыть", () => Forget(item.Key))));
        Add(B(pages[item.Page], () => Go(item.Page)));
    }
}

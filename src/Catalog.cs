using Windows.Devices.Bluetooth.Advertisement;

record Part(string Key,string Name,string Category,string Data,string Raw);
static class Catalog
{
    internal static string BatteryKey(string key)=>key.StartsWith("usb-g435")?"usb:046D&PID_0ADF":
        key.StartsWith("mouse-htm680")?"usb:379A&PID_3901":"bt:"+Discovery.Hash(key.Split('/')[0]);
    internal static string Key(Item item)=>"usb:"+item.Interface;
    internal static string Name(string name)=>new string((name??"").Where(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(80).ToArray()).Trim();
    internal static Part Make(string kind,string id,string name,string detail)
    {
        name=name.Trim();detail=detail.Trim();
        var key="part:"+Discovery.Hash(kind+"|"+id.ToUpperInvariant());
        if(kind=="USB"&&id.StartsWith("USB\\VID_",StringComparison.OrdinalIgnoreCase))
        {
            var code=id.Split('\\')[1][4..].ToUpperInvariant();
            if(Discovery.Known(code))key="usb:"+code;
        }
        return new(key,name,kind,detail,name+"   "+detail);
    }
}
partial class Shell
{
    List<Part> parts=[];
    Dictionary<string,string> nearby=[];
    readonly Dictionary<string,ulong> lampChoices=[];
    bool searching,readingParts,repeatScan;
    string searchStatus="",queryText="",inventoryError="";
    readonly DispatcherTimer settle=new(){Interval=TimeSpan.FromMilliseconds(1500)};
    IEnumerable<Battery> VisibleCells()=>cells.Where(b=>!cfg.Hidden.ContainsKey(Catalog.BatteryKey(b.Key)));
    void RefreshList()
    {
        if(details||syncing||page is not (0 or 1 or 6))return;
        var offset=scroll.VerticalOffset;
        Go(page);scroll.ScrollToVerticalOffset(offset);
    }
    void HideEntry(string key,string name)
    {
        cfg.Hidden[key]=name;
        cfg.Selected.RemoveAll(id=>Catalog.BatteryKey(id)==key);
        SaveList();
    }
    void SaveList()
    {
        cfg.Save();UpdateTray();Fill();RefreshList();
    }
    Button RemoveEntry(string key,string name)=>IconButton("\uE711","Скрыть из списка Brenido · "+name,()=>HideEntry(key,name));
    void HiddenList()
    {
        if(cfg.Hidden.Count==0)return;
        Group($"Скрытые · {cfg.Hidden.Count}",()=>{
            Add(T("Скрытие меняет только список и показ заряда. Сопряжения и подсветка сохраняются.",13,Gray));
            foreach(var pair in cfg.Hidden.OrderBy(x=>x.Value))
                Add(Row(pair.Value,"",B("Вернуть",()=>{
                    cfg.Hidden.Remove(pair.Key);SaveList();
                    if(pair.Key.StartsWith("bt:")){rescan=true;_=Scan();}
                })));
        });
    }
    void Parts(bool system)
    {
        var visible=parts.Where(p=>!cfg.Hidden.ContainsKey(p.Key)&&
            (system||p.Category!="USB")).ToArray();
        if(inventoryError!="")Add(T(inventoryError,13,Peach));
        var query=Box(system?queryText:"",220);
        var list=new StackPanel();
        void Filter()
        {
            list.Children.Clear();
            var results=visible.Where(x=>(Components.Title(x)+" "+x.Raw+" "+Components.Description(x.Category)).Contains(query.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)).ToArray();
            foreach(var part in results.Where(x=>x.Category!="USB")){
                var actions=Bar();
                if(part.Category=="Монитор")actions.Children.Add(B("Настроить",()=>Go(3)));
                if(part.Name.Contains("BL.9BWWR.327"))actions.Children.Add(B("Подсветка",()=>Go(4)));
                actions.Children.Add(IconButton("\uE946","Что это?",()=>MessageBox.Show(Components.Description(part.Category),Components.Title(part))));
                actions.Children.Add(RemoveEntry(part.Key,part.Category=="Оперативная память"?part.Name+" · "+part.Data:part.Name));
                string info=part.Category is "Оперативная память" or "Накопитель"?string.Join(" · ",part.Data.Split(" · ").Skip(1)):part.Data;
                var card=Row(Components.Title(part),part.Name+(info==""?"":"\n"+info),actions);
                card.ToolTip=Components.Description(part.Category);
                list.Children.Add(card);
            }
            var usb=results.Where(x=>x.Category=="USB").ToArray();
            if(usb.Length>0){
                var devices=new StackPanel();
                devices.Children.Add(T(Components.Description("USB"),13,Gray));
                foreach(var group in usb.GroupBy(p=>p.Name).OrderBy(g=>g.Key)){
                    if(group.Count()==1){
                        var p=group.First();
                        devices.Children.Add(Row(p.Name,"USB",RemoveEntry(p.Key,p.Name)));
                    }else{
                        var children=new StackPanel();
                        int n=0;
                        foreach(var p in group)children.Children.Add(Row("Устройство "+(++n),"",RemoveEntry(p.Key,p.Name)));
                        devices.Children.Add(Disclosure(group.Key+" × "+group.Count(),children));
                    }
                }
                list.Children.Add(Disclosure($"USB · контроллеры, концентраторы и устройства ({usb.Length})",devices));
            }
            if(list.Children.Count==0)list.Children.Add(T(readingParts?"Поиск…":"Ничего не найдено",14,Gray));
        }
        if(system)
        {
            query.TextChanged+=(_,_)=>{queryText=query.Text;Filter();};
            var reload=IconButton("\uE72C","Обновить",()=>{});
            var label=T("Поиск  ",13,Gray);
            reload.Click+=async(_,_)=>{reload.IsEnabled=false;label.Text="Поиск…";await Inventory();};
            Add(Toolbar("Комплектующие",label,query,reload));
        }
        if(system)HiddenList();
        Add(list);Filter();
    }
    readonly Dictionary<string,(string name,bool connected)> pairedDevices=[];
    void Wireless()
    {
        var radio=cells.Find(b=>b.Key=="radio");
        var scan=B(searching?"Поиск…":"Найти рядом",async()=>await Nearby());
        scan.IsEnabled=!searching;
        Add(Toolbar("Bluetooth · "+(radio?.Status??"Проверка…"),scan,B("Добавить в Windows",()=>Open("ms-settings:bluetooth"))));
        var entries=VisibleCells().Where(b=>!Usb(b)&&b.Key!="radio").ToList();
        foreach(var (id,info) in pairedDevices)
        {
            var key=Catalog.BatteryKey(id);
            if(cfg.Hidden.ContainsKey(key)||entries.Any(b=>Catalog.BatteryKey(b.Key)==key))continue;
            entries.Add(new(id,info.name,null,info.connected?"Подключено":"Нет связи",0));
        }
        var paired=entries.GroupBy(b=>Catalog.BatteryKey(b.Key)).ToArray();
        foreach(var group in paired.OrderBy(x=>x.First().Status=="Нет связи"))
        {
            var b=group.First();
            var name=Catalog.Name(b.Name.Split(" · BLE ")[0].Replace(" · Classic",""));
            if(name=="")name="Устройство Bluetooth";
            var levels=group.Where(x=>x.Fresh!=null).Select(Number).ToArray();
            var status=b.Status=="Нет связи"?"Нет связи":b.Status.StartsWith("Сбой")?"Последнее чтение":"Подключено";
            var hint=(b.Name.EndsWith(" · Classic")?"Classic":"BLE")+" · "+status;
            if(levels.Length>0)hint+=" · "+string.Join(" / ",levels);
            var actions=Bar();
            if(levels.Length>0)actions.Children.Add(B("Батареи",()=>Go(1)));
            actions.Children.Add(RemoveEntry(group.Key,name));
            Add(DeviceRow(name,hint,actions));
        }
        Lamps();
        if(searchStatus!="")Add(Caption(searchStatus));
        foreach(var pair in nearby.Where(p=>!cfg.Hidden.ContainsKey(p.Key)))
        {
            var actions=Bar();
            if(lampChoices.TryGetValue(pair.Key,out var address))
            {
                for(int slot=0;slot<2;slot++)
                {
                    int target=slot;
                    if(room[target]!=null)continue;
                    actions.Children.Add(B(target==0?"Слева":"Сзади",()=>{
                        if(cfg.LampIds.Contains(address)||room[target]!=null)return;
                        if(MessageBox.Show($"Подключить свою лампу «{pair.Value}»? Убедитесь, что рядом включена только нужная лампа.","Brenido",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                        cfg.LampIds[target]=address;cfg.LampSync[target]=true;
                        cfg.LampLevels[target]=100;cfg.LampScenes[target]=null;
                        room[target]=new RoomLamp(address,target,true,null);
                        nearby.Remove(pair.Key);lampChoices.Remove(pair.Key);cfg.Save();RefreshList();
                    }));
                }
            }
            actions.Children.Add(RemoveEntry(pair.Key,pair.Value));
            Add(DeviceRow(pair.Value,"BLE · рядом",actions));
        }
    }
    void Lamps()
    {
        for(int j=0;j<room.Length;j++)
        {
            int id=j;
            var key="lamp:"+Discovery.Hash(cfg.LampIds[id].ToString());
            if(room[id]==null||cfg.Hidden.ContainsKey(key))continue;
            var state=T(room[id].Status,13,Mint);state.Margin=new(0,0,10,0);
            meters.Add(()=>state.Text=room[id].Status);
            Add(DeviceRow(lampNames[id],"Raingel · Bluetooth",Bar(state,B("Подсветка",()=>Go(4)),B("Отвязать",()=>{
                if(MessageBox.Show("Убрать привязку лампы в Brenido?","Brenido",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                room[id]?.Dispose();room[id]=null;cfg.LampIds[id]=0;cfg.LampSync[id]=false;cfg.LampScenes[id]=null;
                initialLamps=null;cfg.Save();RefreshList();
            }),RemoveEntry(key,lampNames[id]))));
        }
        pulse.Start();
    }
    async Task Nearby()
    {
        if(searching)return;
        searching=true;nearby.Clear();lampChoices.Clear();searchStatus="Поиск BLE · 7 секунд";
        if(page==0&&filter==3)RefreshList();
        BluetoothLEAdvertisementWatcher watcher=null;
        var found=new System.Collections.Concurrent.ConcurrentDictionary<ulong,string>();
        void Seen(BluetoothLEAdvertisementWatcher sender,BluetoothLEAdvertisementReceivedEventArgs e)
        {
            var name=Catalog.Name(e.Advertisement.LocalName);
            if(name!=""&&found.Count<60)found[e.BluetoothAddress]=name;
        }
        try
        {
            watcher=new(){ScanningMode=BluetoothLEScanningMode.Active};
            watcher.Received+=Seen;watcher.Start();
            await Task.Delay(7000);
            if(watcher.Status==BluetoothLEAdvertisementWatcherStatus.Aborted)throw new IOException();
            foreach(var (address,name) in found)
            {
                var mac=address.ToString("X12");
                if(cfg.LampIds.Contains(address)||pairedDevices.Keys.Concat(cells.Select(b=>b.Key)).Any(id=>id.Replace(":","").Contains(mac,StringComparison.OrdinalIgnoreCase)))continue;
                var key="near:"+Discovery.Hash(mac);
                nearby[key]=name;
                if(name=="VC-BLELIGHT"&&address!=0)lampChoices[key]=address;
            }
            searchStatus=nearby.Keys.Any(k=>!cfg.Hidden.ContainsKey(k))?"Рядом":"Новых BLE-устройств с именем не найдено";
        }
        catch{searchStatus="Поиск недоступен. Проверьте Bluetooth в Windows.";}
        finally
        {
            if(watcher!=null){watcher.Received-=Seen;try{watcher.Stop();}catch{}}
            searching=false;
            if(!exit&&page==0&&filter==3)RefreshList();
        }
    }
}

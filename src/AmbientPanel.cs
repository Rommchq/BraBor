partial class Shell
{
    void AmbientPanel()
    {
        var o=cfg.Ambient;
        void Save()
        {
            cfg.Save();
            if(ambient!=null)ambient.Options=o with {Zones=[..o.Zones],LampZones=[..o.LampZones]};
        }
        var state=T(ambient?.Status??ambientMessage,13,Mint);
        Add(Bar(ambient==null?B("Включить",()=>StartAmbient(),true):B("Остановить",StopAmbient,true),state));
        var names=PreviewZones(state);
        void Pick(string label,string hint,string[] choices,int index,Action<int> set)
        {
            var bar=Bar();
            for(int i=0;i<choices.Length;i++)
            {
                int id=i;
                bar.Children.Add(B(choices[i],()=>{set(id);Save();Go(8);},i==index));
            }
            Add(Row(label,hint,bar));
        }
        Pick("Режим",new[]{"Общий цвет сцены","События CS2 и вспышки на экране","Отдельные участки экрана"}[o.Mode],
            ["Кино","Игры","Зоны"],o.Mode,i=>o.Mode=i);
        if(o.Mode==2)
            Pick("Корпус относительно экрана",o.Layout==0?"Назначьте зоны ниже":"Клавиатура под монитором",
                ["Вручную","Слева","Справа","Снизу"],o.Layout,i=>o.Layout=i);
        Group("Монитор и зоны",()=>{
            var displays=Forms.Screen.AllScreens;
            var monitor=new ComboBox{Width=215,Padding=new(8),IsEnabled=ambient==null,
                ItemsSource=new[]{"Основной"}.Concat(displays.Select((d,i)=>$"{i+1} · {d.Bounds.Width} × {d.Bounds.Height}")).ToArray(),
                SelectedIndex=o.Display==""?0:1+Array.FindIndex(displays,d=>d.DeviceName==o.Display)};
            monitor.SelectionChanged+=(_,_)=>{if(monitor.SelectedIndex>=0){o.Display=monitor.SelectedIndex==0?"":displays[monitor.SelectedIndex-1].DeviceName;Save();}};
            Add(Row("Экран",ambient==null?"":"Для смены остановите захват",monitor));
            if(o.Mode!=2){Add(T("Выберите «Зоны» для раздельного управления.",13,Gray));return;}
            for(int i=0;i<names.Length;i++)
            {
                int id=i;
                if(id<6&&o.Layout!=0)continue;
                var box=new ComboBox{ItemsSource=new[]{"Весь экран","Слева","Сверху","Справа","Снизу","Центр"},SelectedIndex=o.Zone(id),Width=160,Padding=new(8)};
                box.SelectionChanged+=(_,_)=>{
                    if(box.SelectedIndex<0)return;
                    if(id<6)o.Zones[id]=box.SelectedIndex;else o.LampZones[id-6]=box.SelectedIndex;
                    Save();
                };
                Add(Row(id<6?names[id]:lampNames[id-6],"",box));
            }
        });
        if(room.Any(x=>x!=null))Group("Лампы Raingel",RoomControls);
        Pick("Частота","Кадров в секунду",["5","10","15"],Array.IndexOf(new[]{5,10,15},o.Rate),i=>o.Rate=new[]{5,10,15}[i]);
        void Range(string label,int min,int max,int value,string unit,Action<int> set)
        {
            var slider=new Slider{Minimum=min,Maximum=max,Value=value,Width=190,VerticalAlignment=VerticalAlignment.Center,IsSnapToTickEnabled=true,TickFrequency=unit==" мс"?10:1};
            var text=T(value+unit,14,Mint);text.Width=75;text.TextAlignment=TextAlignment.Right;
            slider.ValueChanged+=(_,_)=>{int v=(int)slider.Value;set(v);text.Text=v+unit;if(ambient!=null)ambient.Options=o with {Zones=[..o.Zones],LampZones=[..o.LampZones]};};
            slider.ValueChanged+=(_,_)=>saveLater.Start();
            Add(Row(label,"",Bar(slider,text)));
        }
        Range("Интенсивность",10,200,o.Gain,"%",v=>o.Gain=v);
        Range("Плавность",0,1000,o.Smooth," мс",v=>o.Smooth=v);
        void Toggle(string name,bool value,Action<bool> set)
        {
            var box=new CheckBox{IsChecked=value,Content=name,Foreground=White,Margin=new(4,8,18,8)};
            box.Click+=(_,_)=>{set(box.IsChecked==true);Save();};
            Add(box);
        }
        Group("Цвет и яркость",()=>{
            Range("Теплота",-30,30,o.Warmth,"%",v=>o.Warmth=v);
            Range("Насыщенность",50,200,o.Saturation,"%",v=>o.Saturation=v);
            Range("Свет в тенях",0,45,o.Lift,"%",v=>o.Lift=v);
            Range("Минимум",0,40,Math.Min(40,o.Min),"%",v=>o.Min=v);
            Range("Максимум",40,100,Math.Max(40,o.Max),"%",v=>o.Max=v);
            Toggle("Пропускать чёрные полосы",o.Bars,v=>o.Bars=v);
            Toggle("Смягчать резкие вспышки",o.Limit,v=>o.Limit=v);
        });
        Group("Игры и автозапуск",()=>{
            Toggle("Запускать живую подсветку вместе с BraBor",cfg.ResumeScreen,v=>{
                if(v)cfg.RestoreLights=true;
                RememberScreen(v);
            });
            Toggle("Включать, пока окно игры активно",o.Auto,v=>o.Auto=v);
            var list=Box(o.Games,380);
            Add(Bar(list,B("Сохранить",()=>{o.Games=list.Text;Save();list.Text=o.Games;})));
            Add(T("Имена процессов через запятую. После выхода вернётся прежняя подсветка.",13,Gray));
            Add(T("CS2 · урон, здоровье и результат раунда в режиме «Игры». Для остальных игр используется изображение.",13,Gray));
        });
        Add(T("Кадры обрабатываются на ПК. Мышь сохраняет цвет. Микрофон переключается кнопкой.",12,Gray));
    }
    readonly DispatcherTimer saveLater=new(){Interval=TimeSpan.FromMilliseconds(350)};
    string[] PreviewZones(TextBlock state)
    {
        var colors=new System.Windows.Controls.Primitives.UniformGrid{Columns=room.Any(l=>l!=null)?8:6,Margin=new(0,12,0,12)};
        var samples=new List<Border>();
        string[] names=["ARGB 1","ARGB 2","ARGB 3","DDR5 A","DDR5 B","KD68B"];
        if(room.Any(l=>l!=null))names=[..names,"Слева","Сзади"];
        foreach(var name in names)
        {
            var tile=new Border{CornerRadius=new(8),Height=36,Background=Card,Margin=new(0,0,6,0)};
            samples.Add(tile);
            var col=new StackPanel();col.Children.Add(tile);col.Children.Add(T(name,12,Gray));colors.Children.Add(col);
        }
        Add(colors);
        if(ambient!=null)
        {
            meters.Add(()=>{
                if(ambient==null)return;
                state.Text=ambient.Status;
                if(ambient.Output is {} output)for(int i=0;i<samples.Count;i++)samples[i].Background=i<6?new SolidColorBrush(output[i]):room[i-6]?.Enabled!=true?Card:new SolidColorBrush(SyncLighting.Scale(output[i],room[i-6].Level));
            });
            pulse.Start();
        }
        return names;
    }
}

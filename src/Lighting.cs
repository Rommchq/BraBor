partial class Shell
{
    void ReleaseColor(bool closing=false)
    {
        if(ambient!=null){StopAmbient();return;}
        if(syncing)return;
        if(!closing)try {Task.Run(()=>ram.Apply()).GetAwaiter().GetResult();RememberMemory(null);} catch(Exception e){MessageBox.Show("Возврат DDR5 · "+e.Message);}
        try { headers.Restore([]); if(!closing){cfg.BoardColors.Clear();cfg.Save();} } catch(Exception e) { MessageBox.Show("Возврат RGB · "+e.Message); }
    }
    void VendorRows(TextBox hex,Slider level)
    {
        if(inventory.Any(s=>s.Contains("379A&PID_3901")))
        {
            var info=T("",13,Mint);
            async void SetIndicator(bool restore)
            {
                if(!restore && !Valid(hex.Text)){info.Text="Введите #RRGGBB";return;}
                var c=restore?Colors.Black:(Color)ColorConverter.ConvertFromString(hex.Text);
                byte Scale(byte n)=>(byte)Math.Round(n*level.Value/100);
                string rgb=restore?"restore":$"{Scale(c.R):X2}{Scale(c.G):X2}{Scale(c.B):X2}";
                var action=restore?"Вернуть сохранённый цвет":$"Записать #{rgb}";
                if(MessageBox.Show(action+" в память индикатора HATOR? Ступень 5 · 1400 DPI. Дождитесь повторного чтения.","BraBor · HATOR",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
                info.Text="Проверка…";
                info.Text=(await Task.Run(()=>Pulsar.Indicator(rgb)))?.Status??"Приёмник отключён";
            }
            Add(Row("Мышь","Индикатор DPI",Bar(B("Применить",()=>SetIndicator(false),true),B("Вернуть",()=>SetIndicator(true)))));
            Add(Bar(B("Проверить",async()=>{
                info.Text="Чтение…";
                info.Text=(await Task.Run(()=>Pulsar.Read(null,true)))?.Status??"Приёмник отключён";
            }),info));
        }
    }
}

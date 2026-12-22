partial class Shell
{
    readonly NativeRam ram=new();
    void RamControls(TextBox hex,Slider level,EffectSelection effect)
    {
        if(inventory.Count(x=>x.Contains("BL.9BWWR.327"))!=2) return;
        var status=T("",13,Mint);
        var left=new CheckBox{Content="Планка 1",ToolTip="0x71",Foreground=White,IsChecked=true,Margin=new(8)};
        var right=new CheckBox{Content="Планка 2",ToolTip="0x73",Foreground=White,IsChecked=true,Margin=new(8)};
        var controls=Bar(left,right);
        async void Run(string mode)
        {
            try
            {
                if(mode=="release"){status.Text=await Task.Run(()=>ram.Apply()); RememberMemory(null); return;}
                if(!Valid(hex.Text)) throw new IOException("Введите #RRGGBB");
                var c=(Color)ColorConverter.ConvertFromString(hex.Text);
                var factor=mode=="off"?0:level.Value/100;
                byte Scale(byte n)=>(byte)Math.Round(n*factor);
                var color=NativeRam.Pack(Color.FromRgb(Scale(c.R),Scale(c.G),Scale(c.B)));
                Dictionary<int,uint> target=new();
                if(left.IsChecked==true) target[0]=color;
                if(right.IsChecked==true) target[1]=color;
                status.Text=mode=="test"?"Тест · 10 секунд с возвратом":"Передача цвета…";
                var style=effect.Output(Color.FromRgb(Scale(c.R),Scale(c.G),Scale(c.B)),(int)Math.Round(level.Value));
                status.Text=await Task.Run(()=>ram.Apply(target,style));RememberMemory(target,style);
            }
            catch(Exception e){status.Text=e.Message;}
        }
        foreach(var b in new[]{B("Применить",()=>Run("hold"),true),B("Выключить",()=>Run("off")),B("Вернуть",()=>Run("release"))})
            controls.Children.Add(b);
        Add(Row("Оперативная память","DDR5"));
        Add(controls);Add(status);
    }
}

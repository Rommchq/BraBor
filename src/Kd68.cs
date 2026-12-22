using HidSharp;

sealed class Kd68:IDisposable
{
    readonly object gate=new();
    HidStream stream;
    Timer timer;
    byte[][] frame;
    Strip effect;
    internal Action<string> Failed;
    internal static byte[][] Reports(Color color)
    {
        // KD68B expects two banks. The second bank is blank, but completes the frame.
        var result=new byte[10][];
        for(byte i=0;i<10;i++)
        {
            var b=result[i]=new byte[64];
            b[0]=1;b[1]=15;b[2]=(byte)(i/8);b[4]=(byte)(i%8);
            b[5]=i switch{7=>18,9=>45,_=>(byte)54};
            if(i<8)for(int j=6;j<6+b[5];j+=3){b[j]=color.R;b[j+1]=color.G;b[j+2]=color.B;}
        }
        return result;
    }
    internal void ScreenFrame(Color c)
    {
        lock(gate)
        {
            if(stream==null)throw new IOException("KD68B отключена");
            effect=Strip.From(c);
            frame=Reports(c);
            Send();
            timer.Change(220,Timeout.Infinite);
        }
    }
    void Send()
    {
        if(effect.Mode!=1)frame=Reports(effect.At(Strip.Now));
        foreach(var b in frame)
        {
            stream.Write(b);
            var ack=stream.Read();
            if(ack.Length!=64||ack[0]!=1||ack[1]!=15)throw new IOException("KD68B не подтвердила кадр");
        }
    }
    void Tick(object source)
    {
        lock(gate)
        {
            if(source!=stream)return;
            try{Send();timer.Change(effect.Mode==1?220:55,Timeout.Infinite);}
            catch(Exception e){Dispose();Failed?.Invoke(e.Message);}
        }
    }
    internal string Set(Color color,bool undo,Strip style=null)
    {
        lock(gate)
        {
            if(undo){Dispose();return "Профиль клавиатуры";}
            if(Process.GetProcessesByName("Dark Project").Length>0)throw new IOException("Закройте Dark Project");
            try
            {
                if(stream==null)
                {
                    stream=DirectRgb.Device(true).Open();
                    stream.WriteTimeout=stream.ReadTimeout=600;
                    timer=new Timer(Tick,stream,Timeout.Infinite,Timeout.Infinite);
                }
                effect=style??Strip.From(color);
                frame=Reports(color);
                Send();
                timer.Change(effect.Mode==1?220:55,Timeout.Infinite);
                return "KD68B · USB";
            }
            catch{Dispose();throw;}
        }
    }
    public void Dispose()
    {
        lock(gate){timer?.Dispose();timer=null;stream?.Dispose();stream=null;}
    }
}

partial class Shell
{
    readonly Kd68 kd=new();
    bool changingKeyboard;
    int keysVersion;
    async Task<string> SetKeys(Color c,bool restore,Strip style=null)
    {
        keysVersion++;
        var result=await Task.Run(()=>kd.Set(c,restore,style));
        cfg.KeyEffect=restore?null:style;
        cfg.HeldKeys=restore?null:c.ToString()[3..];
        cfg.Save();
        return result;
    }
    async void ResumeKeys()
    {

        if(cfg.HeldKeys is not string hex || !Valid("#"+hex))return;
        var version=keysVersion;
        var token=lifetime.Token;
        foreach(int delay in new[]{0,1500,4000,8000})
        {
            try
            {
                await Task.Delay(delay,token);
                if(version!=keysVersion||syncing||!cfg.RestoreLights)return;
                var color=(Color)ColorConverter.ConvertFromString("#"+hex);
                var result=await Task.Run(()=>kd.Set(color,false,cfg.KeyEffect),token);
                Audit.Write("RGB запуск · "+result+" #"+hex);return;
            }
            catch(OperationCanceledException){return;}
            catch(Exception e){Audit.Write("KD68B "+e.Message);}
        }
    }
    void KeyboardControls(TextBox hex,Slider level,EffectSelection effect)
    {
        var status=T("",13,Gray);
        async void Run(bool restore,bool off=false)
        {
            if(changingKeyboard||syncing)return;
            changingKeyboard=true;
            try
            {
                if(!restore && !off && !Valid(hex.Text))throw new IOException("Введите #RRGGBB");
                var color=off||restore?Colors.Black:SyncLighting.Scale((Color)ColorConverter.ConvertFromString(hex.Text),(int)Math.Round(level.Value));
                status.Text=await SetKeys(color,restore,effect.Output(color,(int)Math.Round(level.Value)));
            }
            catch(Exception e){status.Text=e.Message;}
            finally{changingKeyboard=false;}
        }
        Add(Row("Клавиатура","KD68B",Bar(B("Применить",()=>Run(false),true),B("Выключить",()=>Run(false,true)),B("Вернуть",()=>Run(true)))));
        Add(status);
    }
}

record AmbientOptions
{
    public int Mode {get;set;}=0;
    public int Rate {get;set;}=10;
    public int Smooth {get;set;}=180;
    public int Min {get;set;}=3;
    public int Max {get;set;}=85;
    public int Gain {get;set;}=115;
    public bool Bars {get;set;}=true;
    public bool Limit {get;set;}=true;
    public bool Auto {get;set;}
    public string Games {get;set;}="cs2";
    public string Display {get;set;}="";
    public int Layout {get;set;}
    public int Warmth {get;set;}=6;
    public int Lift {get;set;}
    public int Saturation {get;set;}=108;
    public int[] LampZones {get;set;}=[1,0];
    public int[] Zones {get;set;}=[1,2,3,1,3,4];
    internal bool Valid=>Mode is >=0 and <=2 && Rate is 5 or 10 or 15 && Smooth is >=0 and <=1000 &&
        Min is >=0 and <=40 && Max is >=40 and <=100 && Gain is >=10 and <=200 && Games!=null &&
        Display!=null && Layout is >=0 and <=3 && Warmth is >=-30 and <=30 && Lift is >=0 and <=45 && Saturation is >=50 and <=200 && LampZones?.Length==2 && LampZones.All(i=>i>=0 && i<6) && Zones?.Length==6 && Zones.All(i=>i>=0 && i<6);
    internal int Zone(int i)
    {
        if(Mode!=2)return 0;
        if(i>=6)return LampZones[i-6];
        if(Layout==0)return Zones[i];
        if(i==5)return 4;
        return Layout switch{1=>1,2=>3,_=>4};
    }
    internal bool Match(string exe)=>!string.IsNullOrEmpty(exe) && Games.Split(',',StringSplitOptions.TrimEntries)
        .Any(g=>string.Equals(Path.GetFileNameWithoutExtension(g),exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?Path.GetFileNameWithoutExtension(exe):Path.GetFileName(exe),StringComparison.OrdinalIgnoreCase));
}

static class AmbientMath
{
    // Full scene, left, top centre, right, bottom, centre.
    internal static Color[] Sample(byte[] bgra,int w,int h,bool crop)
    {
        if(w<1||h<1||bgra.Length!=checked(w*h*4))throw new InvalidDataException();
        bool Dark(int x,int y)
        {
            int p=(y*w+x)*4;
            return Math.Max(bgra[p],Math.Max(bgra[p+1],bgra[p+2]))<13;
        }
        bool Row(int y){int n=0;for(int x=0;x<w;x++)if(!Dark(x,y)&&++n>w/12)return false;return true;}
        bool Col(int x){int n=0;for(int y=0;y<h;y++)if(!Dark(x,y)&&++n>h/12)return false;return true;}
        int top=0,left=0;
        if(crop)
        {
            while(top<h/4&&Row(top)&&Row(h-top-1))top++;
            while(left<w/4&&Col(left)&&Col(w-left-1))left++;
        }
        int width=w-2*left,height=h-2*top;
        Color Average(int x1,int y1,int x2,int y2)
        {
            // Keep the strongest family of hues without allowing white UI or tiny highlights to dominate.
            Span<double> mass=stackalloc double[12];
            Span<double> rr=stackalloc double[12],gg=stackalloc double[12],bb=stackalloc double[12];
            mass.Clear();rr.Clear();gg.Clear();bb.Clear();
            double r=0,g=0,b=0,total=0,light=0;
            int count=0;
            for(int y=top+height*y1/100;y<top+height*y2/100;y++)
            for(int x=left+width*x1/100;x<left+width*x2/100;x++)
            {
                int i=(y*w+x)*4;
                int red=bgra[i+2],green=bgra[i+1],blue=bgra[i];
                int hi=Math.Max(red,Math.Max(green,blue)),chroma=hi-Math.Min(red,Math.Min(green,blue));
                double weight=0.25+Math.Min(1,hi/100d)+chroma/80d;
                r+=red*weight;g+=green*weight;b+=blue*weight;total+=weight;
                light+=hi;count++;
                if(chroma<24||hi<36)continue;
                double hue=hi==red?(green-blue)/(double)chroma:hi==green?2+(blue-red)/(double)chroma:4+(red-green)/(double)chroma;
                int bin=((int)Math.Round(hue*2)+12)%12;
                double m=Math.Min(1,chroma/95d);
                mass[bin]+=m;rr[bin]+=m*red;gg[bin]+=m*green;bb[bin]+=m*blue;
            }
            if(count==0)return Colors.Black;
            double best=0,second=0;
            int id=0;
            for(int j=0;j<12;j++)
            {
                double n=mass[j]+.45*(mass[(j+11)%12]+mass[(j+1)%12]);
                if(n>best){best=n;id=j;}
            }
            for(int j=0;j<12;j++)if(Math.Abs(j-id) is >1 and <11)second=Math.Max(second,mass[j]);
            double influence=Math.Min(.73,best/count*2.7)*Math.Clamp((best-second)/(.18*count),0,1);
            double shade=Math.Clamp(light/count/40,0.12,1);
            byte Channel(double sum,Span<double> bins)
            {
                double mean=sum/total;
                double main=best>0?(bins[id]+.45*(bins[(id+11)%12]+bins[(id+1)%12]))/best:mean;
                return (byte)Math.Clamp(Math.Round((mean+(main-mean)*influence)*shade),0,255);
            }
            return Color.FromRgb(Channel(r,rr),Channel(g,gg),Channel(b,bb));
        }
        return [Average(0,0,100,100),Average(0,4,22,96),Average(35,0,65,22),
            Average(78,4,100,96),Average(12,78,88,100),Average(30,30,70,70)];
    }

    internal static Color Tone(Color input,AmbientOptions opt)
    {
        double peak=Math.Max(input.R,Math.Max(input.G,input.B));
        if(peak==0)return Colors.Black;
        double floor=Math.Min(input.R,Math.Min(input.G,input.B));
        double chroma=peak-floor;
        // Scale HSV saturation at fixed hue. Never clip one colour channel independently.
        double strength=opt.Saturation/100d;
        if(strength>1)strength=1+(strength-1)*Math.Min(1,chroma/18);
        double saturation=chroma==0?1:Math.Min(strength,peak/chroma);
        double lift=opt.Lift/100d;
        double value=peak+lift*(255-peak)*peak/(peak+52);
        double warmth=opt.Warmth/100d;
        byte Scale(byte c,double gain)=>(byte)Math.Clamp(Math.Round((peak-(peak-c)*saturation)*value/peak*gain),0,255);
        return Color.FromRgb(Scale(input.R,1+Math.Min(0,warmth)),Scale(input.G,1-Math.Abs(warmth)*.31),Scale(input.B,1-Math.Max(0,warmth)));
    }
    internal static Color Filter(Color old,Color target,AmbientOptions o,double ms)
    {
        int peak=Math.Max(target.R,Math.Max(target.G,target.B));
        double value=Math.Clamp(peak*o.Gain/100d,o.Min*2.55,o.Max*2.55);
        double k=o.Smooth==0?1:1-Math.Exp(-ms/o.Smooth);
        double step=o.Limit?Math.Clamp(ms*.35,1,70):255;
        byte Channel(byte a,byte b)
        {
            double goal=peak==0?value:b*value/peak;
            return (byte)Math.Clamp(Math.Round(a+Math.Clamp((goal-a)*k,-step,step)),0,255);
        }
        return Color.FromRgb(Channel(old.R,target.R),Channel(old.G,target.G),Channel(old.B,target.B));
    }
}

sealed class GameCues
{
    internal record State(int Health,bool Hit,bool Won);
    internal static State Parse(JsonElement json)
    {
        var p=json.GetProperty("player");
        int health=p.GetProperty("state").GetProperty("health").GetInt32();
        if(health is <0 or >100)throw new InvalidDataException();
        bool hit=json.TryGetProperty("previously",out var prev)&&prev.TryGetProperty("player",out var old)&&
            old.TryGetProperty("state",out var state)&&state.TryGetProperty("health",out var hp)&&hp.GetInt32()>health;
        bool won=json.TryGetProperty("round",out var round)&&round.TryGetProperty("win_team",out var team)
            && p.TryGetProperty("team",out var mine)&&team.GetString()==mine.GetString()&&mine.GetString() is "CT" or "T";
        return new(health,hit,won);
    }
    long win,hit,update,flash,police,lastSignal;
    int health=100,signal,previous;
    bool won;
    internal void Update(State s,long now)
    {
        if(s.Won&&!won)win=now+2000;
        if(s.Hit)hit=now+400;
        won=s.Won;health=s.Health;update=now;
    }
    internal Color? Detect(Color[] c,long t)
    {
        Color scene=c[0];
        int brightness=(scene.R+scene.G+scene.B)/3;
        if(previous>0 && brightness>previous+72 && scene.R>175 && scene.R>scene.B*2 && scene.G>65)flash=t+300;
        previous=brightness;
        int hue=scene.R>90&&scene.R>scene.B*2&&scene.R>scene.G*1.6?1:
            scene.B>90&&scene.B>scene.R*2&&scene.B>scene.G*1.6?-1:0;
        if(hue!=0)
        {
            if(signal==-hue&&t-lastSignal<900)police=t+1000;
            signal=hue;lastSignal=t;
        }
        if(t<win)return Color.FromRgb(255,(byte)(140+75*Math.Sin(t*.009)),0);
        if(t<hit)return Colors.Red;
        if(health is >0 and <=25 && t-update<3500)return Color.FromRgb((byte)(145+100*Math.Sin(t*.007)),0,0);
        if(t<flash)return Colors.OrangeRed;
        if(t<police)return (t/350)%2==0?Colors.Red:Colors.Blue;
        return null;
    }
}

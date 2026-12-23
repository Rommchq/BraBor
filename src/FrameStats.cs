using System.Globalization;
using Microsoft.VisualBasic.FileIO;

record FrameStats(int Count,double Fps,double Low,double P99)
{
    internal double LowPointOne {get;init;}
    internal static FrameStats Measure(IEnumerable<double> millis)
    {
        var times=millis.Where(x=>double.IsFinite(x)&&x>0).OrderDescending().ToArray();
        if(times.Length<100)throw new InvalidDataException("Для расчёта нужно не менее 100 кадров.");
        int n=(int)Math.Ceiling(times.Length*.01);
        return new(times.Length,1000/times.Average(),RustMeter.frame_lows(times,(nuint)times.Length,10),times[n-1]){LowPointOne=RustMeter.frame_lows(times,(nuint)times.Length,1)};
    }
    internal static int Column(string[] fields,params string[] candidates){
        foreach(var name in candidates){
            int index=Array.FindIndex(fields,x=>string.Equals(x.Trim().Trim('"'),name,StringComparison.OrdinalIgnoreCase));
            if(index>=0)return index;
        }
        return -1;
    }
    internal static FrameStats Read(string file)
    {
        if(new FileInfo(file).Length>64*1024*1024)throw new IOException("Максимум 64 МБ");
        using var csv=new TextFieldParser(file);
        csv.SetDelimiters(",");
        var header=csv.ReadFields()??throw new InvalidDataException();
        int column=Column(header,"MsBetweenPresents","FrameTime","MsBetweenDisplayChange");
        if(column<0)throw new InvalidDataException("Нужен CSV PresentMon с длительностью кадров");
        int process=Column(header,"ProcessID"),chain=Column(header,"SwapChainAddress");
        var groups=new Dictionary<(string,string),List<double>>();
        while(!csv.EndOfData){
            var row=csv.ReadFields();
            if(row.Length!=header.Length||!double.TryParse(row[column],NumberStyles.Float,CultureInfo.InvariantCulture,out double t)||!double.IsFinite(t)||t<=0)continue;
            var key=(process<0?"":row[process],chain<0?"":row[chain]);
            if(!groups.TryGetValue(key,out var data))groups[key]=data=[];
            data.Add(t);
        }
        return Measure(groups.Values.MaxBy(x=>x.Count)??[]);
    }
}

partial class Shell
{
    void PerformancePanel()
    {
        Group("Производительность игры",()=>{
            var result=T("Выберите запись PresentMon. Если потоков несколько, используется поток с наибольшим числом кадров.",13,Gray);
            FrameStats previous=null;
            Add(result);
            Add(B("Открыть CSV",async()=>{
                var file=new Microsoft.Win32.OpenFileDialog{Filter="PresentMon|*.csv"};
                if(file.ShowDialog(this)!=true)return;
                try{
                    var data=await Task.Run(()=>FrameStats.Read(file.FileName));
                    result.Text=$"{data.Count} кадров   ·   {data.Fps:F1} FPS   ·   1% low {data.Low:F1} FPS   ·   0,1% low {data.LowPointOne:F1} FPS   ·   P99 {data.P99:F2} мс";
                    if(previous!=null)result.Text+=$"\nК предыдущей записи    {(data.Fps/previous.Fps-1)*100:+0.0;-0.0;0}% FPS    ·    {(data.Low/previous.Low-1)*100:+0.0;-0.0;0}% 1% low";
                    previous=data;
                }catch(Exception e){result.Text=e.Message;}
            }));
        });
        Group("Диагностика",()=>{
            Add(Row("Оборудование",$"Компонентов и устройств · {parts.Count}",B("Обновить",async()=>await Inventory())));
            foreach(var d in physical)Add(Row(d.Model,d.Features));
            foreach(var l in room)if(l!=null)Add(Row("Raingel",l.Status));
            Add(Row("Оперативная память",MemoryDetected?"Обнаружены две совместимые планки · нужен PawnIO":"Поддерживаемая пара DDR5 не обнаружена"));
            Add(B("Сохранить отчёт без имён и адресов",()=>{
                var dialog=new Microsoft.Win32.SaveFileDialog{Filter="JSON|*.json",FileName="Brenido-diagnostics.json"};
                if(dialog.ShowDialog(this)!=true)return;
                try{
                    File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(new{
                        version=typeof(Shell).Assembly.GetName().Version.ToString(3),
                        osBuild=Environment.OSVersion.Version.Build,
                        processors=Environment.ProcessorCount,
                        categories=parts.GroupBy(x=>x.Category).ToDictionary(x=>x.Key,x=>x.Count()),
                        known=physical.Select(d=>d.Model).Distinct().ToArray(),
                        lamps=room.Count(l=>l!=null),memory=MemoryDetected
                    },new JsonSerializerOptions{WriteIndented=true}));
                }catch(Exception e){MessageBox.Show(e.Message);}
            }));
        });
    }
}

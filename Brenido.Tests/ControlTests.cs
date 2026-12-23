using System.Windows.Media;
using System.Text.Json;

public class ControlTests
{
    [Fact]
    public async Task MemoryRestoreRunsEvenWithoutDebugLogging()
    {
        int calls=0;
        await Shell.RestoreMemoryAsync(()=>{calls++;return Task.FromResult("ok");});
        Assert.Equal(1,calls);
    }
    [Fact]
    public void RustIdleAndTaskSamples()
    {
        try{
            var first=RustMeter.Read(true,true);
            Assert.True(first.data.Total>0);
            Assert.Contains(first.rows,p=>p.Pid==Environment.ProcessId);
            Assert.All(first.rows,p=>Assert.InRange(p.Name.Length,1,260));
            var second=RustMeter.Read(true,true);
            Assert.True(second.data.Count>=second.rows.Length);
            Assert.True(second.data.Down>=0);
            Assert.True(second.data.Available<=second.data.Total);
            Assert.InRange(second.data.Cpu,-1,100);
            Assert.Empty(RustMeter.Read(false,false).rows);
        }finally{RustMeter.pause_metrics();}
    }
    [Theory]
    [InlineData(0,0)]
    [InlineData(20,51)]
    [InlineData(80,204)]
    public void Breath(int floor,int min)
    {
        var strip=new Strip(255,2,5,255,8000,(byte)floor,90);
        Assert.Equal(255,strip.At(0).R);
        Assert.Equal(min,strip.At(4).R);
        Assert.Equal(255,strip.At(8).R);
        Assert.Equal(strip,JsonSerializer.Deserialize<Strip>(JsonSerializer.Serialize(strip)));
    }
    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void NewEffects(byte mode)
    {
        var s=Strip.From(Colors.Cyan,mode) with {Floor=40,PeriodMs=3000};
        Assert.True(s.Valid);
        var values=Enumerable.Range(0,60).Select(i=>s.At(i*.05).B).ToArray();
        Assert.True(values.Distinct().Count()>5);
        Assert.All(values,v=>Assert.InRange(v,(byte)102,byte.MaxValue));
        Assert.False((s with {Floor=100}).Valid);
        Assert.False((s with {PeriodMs=200}).Valid);
    }
    [Fact]
    public void NoLegacyFeatures()
    {
        var data=JsonSerializer.Deserialize<Settings>("""{"LiveWanted":true,"Profiles":[{}],"Ambient":{"Mode":2},"Rules":[{}],"Hex":"#008080","LampIds":[13,14]}""")!;
        var json=JsonSerializer.Serialize(data);
        Assert.Equal("#008080",data.Hex);Assert.Equal(14UL,data.LampIds[1]);
        foreach(string key in new[]{"LiveWanted","Profiles","Ambient","Rules"})Assert.DoesNotContain(key,json);
        Assert.Equal(new byte[]{3,255,0,0},RoomLamp.Packet(Colors.Red));
    }
    [Theory]
    [InlineData("WD_BLACK SN7100 2TB",4,17,"SSD M.2 NVMe")]
    [InlineData("unknown",4,17,"SSD NVMe")]
    [InlineData("unknown",3,11,"HDD SATA")]
    [InlineData("unknown",0,0,"")]
    public void FormFactor(string name,int media,int bus,string expected)=>Assert.Equal(expected,Components.StorageType(name,media,bus));
}

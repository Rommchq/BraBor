using System.Windows.Media;
using System.Xml.Linq;
public class LightingTests
{
    [Theory]
    [InlineData(0,37,32)]
    [InlineData(1,38,64)]
    [InlineData(2,39,128)]
    public void HeaderMask(int zone,int command,int mask)
    {
        var b=DirectRgb.Effect(zone,Color.FromRgb(252,70,2));
        Assert.Equal(64,b.Length);
        Assert.Equal(204,b[0]); Assert.Equal(command,b[1]); Assert.Equal(mask,b[2]);
        Assert.Equal(new byte[]{1,255,0,2,70,252},b[11..17]);
        Assert.All(b[17..],n=>Assert.Equal(0,n));
    }
    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void RejectsOtherHeaders(int z)=>Assert.Throws<ArgumentOutOfRangeException>(()=>DirectRgb.Effect(z,Colors.Red));
    [Fact]
    public void EneOrder()=>Assert.Equal("FFA85D",Convert.ToHexString(Ene.Frame(NativeRam.Pack(Color.FromRgb(255,93,168)))[..3]));
    [Fact]
    public void Overflow()=>Assert.Throws<ArgumentOutOfRangeException>(()=>Ene.Frame(0x1000000));
    [Theory]
    [InlineData("AUDA0-E6K5-0101","010108080000",true)]
    [InlineData("AUDA0-E6K5-0102","010108080000",false)]
    [InlineData("AUDA0-E6K5-0101","010110080000",false)]
    [InlineData("","",false)]
    public void EneRevision(string n,string config,bool ok)=>Assert.Equal(ok,Ene.Known(System.Text.Encoding.ASCII.GetBytes(n),Convert.FromHexString(config)));
    [Theory]
    [InlineData(0,0,54)]
    [InlineData(6,0,54)]
    [InlineData(7,0,18)]
    [InlineData(8,1,54)]
    [InlineData(9,1,45)]
    public void Banks(int i,int bank,int length){
        var b=Kd68.Reports(Colors.Cyan)[i];
        Assert.Equal(64,b.Length);
        Assert.Equal(new byte[]{1,15,(byte)bank,0,(byte)(i%8),(byte)length},b[..6]);
        Assert.All(b[(6+length)..],v=>Assert.Equal(0,v));
        if(bank==1)Assert.All(b[6..],v=>Assert.Equal(0,v));
        else Assert.Equal("00FFFF",Convert.ToHexString(b[6..9]));
    }
    [Theory]
    [InlineData("00000055")]
    [InlineData("00FFFF57")]
    [InlineData("FF8800CE")]
    public void ColorOnly(string value)
    {
        var b=Pulsar.ColorPacket(Convert.FromHexString(value));
        Assert.True(Pulsar.Valid(b,7));
        Assert.Equal("080700003C04"+value,Convert.ToHexString(b[..10]));
        Assert.All(b[10..16],x=>Assert.Equal(0,x));
    }
    [Fact]
    public void BlockBadColor()=>Assert.Throws<InvalidDataException>(()=>Pulsar.ColorPacket([255,136,0,0]));

    [Theory]
    [InlineData(1,32)]
    [InlineData(2,64)]
    [InlineData(4,128)]
    [InlineData(5,160)]
    [InlineData(7,224)]
    public void EnableBuiltinBeforeEveryStaticSelection(int selection,int mask)
    {
        var colors=SyncLighting.Headers(Colors.Cyan).Where(x=>(selection & (1<<x.Key))!=0).ToDictionary();
        var reports=DirectRgb.StaticReports(colors);
        Assert.Equal(colors.Count+2,reports.Count);
        Assert.All(reports,r=>Assert.Equal(64,r.Length));
        Assert.Equal(new byte[]{0xcc,0x32},reports[0][..2]);
        Assert.All(reports[0][2..],n=>Assert.Equal(0,n));
        Assert.Equal(new byte[]{0xcc,0x28,(byte)mask},reports[^1][..3]);
        Assert.Equal(colors.Keys.Select(i=>DirectRgb.Effect(i,Colors.Cyan)),reports.Skip(1).SkipLast(1));
    }
    [Fact]
    public void RejectEmptySelection()=>Assert.Throws<ArgumentException>(()=>DirectRgb.StaticReports([]));
}

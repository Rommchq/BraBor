using System.Windows.Media;
using System.Text.Json;

public class RoomTests
{
    [Theory]
    [InlineData(1,1)]
    [InlineData(2,3)]
    [InlineData(3,4)]
    public void Geometry(int layout,int side)
    {
        var o=new AmbientOptions{Mode=2,Layout=layout};
        Assert.All(Enumerable.Range(0,5),i=>Assert.Equal(side,o.Zone(i)));
        Assert.Equal(4,o.Zone(5));
        Assert.Equal(1,o.Zone(6));
        Assert.Equal(0,o.Zone(7));
        Assert.Equal(0,(o with{Mode=0}).Zone(5));
    }
    [Fact]
    public void DisplayRotation()
    {
        byte[] p=[1,0,0,0,2,0,0,0,3,0,0,0,4,0,0,0,5,0,0,0,6,0,0,0];
        var rotated=DesktopFrame.Rotate(p,3,2,1);
        Assert.Equal(4,rotated[0]);Assert.Equal(1,rotated[4]);
        Assert.Equal(p,DesktopFrame.Rotate(rotated,2,3,3));
    }
    [Fact]
    public void Edge()
    {
        var b=Enumerable.Repeat((byte)255,80*45*4).ToArray();
        for(int y=0;y<45;y++)for(int x=0;x<14;x++){b[(y*80+x)*4+2]=0;b[(y*80+x)*4+1]=0;}
        var c=AmbientMath.Sample(b,80,45,true);
        Assert.True(c[1].B>=245 && c[1].R<30);
        Assert.Equal(Colors.White,c[3]);
        Assert.Equal(Colors.Black,AmbientMath.Sample(new byte[b.Length],80,45,true)[0]);
    }
    [Fact]
    public void Warmth()
    {
        var c=AmbientMath.Tone(Colors.White,new(){Warmth=12});
        Assert.True(c.R>c.G&&c.G>c.B);
        Assert.Equal(new byte[]{3,255,0,0},RoomLamp.Packet(Colors.Red));
    }
}

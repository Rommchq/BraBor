using System.Windows.Media;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

public class MaintenanceTests
{
    [Fact] public void Presets()
    {
        var json=JsonSerializer.Serialize(Scene.BuiltIn);
        Assert.Equal(6,Settings.Merge([Scene.BuiltIn[0]],json).Count);
        Assert.Throws<InvalidDataException>(()=>Settings.Merge([],"[null]"));
    }
    [Fact] public void Csv()
    {
        string file=Path.GetTempFileName();
        try{
            File.WriteAllLines(file,new[]{"ProcessID,SwapChainAddress,MsBetweenPresents","1,a,5"}.Concat(Enumerable.Repeat("2,b,10",100)));
            Assert.Equal(100,FrameStats.Read(file).Fps);
        }finally{File.Delete(file);}
    }
    [Fact] public void Package()
    {
        byte[] exe=[1,2,3];
        string data=JsonSerializer.Serialize(new{tag_name="v3.0.1",draft=false,prerelease=false,assets=new[]{new{
            name="Brenido-Setup.exe",browser_download_url=Releases.Repo+"/releases/download/v3.0.1/Brenido-Setup.exe",
            digest="sha256:"+Convert.ToHexString(SHA256.HashData(exe)),size=3}}});
        var pkg=Releases.Parse(data);
        Assert.True(Releases.Verified(pkg,exe));
        Assert.False(Releases.Verified(pkg,[1,3,2]));
        Assert.Throws<InvalidDataException>(()=>Releases.Parse(data.Replace("github.com","example.org")));
    }
}

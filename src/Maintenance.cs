using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.Win32;

static class Releases
{
    internal record Package(Version Version,string Url,string Hash,long Size);
    static readonly HttpClient http=new(){Timeout=TimeSpan.FromSeconds(45),MaxResponseContentBufferSize=64*1024*1024};
    internal const string Repo="https://github.com/Rommchq/BRENIDO";
    static Releases()=>http.DefaultRequestHeaders.UserAgent.ParseAdd("Brenido/4.0");
    internal static Package Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        string tag=root.GetProperty("tag_name").GetString();
        if(tag==null||!Version.TryParse(tag.TrimStart('v'),out var version)||tag!="v"+version||
           root.GetProperty("prerelease").GetBoolean()||root.GetProperty("draft").GetBoolean())throw new InvalidDataException();
        var asset=root.GetProperty("assets").EnumerateArray().Single(a=>a.GetProperty("name").GetString()=="Brenido-Setup.exe");
        string url=asset.GetProperty("browser_download_url").GetString(),digest=asset.GetProperty("digest").GetString();
        var size=asset.GetProperty("size").GetInt64();
        if(url!=$"{Repo}/releases/download/{tag}/Brenido-Setup.exe"||digest?.Length!=71||
            !digest.StartsWith("sha256:",StringComparison.Ordinal)||!digest[7..].All(Uri.IsHexDigit)||size is <1 or >67108864)
            throw new InvalidDataException();
        return new(version,url,digest[7..],size);
    }
    internal static async Task<Package> Latest(CancellationToken token)
    {
        var json=await http.GetStringAsync("https://api.github.com/repos/Rommchq/BRENIDO/releases/latest",token);
        using var doc=JsonDocument.Parse(json);
        var tag=doc.RootElement.GetProperty("tag_name").GetString();
        if(Version.TryParse(tag?.TrimStart('v'),out var version) && version.Major<4)return null;
        return Parse(json);
    }
    internal static bool Verified(Package pkg,byte[] bytes)=>bytes.Length==pkg.Size&&
        Convert.ToHexString(SHA256.HashData(bytes)).Equals(pkg.Hash,StringComparison.OrdinalIgnoreCase);
    internal static async Task<string> Download(Package pkg,CancellationToken token)
    {
        byte[] bytes=await http.GetByteArrayAsync(pkg.Url,token);
        if(!Verified(pkg,bytes))throw new InvalidDataException();
        var dir=Directory.CreateTempSubdirectory("Brenido-");
        string path=Path.Combine(dir.FullName,"Brenido-Setup.exe");
        await File.WriteAllBytesAsync(path,bytes,token);
        await File.WriteAllTextAsync(path+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n",token);
        return path;
    }
}

partial class Shell
{
    Releases.Package update;
    bool checking;
    async Task CheckUpdate(bool interactive)
    {
        if(checking)return;
        checking=true;
        try{
            var pkg=await Releases.Latest(lifetime.Token);
            if(pkg==null || pkg.Version<=typeof(Shell).Assembly.GetName().Version){
                if(interactive)MessageBox.Show("Новых версий нет.","Brenido");return;
            }
            update=pkg;
            if(!interactive){Toast("Доступна версия "+pkg.Version+" · Настройки");return;}
            if(MessageBox.Show($"Скачать Brenido {pkg.Version} с GitHub и запустить установщик? Приложение закроется.",
                "Обновление",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            var path=await Releases.Download(pkg,lifetime.Token);
            if(exit||syncing){MessageBox.Show("Завершите текущую операцию и повторите обновление.");return;}
            launchAfterExit=path;Quit();
        }catch(OperationCanceledException) when(exit){}
        catch(Exception){if(interactive)MessageBox.Show("Не удалось проверить выпуск или загрузить файл. Откройте раздел «Все версии».");}
        finally{checking=false;}
    }
    internal string launchAfterExit;
    void Maintenance()
    {
        Add(Caption("Обновления"));
        Add(Row(update==null?"BRENIDO 4.0":"Доступна "+update.Version,"GitHub · проверка SHA-256",
            Bar(B("Проверить",async()=>await CheckUpdate(true),true),B("Все версии",()=>Open(Releases.Repo+"/releases")))));
        var check=new CheckBox{Content="Проверять обновления при запуске",IsChecked=cfg.CheckUpdates,Foreground=White,Margin=new(0,4,0,10)};
        check.Click+=(_,_)=>{cfg.CheckUpdates=check.IsChecked==true;cfg.Save();};Add(check);
        Add(Caption("Мои данные"));
        Add(Row("Резервная копия","Для этого ПК. Включает привязки устройств.",
            Bar(B("Сохранить",()=>Transfer(false,false)),B("Восстановить",()=>Transfer(true,false)))));
        Add(Row("Обмен пресетами","Только названия, эффекты и цвета",
            Bar(B("Экспорт",()=>Transfer(false,true)),B("Импорт",()=>Transfer(true,true)))));
    }
    void Transfer(bool read,bool scenes)
    {
        try{
            if(!read){
                var save=new SaveFileDialog{FileName=scenes?"Brenido-scenes.json":"Brenido-backup.json",Filter="JSON|*.json"};
                if(save.ShowDialog(this)!=true)return;
                File.WriteAllText(save.FileName,scenes?JsonSerializer.Serialize(cfg.Scenes):JsonSerializer.Serialize(cfg));
                return;
            }
            var open=new OpenFileDialog{Filter="JSON|*.json"};
            if(open.ShowDialog(this)!=true)return;
            if(new FileInfo(open.FileName).Length>2*1024*1024)throw new InvalidDataException();
            if(scenes){
                var merged=Settings.Merge(cfg.Scenes,File.ReadAllText(open.FileName));
                cfg.Scenes=merged;cfg.Save();MessageBox.Show($"Доступно пресетов — {merged.Count}");return;
            }
            var imported=Settings.Read(open.FileName);
            if(syncing||changingKeyboard){
                MessageBox.Show("Дождитесь завершения смены подсветки.");return;}
            if(MessageBox.Show("Используйте только собственную копию. Приложение перезапустится с сохранёнными настройками и привязками. Продолжить?",
                "Восстановление",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            saveLater.Stop();imported.Save();cfg=imported;launchAfterExit=Environment.ProcessPath;Quit();
        }catch(Exception e){MessageBox.Show("Не удалось обработать файл. "+e.Message,"Brenido");}
    }
}

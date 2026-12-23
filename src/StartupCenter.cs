using Microsoft.Win32;

static class LoginItems
{
    internal const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string Stash=@"Software\Brenido\PausedRun";
    internal const string Delay=@"Software\Brenido\DelayedRun";
    internal record Entry(string Name,string Command,string Bucket,RegistryValueKind Type);
    internal static List<Entry> Read(string key){
        using var root=Registry.CurrentUser.OpenSubKey(key);
        if(root==null)return [];
        var items=new List<Entry>();
        foreach(var n in root.GetValueNames())
            if(!string.IsNullOrWhiteSpace(n)&&root.GetValue(n,null,RegistryValueOptions.DoNotExpandEnvironmentNames) is string s)
                items.Add(new(n,s,key,root.GetValueKind(n)));
        return items;
    }
    internal static void Move(Entry item,string target){
        if(item.Bucket==target||item.Name.Equals("Brenido",StringComparison.OrdinalIgnoreCase))throw new IOException("Этой записью управляют настройки BRENIDO.");
        using var source=Registry.CurrentUser.OpenSubKey(item.Bucket,true)??throw new IOException("Список изменился");
        using var dest=Registry.CurrentUser.CreateSubKey(target);
        if(source.GetValue(item.Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string!=item.Command||dest.GetValue(item.Name)!=null)
            throw new IOException("Запись изменилась. Обновите список.");
        dest.SetValue(item.Name,item.Command,item.Type);
        try{source.DeleteValue(item.Name);}
        catch{dest.DeleteValue(item.Name,false);throw;}
    }
    internal static string FileOf(string raw){
        string s=Environment.ExpandEnvironmentVariables(raw.Trim());
        if(s.StartsWith('"'))return s.Split('"')[1];
        int i=s.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
        return i<0?"":s[..(i+4)];
    }
    internal static async Task Delayed(CancellationToken token){
        if(!Environment.GetCommandLineArgs().Contains("--tray")||new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))return;
        try{
            await Task.Delay(60000,token);
            foreach(var item in Read(Delay)){
                string file=FileOf(item.Command);
                if(!File.Exists(file)||!file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!Path.IsPathFullyQualified(file)||file.StartsWith(@"\\")||file.Equals(Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))continue;
                if(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file)).Length>0)continue;
                var cmd=Environment.ExpandEnvironmentVariables(item.Command.Trim());
                int offset=cmd.StartsWith('"')?file.Length+2:file.Length;
                if(offset>cmd.Length)continue;
                try{Process.Start(new ProcessStartInfo(file,cmd[offset..].Trim()){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)});}catch{}
            }
        }catch(OperationCanceledException){}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
partial class Shell
{
    readonly Dictionary<string,double> launchCost=new(StringComparer.OrdinalIgnoreCase);
    async Task MeasureLaunch(){
        if(!Environment.GetCommandLineArgs().Contains("--tray"))return;
        try{
            var start=DateTime.UtcNow.AddSeconds(-120);
            var events=new Dictionary<int,(string file,double cpu)>();
            var targets=LoginItems.Read(LoginItems.Run).Select(x=>LoginItems.FileOf(x.Command)).Where(x=>x.Length>0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<6;i++){
                await Task.Delay(TimeSpan.FromSeconds(5),lifetime.Token);
                if(gaming)return;
                var measured=await Task.Run(()=>{
                    var samples=new List<(int pid,string file,double cpu)>();
                    foreach(var file in targets){
                        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file))){
                            using(p)try{
                                if(p.StartTime.ToUniversalTime()>=start&&string.Equals(p.MainModule?.FileName,file,StringComparison.OrdinalIgnoreCase))
                                    samples.Add((p.Id,file,p.TotalProcessorTime.TotalMilliseconds));
                            }catch{}
                        }
                    }
                    return samples;
                });
                foreach(var x in measured)events[x.pid]=(x.file,x.cpu);
                foreach(var g in events.Values.GroupBy(x=>x.file))launchCost[g.Key]=g.Sum(x=>x.cpu);
            }
        }catch{}
    }
    void StartPage(){
        Add(Toolbar("При входе в Windows",B("Обновить",()=>Go(6)),B("Все записи Windows",()=>Open("ms-settings:startupapps"))));
        Add(T("Управление записями текущего пользователя. Отложенные приложения запускаются через минуту после входа, если у BRENIDO включён автозапуск.",13,Gray));
        try{
            var records=new[]{LoginItems.Run,LoginItems.Stash,LoginItems.Delay}.SelectMany(LoginItems.Read).ToList();
            foreach(var entry in records.OrderBy(x=>x.Name)){
                var file=LoginItems.FileOf(entry.Command);
                string desc=entry.Bucket==LoginItems.Run?"В автозагрузке":entry.Bucket==LoginItems.Delay?"Через 60 с":"Отключено";
                if(File.Exists(file)){
                    try{var info=FileVersionInfo.GetVersionInfo(file);desc+="   ·   "+(string.IsNullOrWhiteSpace(info.CompanyName)?"Издатель неизвестен":info.CompanyName);
                        using var active=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file)).FirstOrDefault();
                        if(active!=null)desc+=$"   ·   сейчас {MiB(active.WorkingSet64)} МиБ";
                    }catch{}
                }
                void Set(string target){
                    try{
                        if(target==LoginItems.Delay&&(!records.Any(r=>r.Name=="Brenido"&&r.Bucket==LoginItems.Run)||!File.Exists(file)))throw new IOException("Включите автозапуск BRENIDO. Для задержки нужен доступный EXE.");
                        if(MessageBox.Show($"Изменить запуск «{entry.Name}» при следующем входе? Вернуть запись можно на этой вкладке.","BRENIDO",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                        LoginItems.Move(entry,target);Go(6);
                    }catch(Exception e){MessageBox.Show(e.Message,"BRENIDO");}
                }
                if(launchCost.TryGetValue(file,out var cost))desc+=$"  ·  При запуске {cost:N0} мс CPU";
                var actions=Bar();
                if(entry.Name.Contains("security",StringComparison.OrdinalIgnoreCase)||entry.Name.Contains("defender",StringComparison.OrdinalIgnoreCase)||file.StartsWith(Environment.SystemDirectory,StringComparison.OrdinalIgnoreCase))actions.Children.Add(T("Системная запись",12,Gray));
                else if(entry.Name.Equals("Brenido",StringComparison.OrdinalIgnoreCase))actions.Children.Add(B("Настройки",()=>Go(7)));
                else{
                    if(entry.Bucket==LoginItems.Run)actions.Children.Add(B("Отложить",()=>Set(LoginItems.Delay)));
                    actions.Children.Add(entry.Bucket==LoginItems.Run?B("Отключить",()=>Set(LoginItems.Stash)):B("Вернуть",()=>Set(LoginItems.Run),true));
                }
                Add(Row(entry.Name,desc,actions));
            }
            Group("Общие записи и ярлыки",()=>{
                using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(LoginItems.Run);
                foreach(var n in key?.GetValueNames()??[])Add(Row(n,"Все пользователи"));
                foreach(var kind in new[]{Environment.SpecialFolder.Startup,Environment.SpecialFolder.CommonStartup}){
                    var dir=Environment.GetFolderPath(kind);
                    if(Directory.Exists(dir))foreach(var f in Directory.GetFiles(dir,"*.lnk"))Add(Row(Path.GetFileNameWithoutExtension(f),"Ярлык"));
                }
            });
        }catch(Exception e){Add(T(e.Message,13,Gray));}
    }
}

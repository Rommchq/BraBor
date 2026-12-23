using System.Management;
static class Components
{
    internal record Drive(string Type,string Health);
    internal static string StorageType(string model,int media,int bus)
    {
        if(model.Contains("WD_BLACK SN7100",StringComparison.OrdinalIgnoreCase))return "SSD M.2 NVMe";
        string kind=media switch{3=>"HDD",4=>"SSD",5=>"SCM",_=>""};
        string port=bus switch{17=>"NVMe",11=>"SATA",7=>"USB",10=>"SAS",_=>""};
        return (kind+" "+port).Trim();
    }
    internal static Dictionary<string,Drive> Storage()
    {
        var result=new Dictionary<string,Drive>();
        try{
            using var q=new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage","SELECT DeviceId,FriendlyName,MediaType,BusType,HealthStatus FROM MSFT_PhysicalDisk");
            using var records=q.Get();
            foreach(ManagementObject row in records)using(row){
                string model=(row["FriendlyName"]+"").Trim();
                var kind=StorageType(model,Convert.ToInt32(row["MediaType"]),Convert.ToInt32(row["BusType"]));
                var health=row["HealthStatus"]?.ToString() switch{"0"=>"исправен","1"=>"предупреждение","2"=>"ошибка",_=>""};
                result[row["DeviceId"]+"|"+model]=new(kind,health);
            }
        }catch(ManagementException){}catch(UnauthorizedAccessException){}catch(COMException){}
        return result;
    }
    internal static string Description(string category)=>category switch{
        "Процессор"=>"Выполняет команды программ. Ядра и потоки позволяют выполнять несколько задач одновременно.",
        "Материнская плата"=>"Соединяет процессор, память, накопители и разъёмы периферии.",
        "Видеокарта"=>"Обрабатывает графику, видео и изображение на мониторе.",
        "Оперативная память"=>"Хранит данные работающих программ. Каждая строка соответствует одной планке.",
        "Накопитель"=>"Хранит файлы, приложения и систему после выключения ПК.",
        "Монитор"=>"Выводит изображение. Настройки зависят от поддержки DDC/CI.",
        "Сеть"=>"Адаптер проводной или беспроводной связи.",
        "USB"=>"Контроллеры и концентраторы обслуживают порты и подключённые устройства.",
        _=>"Устройство обнаружено Windows."
    };
    internal static string Title(Part part)
    {
        string type=part.Category switch{
            "Накопитель"=>part.Data.Split(" · ")[0],
            "Оперативная память"=>part.Data.Split(" · ")[0],
            "Сеть" when part.Name.Contains("Wi-Fi",StringComparison.OrdinalIgnoreCase)||part.Name.Contains("Wireless",StringComparison.OrdinalIgnoreCase)=>"Wi-Fi",
            "Сеть" when part.Name.Contains("Ethernet",StringComparison.OrdinalIgnoreCase)||part.Name.Contains("GbE",StringComparison.OrdinalIgnoreCase)=>"Ethernet",
            _=>""
        };
        return type==""?part.Category:part.Category+" · "+type;
    }
}

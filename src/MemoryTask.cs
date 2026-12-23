using System.Security.Principal;

static class MemoryTask
{
    internal const string Name="Brenido - DDR5";
    const string Description="Brenido DDR5 lighting";
    internal static int Configure(bool enable)
    {
        try
        {
            using var user=WindowsIdentity.GetCurrent();
            if(!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))return 5;
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Brenido");
            string exe=Path.Combine(folder,"Brenido.exe");
            if(!string.Equals(exe,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0 ||
                (File.GetAttributes(exe)&FileAttributes.ReparsePoint)!=0)return 5;
            dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            dynamic root=service.GetFolder("\\");
            dynamic current=null;
            try{current=root.GetTask(Name);}
            catch(FileNotFoundException){}
            catch(COMException e) when(e.HResult==unchecked((int)0x80070002)){}
            if(current!=null)
            {
                dynamic def=current.Definition;
                if(def.RegistrationInfo.Description!=Description || def.Actions.Count!=1)return 13;
                dynamic action=def.Actions[1];
                if(action.Type!=0 || !string.Equals((string)action.Path,exe,StringComparison.OrdinalIgnoreCase)
                    || action.Arguments!="--memory-worker")return 13;
                if(!enable)root.DeleteTask(Name,0);
                return 0;
            }
            if(!enable)return 0;
            dynamic task=service.NewTask(0);
            task.RegistrationInfo.Description=Description;
            task.Principal.UserId=user.Name;
            task.Principal.LogonType=3;
            task.Principal.RunLevel=1;
            task.Settings.ExecutionTimeLimit="PT0S";
            task.Settings.MultipleInstances=1;
            task.Settings.DisallowStartIfOnBatteries=false;
            task.Settings.StopIfGoingOnBatteries=false;
            dynamic run=task.Actions.Create(0);
            run.Path=exe;
            run.WorkingDirectory=folder;
            run.Arguments="--memory-worker";
            root.RegisterTaskDefinition(Name,task,2,user.Name,null,3,null);
            return 0;
        }
        catch(Exception e){return e.HResult;}
    }
}

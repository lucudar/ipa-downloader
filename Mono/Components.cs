using System;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using Microsoft.Win32;

namespace MonoIPA {
    // A failed device check must not prevent searching or using the store.
    static class Components {
        public static readonly string Shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        internal static string Bin=>Path.Combine(CoreUpdates.Folder,@"MainApp\windows_amd64");
        public static string IpaTool=>Path.Combine(Bin,CoreUpdates.ToolName);
        static string Library=>Path.Combine(CoreUpdates.Folder,"Library.ps1");
        static readonly string[] DeviceFiles={"idevice_id.exe","ideviceinfo.exe","ideviceinstaller.exe","libimobiledevice-1.0.dll","libplist-2.0.dll"};
        static bool Present(string path) {
            try {var f=new FileInfo(path);return f.Exists && f.Length>0;} catch(IOException){return false;}
        }
        static string ShellVersion() {
            try {return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\PowerShell\3\PowerShellEngine","PowerShellVersion",null) as string;}
            catch {return null;}
        }
        static string DriverStatus() {
            try {
                using(var svc=new ServiceController("Apple Mobile Device Service"))
                    return svc.Status==ServiceControllerStatus.Running?"running":"stopped";
            } catch(InvalidOperationException){return "missing";} catch{return "unknown";}
        }
        static bool Writable() {
            try {
                var path=Path.Combine(Program.At("Apps"),Path.GetRandomFileName());
                using(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose))return true;
            } catch{return false;}
        }
        public static object Inspect(string runtime) {
            var ps=ShellVersion();
            bool psOK=Present(Shell) && Version.TryParse(ps,out var v) && v>=new Version(5,1);
            var missing=DeviceFiles.Where(name=>!Present(Path.Combine(Bin,name))).ToArray();
            bool tools=Present(Program.At("Worker.ps1")) && Present(Library);
            bool terminal=Environment.OSVersion.Version.Build>=17763;
            return new {runtime,ps,psOK,tools,ipa=Present(IpaTool),terminal,missing,driver=DriverStatus(),writable=Writable()};
        }
        public static void Require(string operation) {
            if(!Present(Shell) || !Version.TryParse(ShellVersion(),out var version) || version<new Version(5,1) ||
                !Present(Program.At("Worker.ps1")) || !Present(Library))
                throw new Exception("Проверьте PowerShell и файлы программы в разделе «Настройки → Компоненты».");
            if((operation=="signin" || operation=="menu") && Environment.OSVersion.Version.Build<17763)
                throw new Exception("Для встроенного терминала требуется Windows 10 версии 1809 или новее.");
            if(operation=="download" && !Writable())throw new Exception("Нет доступа к папке Apps для записи. Проверьте права на папку загрузок.");
            if(operation=="devices" || operation=="deviceApps" || operation=="install") {
                if(DeviceFiles.Any(name=>!Present(Path.Combine(Bin,name))))throw new Exception("Не хватает файлов для работы с устройством. Перезапустите IPA Downloader для восстановления.");
                var status=DriverStatus();
                if(status=="missing")throw new Exception("Установите Apple Devices или iTunes. Открыть страницу установки можно в настройках.");
                if(status=="stopped")throw new Exception("Запустите службу Apple Mobile Device Service в Windows и повторите поиск.");
            } else if(operation!="metadata" && operation!="compatibility" && operation!="customVersions" && !Present(IpaTool))throw new Exception("Файл ipatool недоступен. Перезапустите IPA Downloader для восстановления.");
        }
    }
}

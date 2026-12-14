using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MonoIPA {
    // Only the versioned engine is updated. Workers keep their original folder for
    // the lifetime of the window, including during interactive login and transfers.
    static class CoreUpdates {
        const string Repository="kda2495/IPA_Downloader";
        const string ToolPattern=@"\Aipatool-cpp-([0-9]+(?:\.[0-9]+){2,3})-windows-amd64\.exe\z";
        const string Bin=@"MainApp\windows_amd64";
        const long MaxArchive=256L*1024*1024;
        static readonly string[] Devices={"idevice_id.exe","ideviceinfo.exe","ideviceinstaller.exe","libimobiledevice-1.0.dll","libplist-2.0.dll"};
        static readonly string Root=Program.At("Engine");
        static readonly string LastCheck=Path.Combine(Root,"checked");
        static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
        static readonly HttpClient client=CreateClient();
        static string pending;
        internal static string Active {get;private set;}
        internal static string Folder=>Path.Combine(Root,Active);
        internal static string ToolName {get;private set;}
        internal static string ToolVersion=>Regex.Match(ToolName,ToolPattern).Groups[1].Value;
        static HttpClient CreateClient(){
            var http=new HttpClient(new HttpClientHandler{SslProtocols=System.Security.Authentication.SslProtocols.Tls12,UseCookies=false}){
                Timeout=TimeSpan.FromMinutes(6),MaxResponseContentBufferSize=2097152};
            http.DefaultRequestHeaders.UserAgent.ParseAdd("IPA-Downloader-Mono/"+Application.ProductVersion);
            return http;
        }
        static bool ValidVersion(string value)=>Regex.IsMatch(value??"",@"\A[0-9]+(?:\.[0-9]+){2,3}\z") && Version.TryParse(value,out _);
        static string Hash(string path){
            using(var stream=File.OpenRead(path))using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        static string ToolIn(string folder)=>Directory.GetFiles(Path.Combine(folder,Bin),"ipatool-cpp-*.exe").Select(Path.GetFileName).Single(x=>Regex.IsMatch(x,ToolPattern));
        static IEnumerable<string> Required(string folder){
            yield return "Library.ps1";yield return "Upstream.ps1";yield return "UpstreamApps.txt";
            yield return Path.Combine(Bin,ToolIn(folder));
            foreach(var name in Devices)yield return Path.Combine(Bin,name);
        }
        internal static bool ValidEngine(string folder){
            try {
                var sums=Backend.Json().Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(folder,"hashes.json")));
                return Required(folder).All(key=>sums.TryGetValue(key,out var hash) && Hash(Path.Combine(folder,key))==hash);
            }catch(Exception){return false;}
        }
        internal static string BestVersion(string root,string embedded){
            foreach(var name in Directory.GetDirectories(root).Select(Path.GetFileName).Where(ValidVersion).OrderByDescending(Version.Parse)){
                if(Version.Parse(name)<=Version.Parse(embedded))break;
                if(ValidEngine(Path.Combine(root,name)))return name;
            }
            return embedded;
        }
        public static void SelectInstalled(){
            var embedded=File.ReadAllText(Program.At("embedded.version")).Trim();
            if(!ValidVersion(embedded))throw new InvalidDataException("Не удалось определить версию IPA Downloader.");
            Active=embedded;pending=null;
#if !VERIFY
            Active=BestVersion(Root,embedded);
#endif
            ToolName=ToolIn(Folder);
            foreach(var stale in Directory.GetFileSystemEntries(Root,".staging-*")){
                if(!Regex.IsMatch(Path.GetFileName(stale),@"\A\.staging-[a-f0-9]{32}(?:\.zip)?\z"))continue;
                Cleanup(stale);
            }
        }
        static void Cleanup(string path){
            try{if(File.Exists(path))File.Delete(path);else if(Directory.Exists(path))Directory.Delete(path,true);}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal static object Status()=>new {mono=Application.ProductVersion,engine=Active,tool=ToolVersion,pending,
            last=File.Exists(LastCheck)?File.GetLastWriteTimeUtc(LastCheck).ToString("o"):null};

        sealed class Release {
            public string tag_name{get;set;}
            public bool draft{get;set;}
            public bool prerelease{get;set;}
            public Asset[] assets{get;set;}
        }
        sealed class Asset {
            public string name{get;set;}
            public long size{get;set;}
            public string digest{get;set;}
            public string browser_download_url{get;set;}
        }
        internal static async Task<object> Check(bool manual){
            if(!await gate.WaitAsync(0))return Status();
            try{
                if(!manual && File.Exists(LastCheck) && DateTime.UtcNow-File.GetLastWriteTimeUtc(LastCheck)<TimeSpan.FromHours(12)
                    && File.ReadAllText(LastCheck)==Active)return Status();
                Release release;
                using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(18)))
                using(var reply=await client.GetAsync("https://api.github.com/repos/"+Repository+"/releases/latest",timeout.Token).ConfigureAwait(false)){
                    reply.EnsureSuccessStatusCode();
                    release=Backend.Json().Deserialize<Release>(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
                var tag=release.tag_name??"";
                var version=tag.StartsWith("v",StringComparison.Ordinal)?tag.Substring(1):tag;
                if(!ValidVersion(version)||release.draft||release.prerelease)throw new InvalidDataException();
                if(Version.Parse(version)>Version.Parse(Active)){
                    var filename="IPA_Downloader_"+version+".zip";
                    var url="https://github.com/"+Repository+"/releases/download/"+tag+"/"+filename;
                    var asset=release.assets?.SingleOrDefault(x=>x.name==filename && x.browser_download_url==url);
                    if(asset==null || asset.size<=0 || asset.size>MaxArchive || !Regex.IsMatch(asset.digest??"",@"\Asha256:[0-9a-f]{64}\z"))throw new InvalidDataException();
#if !VERIFY
                    await Task.Run(()=>Stage(version,asset)).ConfigureAwait(false);
                    pending=version;
#endif
                }
                File.WriteAllText(LastCheck,version);
                return Status();
            }catch(Exception e){
#if VERIFY
                File.WriteAllText(Program.At("update-error.txt"),e.ToString());
#endif
                if(e is InvalidDataException || e is InvalidOperationException)throw new Exception("Обновление не прошло проверку. Текущая версия доступна.");
                if(e is HttpRequestException || e is TaskCanceledException)throw new Exception("Не удалось связаться с GitHub. Повторите проверку позже.");
                throw new Exception("Не удалось сохранить обновление. Проверьте свободное место и доступ к папке данных.");
            }finally{gate.Release();}
        }
        static async Task Stage(string version,Asset asset){
            var final=Path.Combine(Root,version);
            if(ValidEngine(final))return;
            var work=Path.Combine(Root,".staging-"+Guid.NewGuid().ToString("N"));
            var zip=work+".zip";
            try{
                using(var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(6)))
                using(var response=await client.GetAsync(asset.browser_download_url,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false)){
                    response.EnsureSuccessStatusCode();
                    using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        byte[] buffer=new byte[81920];int n;
                        while((n=await input.ReadAsync(buffer,0,buffer.Length,deadline.Token).ConfigureAwait(false))!=0){
                            if(output.Length+n>asset.size)throw new InvalidDataException();
                            output.Write(buffer,0,n);
                        }
                        if(output.Length!=asset.size)throw new InvalidDataException();
                    }
                }
                Prepare(zip,version,asset.digest,work);
                if(Directory.Exists(final))Directory.Move(final,final+".invalid-"+Guid.NewGuid().ToString("N"));
                Directory.Move(work,final);
            }finally{Cleanup(zip);Cleanup(work);}
        }
        internal static void Prepare(string zip,string version,string digest,string work){
            if(!ValidVersion(version) || "sha256:"+Hash(zip)!=digest)throw new InvalidDataException();
            Directory.CreateDirectory(Path.Combine(work,Bin));
            using(var file=File.OpenRead(zip))using(var archive=new ZipArchive(file,ZipArchiveMode.Read)){
                var prefix="IPA_Downloader_"+version+"/";
                var tools=prefix+"MainApp/windows_amd64/";
                var tool=archive.Entries.Single(e=>e.FullName==tools+e.Name && Regex.IsMatch(e.Name,ToolPattern)).Name;
                void Extract(string src,string dest,int limit){
                    var entry=archive.GetEntry(src);
                    if(entry==null || entry.Length<=0 || entry.Length>limit)throw new InvalidDataException();
                    using(var input=entry.Open())using(var output=new FileStream(Path.Combine(work,dest),FileMode.CreateNew,FileAccess.Write)){
                        input.CopyTo(output);
                        if(output.Length!=entry.Length)throw new InvalidDataException();
                    }
                }
                Extract(prefix+"IPA_Downloader.ps1","Upstream.ps1",3*1024*1024);
                Extract(prefix+"Files/AppsList.txt","UpstreamApps.txt",10*1024*1024);
                foreach(var name in Devices.Concat(new[]{tool}))Extract(tools+name,Path.Combine(Bin,name),128*1024*1024);
            }
            var cmd=new ProcessStartInfo{FileName=Components.Shell,UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=work,
                Arguments="-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \""+Program.At("Import-Core.ps1")+"\" -Folder \""+work+"\" -Version "+version};
            using(var proc=Process.Start(cmd)){
                if(!proc.WaitForExit(20000)){proc.Kill();throw new InvalidDataException();}
                if(proc.ExitCode!=0)throw new InvalidDataException();
            }
            var manifest=Required(work).ToDictionary(k=>k,k=>Hash(Path.Combine(work,k)));
            File.WriteAllText(Path.Combine(work,"hashes.json"),Backend.Json().Serialize(manifest));
            if(!ValidEngine(work))throw new InvalidDataException();
        }
    }
}

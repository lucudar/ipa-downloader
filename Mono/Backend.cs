using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MonoIPA {
    sealed class Request {
        public int id {get;set;}
        public string action {get;set;}
        public string theme {get;set;}
        public string region {get;set;}
        public string term {get;set;}
        public string appId {get;set;}
        public string artworkUrl {get;set;}
        public string name {get;set;}
        public string file {get;set;}
        public string device {get;set;}
        public string[] bundles {get;set;}
        public string[] ids {get;set;}
        public string profile {get;set;}
        public int cols {get;set;}
        public int rows {get;set;}
        public string version {get;set;}
        public string email {get;set;}
        public string secret {get;set;}
        public string code {get;set;}
        public int target {get;set;}
        public bool remove {get;set;}
        public bool full {get;set;}
    }

    sealed partial class Backend {
        static readonly string Apps=Program.At("Apps");
        static readonly string Custom=Program.At(@"Files\AppsListCustom.txt");
        static readonly Regex NumericId=new Regex(@"\A[0-9]{6,15}\z",RegexOptions.Compiled);
        static readonly Regex BundleId=new Regex(@"\A(?![0-9]+\z)[a-zA-Z0-9][a-zA-Z0-9._-]{0,253}\z",RegexOptions.Compiled);
        static readonly Regex Item=new Regex(@"^(.+):\s*([0-9]{6,15})(?:\s|$)",RegexOptions.Compiled);
        static readonly HttpClient http=new HttpClient(new HttpClientHandler {
            SslProtocols=System.Security.Authentication.SslProtocols.Tls12,
            AutomaticDecompression=System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
        }) {Timeout=TimeSpan.FromSeconds(16),MaxResponseContentBufferSize=12*1024*1024};
        static Backend(){
            http.DefaultRequestHeaders.UserAgent.ParseAdd("IPA-Downloader-Mono/"+Application.ProductVersion);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        }
        public static JavaScriptSerializer Json()=>new JavaScriptSerializer{MaxJsonLength=12*1024*1024};
        public bool Active { get;private set; }
        public IProgress<object> Notify {get;set;}
        public string RuntimeVersion {get;set;}
        Transfer download;
        SignIn signIn;
        SignIn.Terminal menu;
        public bool MenuOpen=>menu!=null;
        public void StopMenu()=>menu?.Stop();
        async Task<object> OpenMenu(Request req){
            Components.Require("menu");
            var terminal=menu=new SignIn.Terminal(Components.Shell,WorkerArguments("menu",activeKey));
            try {
                terminal.Resize(req.cols,req.rows);
                await Task.Run(()=>{
                    var buffer=new char[1024];
                    while(!terminal.Exited || terminal.HasOutput){
                        if(!terminal.HasOutput){System.Threading.Thread.Sleep(20);continue;}
                        var n=terminal.Read(buffer);
                        if(n>0)Notify?.Report(new {id=req.id,kind="progress",output=new string(buffer,0,n)});
                    }
                });
                return true;
            } finally {menu=null;terminal.Dispose();}
        }
        public bool SigningIn=>signIn!=null;
        TaskCompletionSource<bool> loginFinished;

        public void CancelSignIn(){
            if(signIn==null)return;
            signIn.Cancel();
            if(!Active){signIn.Dispose();signIn=null;}
        }

        async Task<object> Authenticate(Request req){
            bool next=req.action=="verifyCode";
            if(next){
                if(signIn==null || !signIn.WaitingForCode){signIn?.Dispose();signIn=null;throw new Exception("Время ожидания кода истекло. Начните вход заново.");}
                if(!Regex.IsMatch(req.code??"",@"\A[0-9]{6}\z")){signIn.Dispose();signIn=null;throw new Exception("Введите шестизначный код подтверждения.");}
            } else {
                if(string.IsNullOrWhiteSpace(req.email) || req.email.Length>254 || req.email.Any(char.IsControl) || !req.email.Contains("@"))
                    throw new Exception("Укажите адрес электронной почты аккаунта Apple.");
                if(string.IsNullOrEmpty(req.secret) || req.secret.Length>256 || req.secret.Any(char.IsControl))throw new Exception("Проверьте пароль аккаунта Apple.");
                Components.Require("signin");
                pendingKey=NewProfile(req.email);
                signIn=new SignIn(pendingKey);
            }
            var session=signIn;
            loginFinished=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool waiting=false;
            try {
                bool done=await Task.Run(()=>next?session.Continue(req.code):session.Start(req.email,req.secret));
                req.secret=null;req.code=null;
                if(session.Expired)throw new OperationCanceledException();
                if(!done){waiting=true;return new {needsCode=true};}
                var record=await Task.Run(()=>Identity(pendingKey));
                if(session.Expired)throw new OperationCanceledException();
                return CommitAccount(pendingKey,record);
            } catch(OperationCanceledException){throw new Exception("Время ожидания входа истекло. Начните вход заново.");}
            finally {if(!waiting){session.Dispose();signIn=null;}loginFinished.TrySetResult(true);}
        }

        static object[] ReadList(string path) {
            if(!File.Exists(path))return new object[0];
            return File.ReadLines(path,Encoding.UTF8).Select(s=>Item.Match(s)).Where(m=>m.Success)
                .Select(m=>new {id=m.Groups[2].Value,name=m.Groups[1].Value.Trim()})
                .GroupBy(a=>a.id).Select(g=>g.First()).ToArray();
        }
        static object ChangeList(Request r) {
            var rows=File.Exists(Custom)?File.ReadAllLines(Custom,Encoding.UTF8).ToList():new List<string>();
            if(r.remove) rows.RemoveAll(line=>Item.Match(line).Groups[2].Value==r.appId);
            else if(!rows.Any(line=>Item.Match(line).Groups[2].Value==r.appId)){
                var name=Regex.Replace(r.name??"",@"[\r\n\p{Cc}]"," ").Trim();
                if(name.Length==0 || name.Length>200)throw new ArgumentException("Укажите название приложения.");
                rows.Add(name+": "+r.appId);
            }
            string tmp=Custom+".tmp";
            File.WriteAllLines(tmp,rows,new UTF8Encoding(false));
            if(File.Exists(Custom))File.Replace(tmp,Custom,null);else File.Move(tmp,Custom);
            return ReadList(Custom);
        }
        static object Files() {
            Directory.CreateDirectory(Apps);
            return new DirectoryInfo(Apps).GetFiles("*.ipa").Where(f=>f.Extension.Equals(".ipa",StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f=>f.LastWriteTimeUtc).Select(f=>new {name=f.Name,size=f.Length,date=f.LastWriteTime.ToString("d MMMM yyyy",CultureInfo.GetCultureInfo("ru-RU"))}).ToArray();
        }
        static string Region(string value) => Regex.IsMatch(value??"",@"\A[a-z]{2}\z")?value:"us";
        sealed class StoreFeed {public FeedBody feed{get;set;}}
        sealed class FeedBody {public ChartItem[] results{get;set;}}
        sealed class ChartItem {
            public string id{get;set;}
            public string name{get;set;}
            public string artistName{get;set;}
            public string artworkUrl100{get;set;}
            public string kind{get;set;}
            public string price{get;set;}
        }
        static object Field(object data,params string[] path){
            foreach(var key in path){
                if(!(data is Dictionary<string,object> dict) || !dict.TryGetValue(key,out data))return null;
            }
            return data;
        }
        static IEnumerable<ChartItem> ParseItunesChart(string json){
            var entries=Field(Json().DeserializeObject(json),"feed","entry") as object[];
            foreach(var row in entries??Array.Empty<object>()){
                var images=Field(row,"im:image") as object[];
                yield return new ChartItem{kind="apps",id=Field(row,"id","attributes","im:id") as string,
                    name=Field(row,"im:name","label") as string,artistName=Field(row,"im:artist","label") as string,
                    price=Field(row,"im:price","label") as string,
                    artworkUrl100=Field(images?.LastOrDefault(),"label") as string};
            }
        }
        static async Task<object> Chart(Request req){
            var country=Region(req.region);
            var rss="https://rss.marketingtools.apple.com/api/v2/"+country+"/apps/top-"+(req.full?"paid":"free")+"/100/apps.json";
            var itunes="https://itunes.apple.com/"+country+"/rss/top"+(req.full?"paid":"free")+"applications/limit=100/json";
            foreach(var url in req.full?new[]{itunes,rss}:new[]{rss,itunes}){
                try {
                    using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                    using(var response=await http.GetAsync(url,timeout.Token).ConfigureAwait(false)){
                        if(!response.IsSuccessStatusCode)continue;
                        var body=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var items=url==itunes?ParseItunesChart(body):Json().Deserialize<StoreFeed>(body)?.feed?.results;
                        if(items==null)continue;
                        var chart=items.Where(x=>x.kind=="apps" && NumericId.IsMatch(x.id??"") && !string.IsNullOrWhiteSpace(x.name))
                            .GroupBy(x=>x.id).Select(group=>group.First()).Take(100).ToArray();
                        if(chart.Length>0)return chart.Select(x=>new {x.id,x.name,category=x.artistName,art=x.artworkUrl100,
                            paid=req.full,price=req.full?x.price:null}).ToArray();
                    }
                }catch(Exception e)when(e is HttpRequestException || e is TaskCanceledException || e is ArgumentException || e is InvalidOperationException){ }
            }
            throw new Exception("Не удалось обновить чарт App Store. Повторите запрос или воспользуйтесь поиском.");
        }
        sealed class SearchResult {public StoreItem[] results{get;set;}}
        sealed class StoreItem {
            public long trackId{get;set;}
            public string trackName{get;set;}
            public string version{get;set;}
            public string minimumOsVersion{get;set;}
            public string primaryGenreName{get;set;}
            public string artworkUrl100{get;set;}
            public string bundleId{get;set;}
            public string kind{get;set;}
            public decimal? price{get;set;}
            public string formattedPrice{get;set;}
            public string currency{get;set;}
            public string PriceLabel=>price>0 ? (!string.IsNullOrWhiteSpace(formattedPrice)?formattedPrice:
                string.IsNullOrEmpty(currency)?null:price.Value.ToString("0.##",CultureInfo.GetCultureInfo("ru-RU"))+" "+currency) : null;
        }
        static async Task<StoreItem[]> FetchStore(string url){
            using(var response=await http.GetAsync(url).ConfigureAwait(false)){
                if(response.StatusCode==System.Net.HttpStatusCode.Forbidden || (int)response.StatusCode==429)
                    throw new InvalidOperationException("App Store временно ограничил поиск. Попробуйте позже.");
                response.EnsureSuccessStatusCode();
                var body=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return Json().Deserialize<SearchResult>(body)?.results??throw new InvalidDataException();
            }
        }
        static DateTime lookupPausedUntil;
        static async Task<object> LookupStore(Request req){
            var ids=(req.ids??new string[0]).Where(id=>NumericId.IsMatch(id??"")).Distinct().Take(50).ToArray();
            if(ids.Length==0)return new object[0];
            if(DateTime.UtcNow<lookupPausedUntil)throw new InvalidOperationException("App Store временно ограничил поиск.");
            StoreItem[] rows;
            try { rows=await FetchStore("https://itunes.apple.com/lookup?country="+Region(req.region)+"&id="+string.Join(",",ids)); }
            catch(InvalidOperationException){lookupPausedUntil=DateTime.UtcNow.AddMinutes(1);throw;}
            return rows.Where(x=>x.kind=="software" && ids.Contains(x.trackId.ToString()))
                .Select(x=>new {id=x.trackId.ToString(),art=x.artworkUrl100,price=x.PriceLabel}).ToArray();
        }
        static async Task<object> Search(Request req) {
            var term=(req.term??"").Trim();
            if(term.Length==0 || term.Length>180)throw new ArgumentException("Введите название или ID приложения.");
            var country=Region(req.region);
            var ids=term.Split(',').Select(id=>id.Trim()).Distinct().ToArray();
            var byBundle=term.Contains(".") && BundleId.IsMatch(term);
            const string baseUrl="https://itunes.apple.com/";
            var textUrl=baseUrl+"search?term="+Uri.EscapeDataString(term)+"&country="+country+"&media=software&entity=software&limit=20";
            var url=ids.All(NumericId.IsMatch)?baseUrl+"lookup?id="+string.Join(",",ids)+"&country="+country:
                byBundle?baseUrl+"lookup?bundleId="+Uri.EscapeDataString(term)+"&country="+country:textUrl;
            try {
                var rows=await FetchStore(url).ConfigureAwait(false);
                if(byBundle && rows.Length==0 && !req.full)rows=await FetchStore(textUrl).ConfigureAwait(false);
                return rows.Where(a=>a.kind=="software" && a.trackId>0 && !string.IsNullOrWhiteSpace(a.trackName))
                    .Select(a=>new {id=a.trackId.ToString(),name=a.trackName,category=a.primaryGenreName,version=a.version,min=a.minimumOsVersion,bundle=a.bundleId,art=a.artworkUrl100,paid=a.price>0,price=a.PriceLabel}).ToArray();
            } catch (InvalidOperationException){throw;} catch (Exception e) {
#if VERIFY
                File.WriteAllText(Program.At("search-error.txt"),e.ToString());
#endif
                throw new Exception(e is TaskCanceledException ? "Время ожидания App Store истекло. Попробуйте ещё раз." : "Нет ответа от App Store. Проверьте подключение и повторите запрос.");
            }
        }

        static void Import(IWin32Window owner,List<string> paths) {
            using(var picker=new OpenFileDialog{Filter="Приложения iOS (*.ipa)|*.ipa",Multiselect=true,Title="Добавить файлы IPA",RestoreDirectory=true}) {
                if(picker.ShowDialog(owner)==DialogResult.OK)paths.AddRange(picker.FileNames);
            }
        }
        static void CopyFile(string path) {
            if(!string.Equals(Path.GetExtension(path),".ipa",StringComparison.OrdinalIgnoreCase))throw new IOException("Выберите файл IPA.");
            var target=Path.Combine(Apps,Path.GetFileName(path));
            if(string.Equals(path,target,StringComparison.OrdinalIgnoreCase))return;
            for(int i=2;File.Exists(target);++i)target=Path.Combine(Apps,Path.GetFileNameWithoutExtension(path)+" ("+i+").ipa");
            var temp=Path.Combine(Apps,Guid.NewGuid().ToString("N")+".part");
            try { File.Copy(path,temp);File.Move(temp,target); }
            finally { if(File.Exists(temp))File.Delete(temp); }
        }
        static void CheckFile(string file) {
            if(string.IsNullOrEmpty(file) || file!=Path.GetFileName(file) || file.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                !Path.GetExtension(file).Equals(".ipa",StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(Apps,file)))
                throw new FileNotFoundException("Этот файл IPA недоступен. Обновите список загрузок.");
        }
        internal static string WorkerArguments(string operation,string key){
            if(key!=DefaultKey && !Guid.TryParseExact(key,"N",out _))throw new ArgumentException("Неверный профиль.");
            return "-NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File \""+Program.At("Worker.ps1")+"\" "+operation+" -CoreVersion "+CoreUpdates.Active+(key==DefaultKey?"":" -ProfileKey "+key);
        }
        internal static object WorkerResult(int exitCode,string last){
            if(exitCode!=0 || string.IsNullOrEmpty(last))throw new Exception("Не удалось запустить IPA Downloader. Проверьте компоненты в настройках.");
            var data=Json().Deserialize<Dictionary<string,object>>(last);
            if(data.TryGetValue("error",out object msg))throw new Exception(msg.ToString());
            return data["result"];
        }
        static object RunWorker(Request req,string key=DefaultKey,Transfer transfer=null) {
            Components.Require(req.action);
            var info=new ProcessStartInfo {
                FileName=Components.Shell,Arguments=WorkerArguments(req.action,key),
                WorkingDirectory=Program.Root,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            info.EnvironmentVariables["MONO_IPA_ID"]=req.appId??"";
            info.EnvironmentVariables["MONO_IPA_NAME"]=req.name??"";
            info.EnvironmentVariables["MONO_IPA_VERSION"]=req.version??"";
            info.EnvironmentVariables["MONO_IPA_DEVICE"]=req.device??"";
            info.EnvironmentVariables["MONO_IPA_FILENAME"]=req.file??"";
            info.EnvironmentVariables["MONO_IPA_FULL"]=req.full?"1":"0";
            if(transfer!=null)return transfer.Run(info);
            using(var proc=Process.Start(info)) {
                proc.StandardInput.Close();
                var output=proc.StandardOutput.ReadToEndAsync();
                var errors=proc.StandardError.ReadToEndAsync();
                using(var job=new ProcessJob()){
                    if(!proc.HasExited)try{job.Attach(proc.Handle);}catch(System.ComponentModel.Win32Exception)when(proc.HasExited){}
                    int timeout=req.action=="devices" || req.action=="deviceApps"?45000:req.action=="accountInfo"?22000:900000;
                    if(!proc.WaitForExit(timeout)){job.Stop();throw new Exception("Время ожидания истекло. Проверьте подключение и повторите операцию.");}
                }
                Task.WaitAll(output,errors);
                var last=output.Result.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                return WorkerResult(proc.ExitCode,last);
            }
        }
        public async Task<object> Handle(IWin32Window parent,Request req) {
#if VERIFY
            if(OfflineCheck){
                if(req.action=="chart" || req.action=="updates" || req.action=="search")throw new IOException("Offline");
                if(req.action=="lookup" || req.action=="appleIcon" || req.action=="archiveIcon"){
                    NetworkIconRequests++;throw new IOException("Offline");
                }
            }
#endif
            if((new[]{"custom","openStore"}.Contains(req.action) || (new[]{"download","purchase","versions","build"}.Contains(req.action) && !BundleId.IsMatch(req.appId??""))) && !NumericId.IsMatch(req.appId??""))
                throw new ArgumentException("Проверьте ID приложения.");
            switch(req.action) {
                case "init":
                    return new {apps=Apps,data=Program.Root,files=Files(),custom=ReadList(Custom),versions=CoreUpdates.Status()};
                case "updates":return await CoreUpdates.Check(req.full);
                case "releases":Process.Start(new ProcessStartInfo("https://github.com/kda2495/IPA_Downloader/releases"){UseShellExecute=true});return true;
                case "components":return await Task.Run(()=>Components.Inspect(RuntimeVersion));
                case "appleDevices":Process.Start(new ProcessStartInfo("https://apps.microsoft.com/detail/9np83lwlpz9k"){UseShellExecute=true});return true;
                case "menuInput":if(req.term!=null && req.term.Length<=4096)menu?.Send(req.term,false);return true;
                case "menuResize":menu?.Resize(req.cols,req.rows);return true;
                case "menuClose":StopMenu();return true;
                case "cancelSignIn":CancelSignIn();if(loginFinished!=null)await loginFinished.Task;return true;
                case "cancelDownload":return download!=null && download.Id==req.target && download.Cancel();
                case "files":return new {files=Files()};
                case "data":case "folder":case "notices":
                    var path=req.action=="folder"?Apps:req.action=="data"?Program.Root:Program.At("Notices");
                    Directory.CreateDirectory(path);
                    Process.Start(new ProcessStartInfo(path){UseShellExecute=true});return true;
                case "openStore":Process.Start(new ProcessStartInfo("https://apps.apple.com/"+Region(req.region)+"/app/id"+req.appId){UseShellExecute=true});return true;
                case "search":return await Search(req);
                case "chart":return await Chart(req);
                case "lookup":return await LookupStore(req);
                case "cachedIcons":return await Task.Run(()=>Artwork.Cached(req.ids));
                case "appleIcon":return await Artwork.Download(req.appId,req.artworkUrl);
                case "archiveIcon":return await Artwork.Find(req.appId);
                case "custom":return ChangeList(req);
                case "metadata":CheckFile(req.file);return await Task.Run(()=>RunWorker(req));
                case "compatibility":case "customVersions":case "devices":return await Task.Run(()=>RunWorker(req));
                case "install":case "deviceApps":case "deviceIcons":
                    if(!Regex.IsMatch(req.device??"",@"\A[0-9a-fA-F-]{20,80}\z"))throw new ArgumentException("Выберите подключённое устройство.");
                    if(req.action=="deviceApps")return await Task.Run(()=>RunWorker(req));
                    if(req.action=="deviceIcons")return await Task.Run(()=>DeviceIcons.Read(req.device,req.bundles??Array.Empty<string>(),req.ids??Array.Empty<string>()));
                    CheckFile(req.file);
                    break;
                case "accountInfo":case "switchAccount":case "menu":case "import":case "download":case "purchase":case "purchases":case "signin":case "verifyCode":case "logout":case "versions":case "build":break;
                default:throw new InvalidOperationException("Действие недоступно.");
            }
            if(Active)throw new Exception("Дождитесь окончания текущей операции.");
            if(signIn!=null && req.action!="verifyCode")CancelSignIn();
            Active=true;
            try {
                if(req.action=="accountInfo")return await Task.Run(ReadAccounts);
                if(req.action=="switchAccount")return await Task.Run(()=>SwitchAccount(req.profile));
                if(req.action=="logout")return await Task.Run(SignOut);
                if(req.action=="menu")return await OpenMenu(req);
                if(req.action=="signin" || req.action=="verifyCode")return await Authenticate(req);
                if(req.action=="import") {
                    var paths=new List<string>();Import(parent,paths);
                    await Task.Run(()=>paths.ForEach(CopyFile));return true;
                }
                var key=req.profile??activeKey;
                if(req.profile!=null && !identities.ContainsKey(key))throw new Exception("Аккаунт недоступен. Повторите вход.");
                if(req.action=="download")download=new Transfer(req.id,Notify);
                return await Task.Run(()=>RunWorker(req,key,download));
            } finally { Active=false;download=null; }
        }
    }
}

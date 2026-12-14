using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("IPA Downloader")]
[assembly: AssemblyProduct("IPA Downloader Mono")]
[assembly: AssemblyVersion("4.6.1.0")]
[assembly: AssemblyFileVersion("4.6.1.0")]
[assembly: AssemblyInformationalVersion("4.6.1")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace MonoIPA {
    static class Program {
#if VERIFY
        internal static readonly string Root = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "VerifyData");
#else
        internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IPA Downloader Mono");
#endif
        internal static string At(string path) => Path.Combine(Root, path);
        static string Runtime => At("Runtime");

        [STAThread]
        static void Main() {
#if VERIFY
            Environment.SetEnvironmentVariable("USERPROFILE",Root);
            Environment.SetEnvironmentVariable("HOME",Root);
#endif
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var mutex = new Mutex(true, @"Local\IPADownloaderMono451" + Path.GetFileName(Root), out bool first)) {
                if (!first) {
                    foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Application.ExecutablePath))) {
                        if (p.Id != Process.GetCurrentProcess().Id && p.MainWindowHandle != IntPtr.Zero) {
                            if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9);
                            SetForegroundWindow(p.MainWindowHandle); break;
                        }
                    }
                    return;
                }
                try {
                    Extract();
                    CoreUpdates.SelectInstalled();
                    AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                        var name = new AssemblyName(e.Name).Name;
                        if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.WinForms") return null;
                        return Assembly.LoadFrom(Path.Combine(Runtime,name+".dll"));
                    };
                    Run();
                } catch (Exception ex) { Report(ex); }
            }
        }
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int mode);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        internal static void Report(Exception ex) {
#if VERIFY
            File.WriteAllText(At("error.txt"),ex.ToString());Environment.Exit(1);
#else
            MessageBox.Show("Не удалось запустить IPA Downloader.\n\n" + ex.GetBaseException().Message,
                "IPA Downloader", MessageBoxButtons.OK, MessageBoxIcon.Error);
#endif
        }
        static void Extract() {
            Directory.CreateDirectory(At("Apps"));
            var assembly=Assembly.GetExecutingAssembly();
            var version=assembly.ManifestModule.ModuleVersionId.ToString();
            var stamp=At(".version");
            bool current=File.Exists(stamp) && File.ReadAllText(stamp)==version;
            using(var stream=assembly.GetManifestResourceStream("Bundle.zip"))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)) {
                if(current){
                    string embedded;
                    using(var reader=new StreamReader(zip.GetEntry("embedded.version").Open()))embedded=reader.ReadToEnd();
                    current=File.Exists(At("embedded.version")) && File.ReadAllText(At("embedded.version"))==embedded &&
                        CoreUpdates.ValidEngine(At(Path.Combine("Engine",embedded)));
                }
                foreach(var entry in zip.Entries) {
                    if(entry.Name.Length==0)continue;
                    string path=At(entry.FullName.Replace('/','\\'));
                    if(File.Exists(path) && (path.StartsWith(At("Files\\"),StringComparison.OrdinalIgnoreCase) || (current && new FileInfo(path).Length==entry.Length)))continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    var temp=path+".new";
                    using(var input=entry.Open())
                    using(var output=File.Create(temp))input.CopyTo(output);
                    if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
                }
            }
            if(!current)File.WriteAllText(stamp,version);
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Run() {
            CoreWebView2Environment.SetLoaderDllFolderPath(Runtime);
            try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch (WebView2RuntimeNotFoundException) {
                if(MessageBox.Show("Для интерфейса нужен Microsoft Edge WebView2 Runtime. Открыть страницу установки Microsoft?", "IPA Downloader",MessageBoxButtons.YesNo,MessageBoxIcon.Information)==DialogResult.Yes)
                    Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/"){UseShellExecute=true});
                return;
            }
            Application.Run(new Window());
        }
    }

    sealed partial class Window : Form {
        const string Home="https://ipa.local/index.html";
        readonly WebView2 view = new WebView2();
        readonly Backend backend = new Backend();
        float scale=1;
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            int rounded=2;
            DwmSetWindowAttribute(Handle,33,ref rounded,sizeof(int));
        }
        internal Window() {
            Text="IPA Downloader";
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.Sizable;
            BackColor=Color.FromArgb(13,13,14);
            using(var g=CreateGraphics())scale=g.DpiX/96f;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize=new Size((int)(640*scale),(int)(500*scale));
            Size=new Size(Math.Min(area.Width-32,(int)(1240*scale)),Math.Min(area.Height-32,(int)(814*scale)));
            view.Dock=DockStyle.Fill;view.DefaultBackgroundColor=BackColor;
            view.AllowExternalDrop=false;
            Controls.Add(view);
            ApplyFrame();
            Resize+=(_,__)=>ApplyFrame();
            DpiChanged+=(_,args)=>{scale=args.DeviceDpiNew/96f;ApplyFrame();};
            Shown+=async (_,__)=>{
                try {await Initialize();}catch(Exception ex){Program.Report(ex);Close();}
            };
            FormClosing+=(_,e)=>{
                if(backend.SigningIn) {backend.CancelSignIn();return;}
                if(backend.MenuOpen) {backend.StopMenu();return;}
                if(backend.Active && e.CloseReason==CloseReason.UserClosing) {
                    MessageBox.Show(this,"Дождитесь окончания операции. Загрузку можно отменить в разделе «Загрузки».",Text);
                    e.Cancel=true;
                }
            };
        }
        protected override void WndProc(ref Message msg) {
            if(msg.Msg==0x83 && msg.WParam!=IntPtr.Zero){msg.Result=IntPtr.Zero;return;}
            base.WndProc(ref msg);
            if(msg.Msg==0x84 && msg.Result==(IntPtr)1 && WindowState==FormWindowState.Normal){
                Point p=PointToClient(new Point(unchecked((int)(long)msg.LParam)));
                int inset=Padding.Left, corner=(int)(14*scale);
                bool l=p.X<corner, r=p.X>=Width-corner, t=p.Y<corner, b=p.Y>=Height-corner;
                int hit=t&&l?13:t&&r?14:b&&l?16:b&&r?17:p.Y<inset?12:p.Y>=Height-inset?15:p.X<inset?10:p.X>=Width-inset?11:1;
                msg.Result=(IntPtr)hit;
            }
        }
        void ApplyFrame(){
            int pad=WindowState==FormWindowState.Maximized?SystemInformation.FrameBorderSize.Width+(int)(4*scale):Math.Max(4,(int)(4*scale));
            if(Padding.Left!=pad)Padding=new Padding(pad);
        }
        async Task Initialize() {
            var env=await CoreWebView2Environment.CreateAsync(null,Program.At("Profile"));
            await view.EnsureCoreWebView2Async(env);
            var web=view.CoreWebView2;
            var s=web.Settings;
            s.AreDefaultContextMenusEnabled=false;s.IsStatusBarEnabled=false;s.IsZoomControlEnabled=false;
            s.IsPasswordAutosaveEnabled=false;s.IsGeneralAutofillEnabled=false;
            s.AreBrowserAcceleratorKeysEnabled=false;s.IsNonClientRegionSupportEnabled=true;
            s.IsPinchZoomEnabled=false;s.IsSwipeNavigationEnabled=false;
            web.SetVirtualHostNameToFolderMapping("ipa.local",Program.At("Web"),CoreWebView2HostResourceAccessKind.Deny);
            web.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=Home;
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            backend.Notify = new Progress<object>(data=>{
                if(!IsDisposed && !view.IsDisposed && web.Source==Home)web.PostWebMessageAsJson(Backend.Json().Serialize(data));
            });
            backend.RuntimeVersion=env.BrowserVersionString;
            web.WebMessageReceived+=MessageFromUI;
            web.NavigationCompleted+=(_,e)=>{
                if(!e.IsSuccess) {Program.Report(new Exception("Ошибка открытия меню. "+e.WebErrorStatus)); Close();return;}
            };
            web.Navigate(Home);
#if VERIFY
            await Verify();
#endif
        }
        async void MessageFromUI(object sender, CoreWebView2WebMessageReceivedEventArgs e){
            if(e.Source!=Home || IsDisposed)return;
            Request req=null;
            object result=null;
            string error=null;
            try {
                req=Backend.Json().Deserialize<Request>(e.WebMessageAsJson);
                switch(req.action) {
                    case "min":WindowState=FormWindowState.Minimized;break;
                    case "max":WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;break;
                    case "close":BeginInvoke(new Action(Close));return;
                    case "theme":BackColor=req.theme=="light"?Color.White:Color.FromArgb(13,13,14);return;
                    default:result=await backend.Handle(this,req);break;
                }
            } catch(Exception ex) {error=ex.GetBaseException().Message;}
            finally {if(req!=null){req.secret=null;req.code=null;}}
            if(req!=null && !view.IsDisposed && !IsDisposed && view.CoreWebView2!=null){
                view.CoreWebView2.PostWebMessageAsJson(Backend.Json().Serialize(new {req.id,result,error}));
            }
        }
    }
}

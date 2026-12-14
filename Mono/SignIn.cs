using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MonoIPA {
    // ipatool only reads the interactive password and code from a TTY.
    // Use an isolated Windows pseudo terminal so neither is put on the command line.
    sealed class SignIn : IDisposable {
        readonly Terminal terminal;
        readonly CancellationTokenSource lifetime=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        readonly StringBuilder buffer=new StringBuilder();
        bool waitingForCode;
        internal bool WaitingForCode => waitingForCode && !lifetime.IsCancellationRequested;
        internal bool Expired => lifetime.IsCancellationRequested;

        public SignIn(string profile) {
            terminal=new Terminal(Components.Shell,Backend.WorkerArguments("signin",profile));
            lifetime.Token.Register(terminal.Stop);
        }
        public void Cancel()=>lifetime.Cancel();
        public void Dispose(){lifetime.Dispose();terminal.Dispose();buffer.Clear();}

        static readonly Regex Controls=new Regex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\a]*(?:\a|\x1b\\))",RegexOptions.Compiled);
        bool AwaitPrompt(string prompt) {
            var chunk=new char[1024];
            while(true){
                lifetime.Token.ThrowIfCancellationRequested();
                var clean=Controls.Replace(buffer.ToString(),"");
                if(prompt!=null && clean.IndexOf(prompt,StringComparison.OrdinalIgnoreCase)>=0){buffer.Clear();return true;}
                if(terminal.Exited && !terminal.HasOutput){lifetime.Token.ThrowIfCancellationRequested();return false;}
                if(!terminal.HasOutput){lifetime.Token.WaitHandle.WaitOne(16);continue;}
                int n=terminal.Read(chunk);
                if(n<=0)return false;
                buffer.Append(chunk,0,n);
                Array.Clear(chunk,0,n);
                if(buffer.Length>8192)buffer.Remove(0,buffer.Length-4096);
            }
        }
        public bool Start(string login,string password) {
            if(!AwaitPrompt("Enter email:"))throw new Exception("Не удалось открыть форму входа ipatool.");
            terminal.Send(login);
            if(!AwaitPrompt("Enter password:"))throw new Exception("Проверьте адрес аккаунта Apple.");
            terminal.Send(password);
            if(AwaitPrompt("Enter 2FA code:")){waitingForCode=true;return false;}
            return Result(false);
        }
        public bool Continue(string code) {
            if(!waitingForCode)throw new Exception("Начните вход заново.");
            waitingForCode=false;
            terminal.Send(code);
            AwaitPrompt(null);
            return Result(true);
        }
        bool Result(bool submittedCode){
            lifetime.Token.ThrowIfCancellationRequested();
            var message=Controls.Replace(buffer.ToString(),"");buffer.Clear();
            if(message.IndexOf("could not save account",StringComparison.OrdinalIgnoreCase)>=0)throw new Exception("Вход выполнен, но ipatool не удалось сохранить аккаунт.");
            // Worker checks both the login exit code and auth info. Long JSON can wrap in ConPTY.
            if(terminal.Success && message.Contains("MONO_SIGNIN_OK"))return true;
            if(Regex.IsMatch(message,"timeout|timed out|network|connect|resolve host|certificate|SSL|TLS",RegexOptions.IgnoreCase))
                throw new Exception("Не удалось связаться с Apple. Проверьте подключение.");
            if(Regex.IsMatch(message,@"\b(locked|disabled)\b|заблокирован",RegexOptions.IgnoreCase))throw new Exception("Аккаунт недоступен. Проверьте его состояние на устройстве Apple.");
            if(Regex.IsMatch(message,"too many|try again later|rate limit|слишком много",RegexOptions.IgnoreCase))throw new Exception("Apple временно ограничила вход. Повторите попытку позже.");
            if(Regex.IsMatch(message,"terms and conditions|not yet been used|условия использования",RegexOptions.IgnoreCase))throw new Exception("Откройте App Store на устройстве Apple и завершите настройку аккаунта.");
            if(submittedCode)throw new Exception("Apple не подтвердила вход после ввода кода. Войдите заново и введите новый шестизначный код.");
            throw new Exception("Apple не подтвердила вход. Проверьте адрес и пароль аккаунта Apple.");
        }

        // Own both ends of each pipe until CreatePseudoConsole duplicates its handles.
        internal sealed class Terminal : IDisposable {
            [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
            struct Startup {
                public int cb;
                public IntPtr reserved,desktop,title;
                public int x,y,cx,cy,columns,rows,fill,flags;
                public short show,size;
                public IntPtr extra,input,output,error,attributes;
            }
            [StructLayout(LayoutKind.Sequential)]
            struct ProcessInfo { public IntPtr process,thread; public uint id,threadId; }
            [DllImport("kernel32.dll", SetLastError=true)] static extern bool CreatePipe(out SafeFileHandle read,out SafeFileHandle write,IntPtr security,uint size);
            [DllImport("kernel32.dll")] static extern int CreatePseudoConsole(int size,SafeFileHandle input,SafeFileHandle output,uint flags,out IntPtr console);
            [DllImport("kernel32.dll")] static extern int ResizePseudoConsole(IntPtr console,int size);
            [DllImport("kernel32.dll")] static extern void ClosePseudoConsole(IntPtr console);
            [DllImport("kernel32.dll",SetLastError=true)] static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,int flags,ref IntPtr bytes);
            [DllImport("kernel32.dll",SetLastError=true)] static extern bool UpdateProcThreadAttribute(IntPtr list,uint flags,IntPtr key,IntPtr value,IntPtr size,IntPtr previous,IntPtr written);
            [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
            [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcessW(string path,StringBuilder cmd,IntPtr pa,IntPtr ta,bool inherit,uint flags,IntPtr env,string cwd,ref Startup info,out ProcessInfo process);
            [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
            [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle,uint ms);
            [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle,out uint result);
            [DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr thread);
            [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr handle,uint result);
            [DllImport("kernel32.dll")] static extern bool PeekNamedPipe(SafeFileHandle pipe,IntPtr data,uint length,IntPtr read,out uint available,IntPtr left);
            IntPtr console,process;
            readonly ProcessJob job=new ProcessJob();
            SafeFileHandle reader,writer;
            FileStream output,input;
            readonly byte[] bytes=new byte[1024];
            readonly Decoder decoder=Encoding.UTF8.GetDecoder();
            static void Check(bool ok){if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error());}
            public Terminal(string tool,string args) {
                try {
                    Check(CreatePipe(out var ttyInput,out writer,IntPtr.Zero,0));
                    using(ttyInput){
                        Check(CreatePipe(out reader,out var ttyOutput,IntPtr.Zero,0));
                        using(ttyOutput)Marshal.ThrowExceptionForHR(CreatePseudoConsole(160|(34<<16),ttyInput,ttyOutput,0,out console));
                    }
                    output=new FileStream(reader,FileAccess.Read,1,false);
                    input=new FileStream(writer,FileAccess.Write,1,false);
                    IntPtr size=IntPtr.Zero;
                    InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref size);
                    IntPtr list=Marshal.AllocHGlobal(size);
                    try {
                        Check(InitializeProcThreadAttributeList(list,1,0,ref size));
                        try {
                            Check(UpdateProcThreadAttribute(list,0,(IntPtr)0x20016,console,(IntPtr)IntPtr.Size,IntPtr.Zero,IntPtr.Zero));
                            var info=new Startup{cb=Marshal.SizeOf(typeof(Startup)),attributes=list};
                            var cmd=new StringBuilder("\""+tool+"\" "+args);
                            Check(CreateProcessW(tool,cmd,IntPtr.Zero,IntPtr.Zero,false,0x80004,IntPtr.Zero,Program.Root,ref info,out var created));
                            process=created.process;
                            try {job.Attach(process);Check(ResumeThread(created.thread)!=uint.MaxValue);}
                            catch {TerminateProcess(process,1);throw;}
                            finally {CloseHandle(created.thread);}
                        } finally {DeleteProcThreadAttributeList(list);}
                    } finally {Marshal.FreeHGlobal(list);}
                }catch{Dispose();throw;}
            }
            public bool HasOutput=>PeekNamedPipe(reader,IntPtr.Zero,0,IntPtr.Zero,out var count,IntPtr.Zero) && count>0;
            public bool Exited=>WaitForSingleObject(process,0)==0;
            public bool Success=>GetExitCodeProcess(process,out uint code) && code==0;
            public int Read(char[] chunk){
                int n=output.Read(bytes,0,bytes.Length-2);
                return decoder.GetChars(bytes,0,n,chunk,0);
            }
            public void Resize(int cols,int rows){
                lock(this)if(console!=IntPtr.Zero && cols>=20 && cols<=500 && rows>=5 && rows<=250)
                    ResizePseudoConsole(console,cols|(rows<<16));
            }
            public void Send(string value,bool enter=true){
                byte[] data=Encoding.UTF8.GetBytes(value);
                try {input.Write(data,0,data.Length);if(enter)input.WriteByte(13);input.Flush();}
                finally {Array.Clear(data,0,data.Length);}
            }
            public void Stop(){lock(this){if(process!=IntPtr.Zero)job.Stop();}}
            public void Dispose(){
                lock(this){
                    job.Dispose();
                    if(process!=IntPtr.Zero){CloseHandle(process);process=IntPtr.Zero;}
                    input?.Dispose();output?.Dispose();reader?.Dispose();writer?.Dispose();
                    if(console!=IntPtr.Zero){ClosePseudoConsole(console);console=IntPtr.Zero;}
                    Array.Clear(bytes,0,bytes.Length);
                }
            }
        }
    }
}

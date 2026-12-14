using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MonoIPA {
    // Each operation owns the worker and its children, including ipatool.
    sealed class ProcessJob : IDisposable {
        [DllImport("kernel32.dll", SetLastError=true)] static extern SafeFileHandle CreateJobObject(IntPtr security,string name);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(SafeFileHandle job,uint exitCode);
        readonly SafeFileHandle handle=CreateJobObject(IntPtr.Zero,null);
        public void Attach(IntPtr process) {
            if(handle.IsInvalid || !AssignProcessToJobObject(handle,process))throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        public void Stop(){if(!handle.IsClosed && !handle.IsInvalid)TerminateJobObject(handle,1);}
        public void Dispose(){Stop();handle.Dispose();}
    }

    sealed class Transfer {
        readonly DirectoryInfo stage=new DirectoryInfo(Program.At(".download-"+Guid.NewGuid().ToString("N")));
        readonly Queue<(double time,long size)> samples=new Queue<(double,long)>();
        readonly IProgress<object> notify;
        readonly object gate=new object();
        volatile int percent=-1;
        volatile bool cancelled;
        bool saved;
        long lastSize, lastTotal;
        public int Id {get;}

        public Transfer(int id,IProgress<object> notify){Id=id;this.notify=notify;}
        public bool Cancel(){
            lock(gate){
                if(saved)return false;
                cancelled=true;
                return true;
            }
        }

        async Task<string> ReadOutput(StreamReader reader){
            string last=null,line;
            while((line=await reader.ReadLineAsync().ConfigureAwait(false))!=null){
                if(line.StartsWith("PROGRESS:",StringComparison.Ordinal) && int.TryParse(line.Substring(9),out int value) && value>=0 && value<=100)
                    percent=value;
                else if(line.Length>0)last=line;
            }
            return last;
        }

        void Report(double now){
            int pct=percent;
            long total=0,bytes=0;
            try {
                // ipatool preallocates .dl-* to the final size. In that mode its
                // integer progress is the only measure of how much has arrived.
                var reserved=stage.GetFiles("*.tmp.dl-*").FirstOrDefault();
                var parts=stage.GetDirectories("*.tmp.parts-*").FirstOrDefault();
                if(reserved!=null){
                    total=reserved.Length;
                    bytes=total*Math.Max(0,pct)/100;
                }else if(parts!=null)bytes=parts.GetFiles().Sum(f=>f.Length);
                else bytes=stage.GetFiles("*.tmp").Sum(f=>f.Length);
            } catch(IOException){return;} // a rename during finalization
            if(pct==100){bytes=Math.Max(bytes,lastSize);total=bytes>0?bytes:lastTotal;}
            if(bytes<lastSize || (total>0 && lastTotal==0))samples.Clear();
            lastSize=bytes;lastTotal=total;
            samples.Enqueue((now,bytes));
            while(samples.Count>1 && now-samples.Peek().time>2.5)samples.Dequeue();
            var first=samples.Peek();
            long speed=now-first.time>=.45 && pct!=100?(long)((bytes-first.size)/(now-first.time)):0;
            notify?.Report(new {kind="progress",id=Id,percent=pct,bytes,total,speed,estimated=total>0 && pct<100});
        }

        public object Run(ProcessStartInfo info){
            stage.Create();
            try {
                info.EnvironmentVariables["MONO_IPA_STAGE"]=stage.FullName;
                using(var job=new ProcessJob())
                using(var proc=Process.Start(info)){
                    try {job.Attach(proc.Handle);}
                    catch {proc.StandardInput.Close();throw;}
                    proc.StandardInput.WriteLine("start");proc.StandardInput.Close();
                    var output=ReadOutput(proc.StandardOutput);
                    var errors=proc.StandardError.ReadToEndAsync();
                    var watch=Stopwatch.StartNew();
                    while(!proc.WaitForExit(220)){
                        if(cancelled){job.Stop();proc.WaitForExit();break;}
                        Report(watch.Elapsed.TotalSeconds);
                    }
                    Task.WaitAll(output,errors);
                    if(cancelled)return new {cancelled=true};
                    Backend.WorkerResult(proc.ExitCode,output.Result);
                }
                var file=stage.GetFiles("*.ipa").SingleOrDefault(f=>f.Extension.Equals(".ipa",StringComparison.OrdinalIgnoreCase));
                if(file==null || file.Length==0)throw new IOException("Не получен файл IPA. Проверьте доступность приложения для iOS.");
                var name=file.Name;
                var apps=Program.At("Apps");
                for(int i=2;File.Exists(Path.Combine(apps,name));i++)name=Path.GetFileNameWithoutExtension(file.Name)+" ("+i+").ipa";
                lock(gate){
                    if(cancelled)return new {cancelled=true};
                    file.MoveTo(Path.Combine(apps,name));saved=true;
                }
                return new {cancelled=false,name};
            } finally {
                for(int attempt=0;attempt<4;attempt++){
                    try {stage.Delete(true);break;}
                    catch(IOException){Thread.Sleep(60);}
                    catch(UnauthorizedAccessException){Thread.Sleep(60);}
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace MonoIPA {
    // Read the actual home screen artwork over the existing Apple device connection.
    // Use short batches so the list is usable before the last icon arrives.
    static class DeviceIcons {
        const string Library="libimobiledevice-1.0.dll", Plist="libplist-2.0.dll";
        const CallingConvention C=CallingConvention.Cdecl;
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string path,IntPtr reserved,int flags);
        [DllImport(Library,CallingConvention=C)] static extern int idevice_new_with_options(out IntPtr device,string udid,int options);
        [DllImport(Library,CallingConvention=C)] static extern int idevice_free(IntPtr device);
        [DllImport(Library,CallingConvention=C)] static extern int sbservices_client_start_service(IntPtr device,out IntPtr client,string name);
        [DllImport(Library,CallingConvention=C)] static extern int sbservices_client_free(IntPtr client);
        [DllImport(Library,CallingConvention=C)] static extern int sbservices_get_icon_pngdata(IntPtr client,string bundle,out IntPtr data,out ulong size);
        [DllImport(Plist,CallingConvention=C)] static extern void plist_mem_free(IntPtr data);
        static readonly object gate=new object();
        static bool loaded;
        public static Dictionary<string,string> Read(string udid,string[] bundles,string[] ids){
            var result=new Dictionary<string,string>();
            lock(gate){
                IntPtr device=IntPtr.Zero,client=IntPtr.Zero;
                try {
                    if(!loaded){
                        foreach(var name in new[]{Plist,Library})
                            if(LoadLibraryEx(Path.Combine(Components.Bin,name),IntPtr.Zero,0x900)==IntPtr.Zero)return result;
                        loaded=true;
                    }
                    if(idevice_new_with_options(out device,udid,2|4)!=0 || device==IntPtr.Zero)return result;
                    if(sbservices_client_start_service(device,out client,"IPA Downloader")!=0 || client==IntPtr.Zero)return result;
                    for(int i=0;i<Math.Min(16,bundles.Length);i++){
                        var bundle=bundles[i];
                        if(!Regex.IsMatch(bundle??"",@"\A[a-zA-Z0-9._-]{1,254}\z"))continue;
                        IntPtr bytes=IntPtr.Zero;
                        try {
                            if(sbservices_get_icon_pngdata(client,bundle,out bytes,out var size)!=0 || bytes==IntPtr.Zero || size<8 || size>400000)continue;
                            var png=new byte[(int)size];Marshal.Copy(bytes,png,0,png.Length);
                            var image=Artwork.Save(ids.ElementAtOrDefault(i),png);
                            if(image!=null)result[bundle]=image;
                        } finally {if(bytes!=IntPtr.Zero)plist_mem_free(bytes);}
                    }
                } finally {
                    if(client!=IntPtr.Zero)sbservices_client_free(client);
                    if(device!=IntPtr.Zero)idevice_free(device);
                }
            }
            return result;
        }
    }
}

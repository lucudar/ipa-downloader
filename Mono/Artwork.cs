using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MonoIPA {
    static class Artwork {
        const int MaxImage=512*1024;
        static readonly string Cache=Program.At("Artwork");
        static bool ValidId(string id)=>Regex.IsMatch(id??"",@"\A[0-9]{6,15}\z");
        static readonly HttpClient Client=new HttpClient(new HttpClientHandler{
            AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate,
            MaxConnectionsPerServer=8,
            SslProtocols=System.Security.Authentication.SslProtocols.Tls12
        }){Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=MaxImage};
        static DateTime nextRequest;
        static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);

        static Artwork(){Client.DefaultRequestHeaders.UserAgent.ParseAdd("IPA-Downloader-Mono/"+Application.ProductVersion);}
        internal static bool AppleUrl(string url)=>url!=null && url.Length<=2048 && !url.Contains("..") &&
            Regex.IsMatch(url,@"\Ahttps://[a-z0-9-]+\.mzstatic\.com/image/[a-zA-Z0-9._%+@/~-]+\.(?:jpe?g|png)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static string IconUrl(string id,string html){
            if(!ValidId(id) || !html.Contains("Apple App Store") || !html.Contains("/api/ios/apps/"+id+"?"))return null;
            var match=Regex.Match(html,@"<meta\s+property=""og:image""\s+content=""([^""<>]{1,2048})""",RegexOptions.IgnoreCase);
            var url=WebUtility.HtmlDecode(match.Groups[1].Value);
            return AppleUrl(url) || (!url.Contains("..") && Regex.IsMatch(url,@"\Ahttps://s3\.amazonaws\.com/sensortower-images/[a-zA-Z0-9._+@/~-]+\.(?:jpe?g|png)\z")) ? url : null;
        }
        static string AsImage(byte[] bytes){
            int n=bytes.Length;
            if(n<100 || n>MaxImage)return null;
            bool jpeg=bytes[0]==0xff && bytes[1]==0xd8 && bytes[2]==0xff && bytes[n-2]==0xff && bytes[n-1]==0xd9;
            bool png=bytes[0]==137 && bytes[1]==80 && bytes[2]==78 && bytes[3]==71 &&
                bytes[n-8]==73 && bytes[n-7]==69 && bytes[n-6]==78 && bytes[n-5]==68;
            if(!jpeg && !png)return null;
            try {
                using(var stream=new MemoryStream(bytes,false))
                using(var image=Image.FromStream(stream,false,false)){
                    if(image.Width!=image.Height || image.Width<32 || image.Width>1024)return null;
                    using(var decoded=new Bitmap(image)){} // Force a decode before publishing a cache hit.
                }
            }catch(Exception e)when(e is ArgumentException || e is OutOfMemoryException || e is System.Runtime.InteropServices.ExternalException){return null;}
            return "data:image/"+(jpeg?"jpeg":"png")+";base64,"+Convert.ToBase64String(bytes);
        }

        // A batch must fit into one WebView message even at the maximum image size.
        internal static Dictionary<string,string> Cached(string[] ids){
            var images=new Dictionary<string,string>();
            foreach(var id in (ids??Array.Empty<string>()).Where(ValidId).Distinct().Take(12)){
                try {
                    var file=new FileInfo(Path.Combine(Cache,id+".img"));
                    if(!file.Exists || file.Length>MaxImage)continue;
                    var image=AsImage(File.ReadAllBytes(file.FullName));
                    if(image!=null)images.Add(id,image);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return images;
        }
        internal static string Save(string id,byte[] bytes){
            var image=AsImage(bytes);
            if(image==null || !ValidId(id))return image;
            string dest=Path.Combine(Cache,id+".img"),temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                Directory.CreateDirectory(Cache);
                try {
                    File.WriteAllBytes(temp,bytes);
                    if(File.Exists(dest))File.Replace(temp,dest,null);
                    else File.Move(temp,dest);
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return image;
        }
        internal static async Task<string> Download(string id,string url){
            if(!ValidId(id) || !AppleUrl(url))return null;
            return Save(id,await Client.GetByteArrayAsync(url).ConfigureAwait(false));
        }
        internal static async Task<object> Find(string id){
            if(!ValidId(id))return null;
            string url;
            await gate.WaitAsync().ConfigureAwait(false);
            try {
                var delay=nextRequest-DateTime.UtcNow;
                if(delay>TimeSpan.FromSeconds(2))return new {retryAfter=delay.TotalMilliseconds};
                if(delay>TimeSpan.Zero)await Task.Delay(delay).ConfigureAwait(false);
                nextRequest=DateTime.UtcNow.AddSeconds(1.5);
                using(var page=await Client.GetAsync("https://app.sensortower.com/overview/"+id).ConfigureAwait(false)){
                    if((int)page.StatusCode==429 || page.StatusCode==HttpStatusCode.Forbidden){
                        var retry=page.Headers.RetryAfter;
                        nextRequest=retry?.Date?.UtcDateTime ?? DateTime.UtcNow.Add(retry?.Delta??TimeSpan.FromMinutes(30));
                        return new {retryAfter=Math.Max(1500,(nextRequest-DateTime.UtcNow).TotalMilliseconds)};
                    }
                    if(page.StatusCode==HttpStatusCode.NotFound || (int)page.StatusCode==422)return null;
                    page.EnsureSuccessStatusCode();
                    url=IconUrl(id,await page.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }finally{gate.Release();}
            if(url==null)return null;
            var image=Save(id,await Client.GetByteArrayAsync(url).ConfigureAwait(false));
            if(image==null)throw new InvalidDataException("Invalid artwork");
            return new {image};
        }
    }
}

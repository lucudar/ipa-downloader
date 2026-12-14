using System;
using System.IO;
using System.Threading;

// Console fixture bundled only by Build.ps1 -Verify. No network access.
static class ToolFixture {
    static int Main(string[] args) {
        var root=Environment.GetEnvironmentVariable("USERPROFILE");
        if(Path.GetFileName(root)!="VerifyData" && !(Path.GetFileName(Path.GetDirectoryName(root))=="Accounts" && Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(root)))=="VerifyData"))return 10;
        var home=Path.Combine(root,".ipatool");
        Directory.CreateDirectory(home);
        var marker=Path.Combine(home,"account");
        if(args[0]=="auth" && args[1]=="login"){
            if(Console.IsInputRedirected || args.Length!=4)return 11;
            Console.Error.Write("Enter email: ");
            string email=Console.ReadLine();
            bool gmail=email=="mono.fixture+test@gmail.com";
            if(!gmail && email!="unit@example.test" && email!="single@example.test")return 12;
            Console.Error.Write("Enter password: ");
            int chars=0;
            while(Console.ReadKey(true).Key!=ConsoleKey.Enter){chars++;Console.Error.Write('*');}
            Console.Error.WriteLine();
            if(chars!=8)return 13;
            if(email=="unit@example.test" || gmail){
                Console.Error.Write("Enter 2FA code: ");
                if(Console.ReadLine()!="012345")return 14;
            }
            File.WriteAllText(marker,email);
            Console.WriteLine("{\"success\":true}");
            return 0;
        }
        if(!File.Exists(marker))return 15;
        if(args[0]=="auth" && args[1]=="revoke"){
            File.Delete(marker);return 0;
        }
        if(args[0]=="auth" && args[1]=="info"){
            Console.WriteLine("email="+File.ReadAllText(marker)+" name=Local Fixture storefront=US success=true");return 0;
        }
        if(args[0]=="list-versions"){
            if(args[2]=="test.app.offloaded" && args[1]!="-b")return 19;
            Console.WriteLine("versions=[\"1928374\",\"1928375\"]");return 0;
        }
        if(args[0]=="get-version-metadata"){
            Console.WriteLine("{\"displayVersion\":\"8.2.0\",\"minimumOSVersion\":\"16.1\",\"releaseDate\":\"2026-07-12\"}");return 0;
        }
        if(args[0]=="list-purchases"){
            Console.OutputEncoding=new System.Text.UTF8Encoding(false);
            string[] rows={"564177498 ВКонтакте (VK)","310633997 WhatsApp","407804998 Ozon (Озон)","1629869891 Ozon Банк","417281773 Авито","544007664 YouTube","387272416 Яндекс Электрички","422689480 Gmail","686449807 Telegram","6447003820 МТС Pay (Без наличных)","569251594 Билайн","835599320 TikTok","1553473179 Hola VPN","483693909 Яндекс Браузер","460177396 Twitch","6450819523 DNS-Shop","495369748 Steam Mobile","389801252 Instagram","1634422317 Яндекс Пэй","881463973 Магнит","1441659687 ВК Мессенджер","361304891 Numbers: Make Spreadsheets","377298193 iMovie","361285480 Keynote: Design Presentations","363590051 Netflix","1274972321 Pixel Art","982107779 Expo Go"};
            var archived=new[]{"6796680119 Лесента","6775542529 Herio Ai - Smart Assistant","387428400 Infinity Blade",
                "6737147855 Crel: Cashback Rewards","6740798108 Safe Tools - Stay Safe Online","6741954135 VPN - Fox VPN Proxy","1480386948 ТНС Энерго",
                "642099621 Flappy Bird","537263603 UNO & Friends"};
            int first=rows.Length;
            Array.Resize(ref rows,first+archived.Length);
            archived.CopyTo(rows,first);
            Console.Write("apps=[");
            for(int i=rows.Length-1;i>=0;i--){
                if(i<rows.Length-1)Console.Write(',');
                int space=rows[i].IndexOf(' ');
                Console.Write("{\"id\":\""+rows[i].Substring(0,space)+"\",\"name\":\""+rows[i].Substring(space+1)+"\",\"purchaseDate\":\"2024-10-"+(28+i/9)+"\",\"kind\":\"iOS App\"}");
            }
            Console.WriteLine("]");return 0;
        }
        if(args[0]=="purchase"){Console.WriteLine("success=true");return 0;}
        if(args[0]!="download")return 16;
        if(args[2]=="test.app.offloaded" && (args[1]!="-b" || Array.IndexOf(args,"1928375")==-1))return 20;
        var folder=args[Array.IndexOf(args,"-o")+1];
        if(!Path.GetFileName(folder).StartsWith(".download-"))return 17;
        bool preallocated=args[2]=="686449807";
        string file=Path.Combine(folder,"Example.ipa"),temp=file+".tmp"+(preallocated?".dl-1-0000000000000000":"");
        using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.ReadWrite)){
            if(preallocated)stream.SetLength(20*1024*1024);
            for(int i=0;i<=20;i++){
                if(!preallocated)stream.SetLength(i*1024*1024);
                Console.Error.WriteLine("PROGRESS:"+(i*5));
                Thread.Sleep(preallocated?170:115);
            }
        }
        File.Move(temp,file);
        Console.WriteLine("{\"success\":true}");
        return 0;
    }
}

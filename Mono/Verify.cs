using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// Compiled only by Build.ps1 -Verify. Exercises the real window against a separate data folder.
namespace MonoIPA {
    sealed partial class Backend {
        internal static readonly bool OfflineCheck=Environment.GetEnvironmentVariable("IPA_VERIFY_OFFLINE")=="1";
        internal static int NetworkIconRequests;
    }
    sealed partial class Window {
        async Task Verify() {
            var web = view.CoreWebView2;
            var file = Program.At("checks.txt");
            File.WriteAllText(file, "", Encoding.UTF8);
            Action<string> log=s=>File.AppendAllText(file, s+Environment.NewLine, Encoding.UTF8);
            async Task Check(string label,string assertion,int max=3500) {
                var started=DateTime.UtcNow;
                while (await web.ExecuteScriptAsync("Boolean("+assertion+")")!="true") {
                    if((DateTime.UtcNow-started).TotalMilliseconds>max) {
                        log(await web.ExecuteScriptAsync("[document.querySelector('dialog[open]')?.innerText,document.querySelector('.transfer')?.innerText,document.body?.innerText.slice(0,300)]"));
                        throw new Exception(label+" failed");
                    }
                    await Task.Delay(55);
                }
                log("OK "+label);
            }
            async Task Capture(string name) {
                await Task.Delay(name.StartsWith("wave")?110:280);
                using(var dest=File.Create(Program.At(name+".png")))await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,dest);
            }
            async Task Click(string selector) {
                if(await web.ExecuteScriptAsync("document.querySelector("+Backend.Json().Serialize(selector)+").click(); true")!="true")throw new Exception("click failed "+selector);
            }
            async Task Credentials(string account="unit") {
                await web.ExecuteScriptAsync("$('#apple-email').value='"+account+"@example.test';$('#apple-password').value='test1234';$('#apple-form').requestSubmit()");
            }
            async Task SignOut(){
                await Click(".account");await Click("[data-action=logout]");await Click("[data-action=confirmLogout]");
                await Check("sign out", "!system.signed && !dialog.open",10000);
            }
            if(Backend.OfflineCheck){
                await Check("offline startup", "typeof system!=='undefined' && system.apps && !chartBusy && !checkingUpdates && !system.checking && !chart.length",15000);
                await web.ExecuteScriptAsync(@"custom=[{id:'363590051',name:'Netflix'},{id:'642099621',name:'Flappy Bird'},
                    {id:'537263603',name:'UNO & Friends'},{id:'387428400',name:'Infinity Blade'},{id:'6737147855',name:'Crel'}];selectPage('list')");
                await Check("offline reload with a new process and no URL hints", "!read('art',null) && $$('.entry .badge img.loaded').filter(i=>i.naturalWidth>0).length===5 && iconCache.size===4",8000);
                if(Backend.NetworkIconRequests!=0)throw new Exception("Icon lookup ran before disk cache");
                log("OK no network requests for cached artwork");await Capture("offline");
                log("PASS");Close();return;
            }
            await Check("Apple chart and host", "typeof system!=='undefined' && system.apps && document.fonts.status==='loaded' && chart.length>0 && !chartBusy && dataRows().every(x=>x.store && !x.date) && typeof catalog==='undefined'",24000);
            log("Windows reduced motion = "+await web.ExecuteScriptAsync("matchMedia('(prefers-reduced-motion:reduce)').matches"));
            log("App animations = "+await web.ExecuteScriptAsync("animated()"));
            await web.ExecuteScriptAsync("theme='dark';applyTheme();document.getElementById('notice').hidden=true;");
            await Check("App Store chart covers", "$$('.entry .badge img').slice(0,15).filter(x=>x.naturalWidth>0).length>=14",22000);
            await Check("free chart has no prices", "!$('.entry .price') && chart.every(x=>!x.paid)");
            await Check("startup GitHub release check", "!checkingUpdates && system.versions?.last && !updateError",21000);
            var archive=Environment.GetEnvironmentVariable("IPA_VERIFY_ARCHIVE");
            if(!string.IsNullOrEmpty(archive)){
                var root=Program.At("UpdateTest");
                var stage=Path.Combine(root,"4.6.5");
                try{
                    try{CoreUpdates.Prepare(archive,"4.6.5","sha256:"+new string('0',64),stage);throw new Exception("Invalid digest accepted");}
                    catch(InvalidDataException){if(Directory.Exists(stage))throw;log("OK wrong release digest rejected before extraction");}
                    await Task.Run(()=>CoreUpdates.Prepare(archive,"4.6.5","sha256:4f61caad3af6392c5f3dc68483c99837d086be67ea3ff54d95a6693f300f585e",stage));
                    if(CoreUpdates.BestVersion(root,"4.5.1")!="4.6.5" || !CoreUpdates.ValidEngine(CoreUpdates.Folder))throw new Exception("Invalid release selection");
                    log("OK GitHub ZIP, PowerShell import, engine hashes and next-launch selection");
                    File.AppendAllText(Path.Combine(stage,"Library.ps1"),"# test");
                    if(CoreUpdates.BestVersion(root,"4.5.1")!="4.5.1")throw new Exception("Damaged engine accepted");
                    log("OK damaged engine falls back to bundled version");
                }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
            }
            await Check("logo fits without underline", "$$('.logo path').length===1 && $('.logo').getBBox().height<=32");
            await Capture("dark");
            await web.ExecuteScriptAsync("window.firstIcon=chart[0].art;failedImages.add(firstIcon);renderCatalog()");
            await Click("[data-action=reloadStore]");
            await Check("retry restores art after temporary network failure", "!chartBusy && !failedImages.has(firstIcon) && $('.entry .badge img.loaded')?.naturalWidth>0 && getComputedStyle($('.entry .badge img.loaded')).opacity==='1'",22000);
            await Click("#themes [data-theme=light]");
            await Capture("waveStart");
            await Capture("waveMiddle");
            await Capture("waveEnd");
            await Check("light", "!transition && document.documentElement.dataset.theme==='light'");
            await Capture("light");
            await Click("[data-paid='1']");await Check("paid chart from Apple", "!chartBusy && chart.length && chart.every(x=>x.paid)",22000);
            await Check("US price in grid", "chart[0].price?.includes('$') && $('.entry .price').textContent===chart[0].price && $$('.entry .price').every(p=>p.offsetWidth<=p.parentElement.clientWidth)",18000);
            await Capture("paid");
            await Click(".get");await Check("paid app price in details and no free purchase", "dialog.open && $('dialog .price')?.textContent===chosen.price && !$('dialog [data-action=purchase]')");await Capture("paid-details");await Click("dialog .x");
            await Click("[data-action=region]");await Click("[data-region=ru]");
            await Check("regional price replaces USD", "!chartBusy && chart[0]?.market==='ru' && $('.entry .price')?.textContent.includes('₽')",22000);
            await Check("RU chart art", "$$('.entry .badge img').slice(0,9).filter(x=>x.naturalWidth>0).length>=8",14000);
            await Capture("paid-ru");
            await Click("[data-action=region]");await Click("[data-region=us]");
            await web.ExecuteScriptAsync("query.value='479516143';enterSearch()");
            await Check("price in Apple search result", "!searchPending && !remoteBusy && remote[0]?.paid && $('.entry .price')?.textContent.includes('$')",22000);
            await Check("all artwork messages returned before WebView reload", "!waiting.size && !iconFrame",24000);
            await web.ExecuteScriptAsync("save('animations',false)");
            if(Environment.GetEnvironmentVariable("IPA_MOTION_CHECK")=="1"){Close();return;}
            var reload = new TaskCompletionSource<bool>();
            web.NavigationCompleted+=(_,e)=>reload.TrySetResult(e.IsSuccess);
            web.Reload();
            if(!await reload.Task)throw new Exception("Reload failed");
            await Check("theme survives reload", "typeof system!=='undefined' && system.apps && document.documentElement.dataset.theme==='light' && !transition",8000);
            await Check("legacy motion toggle no longer disables effects", "animated() && !html.classList.contains('still')");
            await Click("#themes [data-theme=dark]");
            await Check("dark", "!transition && document.documentElement.dataset.theme==='dark'");
            await web.ExecuteScriptAsync("query.value='https://apps.apple.com/us/app/telegram-messenger/id686449807';query.dispatchEvent(new Event('input'))");
            await Check("URL resolved by Apple", "!remoteBusy && !searchPending && document.querySelector('.entry')?.dataset.id==='686449807' && document.querySelectorAll('.entry').length===1",23000);
            await Click(".get");await Check("details", "dialog.open && chosen.id==='686449807'");
            await Check("dialog labels do not select","getComputedStyle($('.dialog-note')).userSelect==='none'");
            await Capture("details");
            await Click("dialog .heart");await Click("dialog .x");
            await web.ExecuteScriptAsync("query.focus();query.select()");
            await Check("search remains selectable", "getComputedStyle(query).userSelect==='text' && query.selectionEnd-query.selectionStart===query.value.length");
            await Click("[data-page=favorites]");await Check("favorite saved", "!transition && activePage==='favorites' && favorites.size===1");
            await Click(".get");await Click("dialog .heart");await Click("dialog .x");
            await Click("[data-page=catalog]");await Check("back to catalog", "!transition && activePage==='catalog' && favorites.size===0 && !chartBusy && $('.rows')",22000);
            await Click("[data-action=listview]");await Check("list", "document.querySelector('.rows.list')");
            await Click("[data-action=grid]");await Check("grid", "!document.querySelector('.rows.list')");
            await web.ExecuteScriptAsync("query.value='686449807';enterSearch()");
            await Check("ID from Apple for custom list", "!remoteBusy && !searchPending && remote[0]?.id==='686449807'",22000);
            await Click(".get");await Click("[data-action=custom]");
            await Check("add to custom list", "custom.length===1 && !dialog.open");
            await Click("[data-page=list]");await Check("custom list", "!transition && activePage==='list' && document.querySelector('.entry')?.dataset.id==='686449807'");
            await Click(".get");await Click("[data-action=custom]");await Check("remove custom", "custom.length===0 && !dialog.open");
            await Click("[data-page=downloads]");await Check("local files", "!transition && activePage==='downloads'");
            await Check("no stale notice over next page", "$('#notice').hidden");
            if(File.Exists(Program.At(@"Apps\Binary.ipa"))) {
                await Click("[data-action=metadata]");
                await Check("PowerShell metadata", "dialog.open && dialog.textContent.includes('16.4')",10000);
                await Click("dialog .x");
                await Click("[data-action=compatibility]");
                await Check("all files iOS compatibility", "dialog.open && $('.review')?.innerText.includes('16.4')",15000);
                await Click("dialog .x");
            }
            await Click("[data-page=settings]");await Check("settings", "!transition && document.querySelector('#region')");
            await Check("dependency checks", "componentReport?.psOK && componentReport.ipa && componentReport.tools && componentReport.writable && componentReport.terminal && !componentReport.missing.length");
            log(await web.ExecuteScriptAsync("componentReport"));
            await Click("[data-action=components]");await Capture("components");
            await Check("Bonjour help is available", "$('.bonjour-help')?.textContent.includes('mdnsNSP.dll')");
            await Click("[data-action=recheck]");await Check("repeat dependency checks","!componentRequest && $$('#component-list .line').length===7");
            await Click("dialog .x");
            await Click("#region");
            await Check("175 storefronts", "$$('#regions button').length===175 && document.activeElement===$('#region-search')");
            await Capture("regions");
            await web.ExecuteScriptAsync("$('#region-search').value='japan';$('#region-search').dispatchEvent(new Event('input'));$('#region-search').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter'}))");
            await Check("region search and keyboard selection", "region==='jp' && read('region')==='jp' && !dialog.open && $('#region span').textContent==='Япония'");
            await Click("#region");await Click("[data-region=us]");
            await Check("Mono, engine and ipatool versions in settings", "!$('[data-action=motion]') && $('.release-heading').innerText.includes('Mono 4.6.1') && $('#updates').innerText.includes('4.6.5') && $('#updates').innerText.includes('1.3.8')");
            await Click("[data-action=archiveIcons]");await Check("disable archive lookup", "!archiveEnabled && read('archiveIcons')===false");
            await Click("[data-action=archiveIcons]");await Check("enable archive lookup", "archiveEnabled && read('archiveIcons')===true");
            await Capture("settings");
            await web.ExecuteScriptAsync("window.lastCheck=system.versions.last");await Click("[data-action=updates]");
            await Check("manual update check", "!checkingUpdates && !updateError && system.versions.last!==window.lastCheck && !system.versions.pending",22000);
            await Click("[data-action=console]");
            await Check("embedded original login menu", "menuSession && $('#terminal .xterm-rows')?.textContent.includes('Apple')",15000);
            await Capture("console");
            await web.ExecuteScriptAsync("menuSession.terminal.input('5\\r')");
            await Check("embedded command input", "$('#terminal .xterm-rows').textContent.includes('Sign in') || $('#terminal .xterm-rows').textContent.includes('Log in') || $('#terminal .xterm-rows').textContent.includes('Language changed')",7000);
            await Click("dialog .x");await Check("embedded program closes and data refreshes", "!menuSession && !waiting.size && !dialog.open",10000);
            await Click("[data-page=catalog]");await Check("catalog", "!transition && activePage==='catalog'");
            await Check("isolated test profile", "!system.signed && !system.checking");
            var deviceDll=Path.Combine(Components.Bin,"libimobiledevice-1.0.dll");
            File.Move(deviceDll,deviceDll+".offline");
            await Click(".account");await Check("in-app sign-in", "$('#apple-password')?.type==='password' && document.activeElement===$('#apple-email')");
            await Capture("account");
            await web.ExecuteScriptAsync(@"$('#apple-email').value='\u00a0mailto:mono.fixture+test\u200b@gmail.com\u2069';$('#apple-email').dispatchEvent(new Event('input'))");
            await Check("Gmail paste removes invisible formatting and preserves plus address", "$('#apple-email').value==='mono.fixture+test@gmail.com' && !$('#email-hint').hidden && $('#apple-email').validity.valid");
            await Capture("gmail");
            await web.ExecuteScriptAsync("$('#apple-password').value='test1234';$('#apple-form').requestSubmit()");
            await Check("two-factor prompt", "$('#apple-code') && !$('#apple-password')",12000);
            await Capture("code");
            await Click("dialog .x");
            await Check("cancel sign-in", "!waiting.size && !system.signed && !dialog.open && !$('#apple-form')",6000);
            await Click(".account");
            await web.ExecuteScriptAsync("$('#apple-email').value='mono.fixture+test@gmail.com';$('#apple-password').value='test1234';$('#apple-form').requestSubmit()");
            await Check("Gmail fixture requests new code", "$('#apple-code')",12000);
            await web.ExecuteScriptAsync("$('#apple-code').value='012345';$('#apple-form').requestSubmit()");
            await Check("Gmail fixture with 2FA and device library absent", "system.signed && system.email==='mono.fixture+test@gmail.com' && !dialog.open",12000);
            await SignOut();
            await web.ExecuteScriptAsync("query.value='686449807';enterSearch()");
            await Check("Telegram found before login", "!remoteBusy && !searchPending && remote[0]?.id==='686449807'",22000);
            await Click(".get");await Click("[data-action=download]");
            await Credentials();await Check("two-factor from details", "$('#apple-code')",12000);
            await web.ExecuteScriptAsync("$('#apple-code').value='999999';$('#apple-form').requestSubmit()");
            await Check("rejected code clears secrets and keeps email", "!system.signed && !$('.auth-error').hidden && $('#apple-email').value==='unit@example.test' && $('#apple-password').value==='' && !$('#apple-code')",8000);
            await Credentials();await Check("retry after rejected code","$('#apple-code')",12000);
            await web.ExecuteScriptAsync("const clip=new DataTransfer();clip.setData('text/plain','012 345');$('#apple-code').dispatchEvent(new ClipboardEvent('paste',{clipboardData:clip,cancelable:true}))");
            await Check("formatted 2FA paste", "$('#apple-code')?.value==='012345'");
            await web.ExecuteScriptAsync("$('#apple-form').requestSubmit()");
            await Check("sign-in returns to app", "system.signed && system.email==='unit@example.test' && dialog.open && $('[data-action=download]')",12000);
            File.Move(deviceDll+".offline",deviceDll);log("OK fixture sign-in with device library absent");
            await Click("[data-action=download]");
            await Check("preallocated progress and speed", "jobs[0]?.progress?.percent>=20 && jobs[0].progress.percent<95 && jobs[0].progress.bytes<jobs[0].progress.total && jobs[0].progress.estimated && $('#received')?.textContent.includes('/с')",10000);
            log(await web.ExecuteScriptAsync("$('.transfer').innerText"));await Capture("progress");
            await Click("[data-action=cancelDownload]");await Check("cancel transfer", "jobs[0]?.state==='cancelled' && !transfer",7000);
            if(Directory.GetDirectories(Program.Root,".download-*").Length>0 || File.Exists(Program.At(@"Apps\Example.ipa")))throw new Exception("Partial download survived cancellation");
            log("OK staging cleanup");
            await Click("[data-action=again]");
            await web.ExecuteScriptAsync("details({id:'324684580',name:'Spotify'});download();");
            await Check("retry and queue second app", "jobs.length===2 && jobs[1].state==='queued' && jobs[0].progress?.percent>=25",10000);
            await Capture("queue");
            await Check("streamed file byte count", "jobs.length===1 && !jobs[0].progress?.estimated && jobs[0].progress?.bytes>0 && jobs[0].progress?.speed>0",12000);
            await Check("two completed files without overwrite", "!jobs.length && !transfer && files.some(f=>f.name==='Example.ipa') && files.some(f=>f.name==='Example (2).ipa')",10000);
            await Click(".account");await Click("[data-action=addAccount]");
            await Credentials("invalid");
            await Check("failed additional login preserves account", "!$('.auth-error').hidden && system.email==='unit@example.test' && system.accounts.length===1",12000);
            await Click("dialog .x");await Click(".account");await Click("[data-action=addAccount]");await Credentials("single");
            await Check("two independent accounts", "!dialog.open && system.email==='single@example.test' && system.accounts.length===2",12000);
            await web.ExecuteScriptAsync("refreshAccount();");
            await Check("account selection survives refresh", "!system.checking && system.email==='single@example.test' && system.accounts.length===2",12000);
            await Click(".account");await Capture("accounts");await Click("[data-profile=default]");
            await Check("switch to first account", "!dialog.open && system.email==='unit@example.test' && system.accounts.length===2",9000);
            await Click("[data-page=purchases]");await Check("purchases tab", "!transition && activePage==='purchases'");
            Directory.CreateDirectory(Program.At("Artwork"));
            var damaged=new byte[512];damaged[0]=255;damaged[1]=216;damaged[2]=255;damaged[510]=255;damaged[511]=217;
            File.WriteAllBytes(Program.At(@"Artwork\363590051.img"),damaged);
            if(Artwork.Cached(new[]{"363590051","../363590051"}).Count!=0)throw new Exception("Invalid image accepted");
            log("OK damaged image with JPEG header and trailer rejected");
            await web.ExecuteScriptAsync("iconCache.delete('363590051');iconUrls.delete('363590051')");
            await Click("[data-action=allPurchases]");
            await Check("separate purchase history", "purchases?.full && purchases.length===36 && dataRows().every(a=>a.purchase && a.date && !a.store) && $('#hero').hidden",10000);
            await Check("reported icons embedded", "['6796680119','6775542529','6737147855','6740798108','6741954135','1480386948'].every(id=>document.querySelector(`[data-app='${id}'] img`)?.naturalWidth===100)");
            await web.ExecuteScriptAsync("document.querySelector(`[data-app='6740798108']`).scrollIntoView({block:'center'})");
            await Check("purchase artwork, Apple lookup and archived icons", "$$('.entry img').filter(x=>x.naturalWidth>0).length===36 && publicIcon(iconUrls.get('363590051')) && iconCache.has('387428400')",58000);
            await Check("two live archive hits outside the bundled list", "['642099621','537263603'].every(id=>!Object.hasOwn(covers,id) && iconCache.get(id)?.startsWith('data:image/'))");
            if(Artwork.Cached(new[]{"363590051","387428400","537263603","642099621"}).Count!=4)throw new Exception("Missing image in disk cache");
            log("OK Apple and archive bytes restored from disk, damaged entry replaced");
            if(Artwork.AppleUrl("https://is1.mzstatic.com.example.org/image/a.jpg") || Artwork.AppleUrl("file:///image.png") ||
                Artwork.IconUrl("363590051","Apple App Store /api/ios/apps/3635900511? <meta property=\"og:image\" content=\"https://is1.mzstatic.com/image/1.jpg\">")!=null ||
                await Artwork.Find("123456/other")!=null)throw new Exception("Invalid artwork source accepted");
            log("OK mismatched ID, non-numeric archive ID and invalid image hosts rejected");
            await Capture("purchases");
            await web.ExecuteScriptAsync("$('#purchase-query').focus();$('#purchase-query').value='авито';$('#purchase-query').dispatchEvent(new Event('input'))");
            await Check("search purchase history in place", "dataRows().length===1 && dataRows()[0].id==='417281773' && document.activeElement===$('#purchase-query')");
            await Click(".get");await Check("purchase shows icon in details", "dialog.open && dialog.querySelector('.badge img')?.naturalWidth>0 && !$('dialog [data-action=purchase]')");await Click("dialog .x");
            await web.ExecuteScriptAsync(@"window.actualPurchases=purchases;window.artRPC=rpc;
                window.iconCalls=[];window.filterPurchases=text=>{const q=$('#purchase-query');q.value=text;q.dispatchEvent(new Event('input'))};
                window.fakeID='910000000001';window.otherID='910000000002';window.retryID='910000000003';
                window.iconImage=iconCache.get('363590051');
                rpc=async(action,args,progress)=>{
                    if(!['lookup','appleIcon','archiveIcon'].includes(action))return artRPC(action,args,progress);
                    iconCalls.push({action,...args});
                    if(action==='lookup'){
                        if(args.ids.includes(fakeID))return new Promise(resolve=>window.finishLookup=resolve);
                        if(args.ids.includes(otherID) && args.region==='us')throw Error('temporary');
                        if(args.ids.includes(otherID))return [{id:otherID,art:'https://is1.mzstatic.com/image/2.png'}];
                        return [];
                    }
                    if(action==='appleIcon')return iconImage;
                    if(iconCalls.filter(c=>c.action==='archiveIcon').length===1)throw Error('temporary');
                    return {image:iconImage};
                };
                purchases=Object.keys(covers).slice(0,97).map((id,i)=>({name:'Row '+i,id,purchase:true}));
                purchases[48]={id:fakeID,name:'Авито другое приложение',purchase:true};
                purchases[96]={id:otherID,name:'Second match',purchase:true};filterPurchases('')");
            await Click("[data-action=more]");
            await web.ExecuteScriptAsync("$(`[data-app='${fakeID}']`).scrollIntoView({block:'center'})");
            await Check("second page loads by ID despite a similar name", "$$('.entry').length===96 && typeof finishLookup==='function' && !$(`[data-app='${fakeID}'] img`)",9000);
            await Click("[data-action=more]");
            await Check("third page renders during a lookup", "$$('.entry').length===97");
            await web.ExecuteScriptAsync(@"filterPurchases('Second match');finishLookup([{id:fakeID,art:'https://is1.mzstatic.com/image/1.png'}])");
            await Check("filter during lookup, fallback region and no stale results", "$('[data-app]')?.dataset.app===otherID && $$('.entry').length===1 && $('.entry img')?.naturalWidth>0 && iconCalls.filter(c=>c.action==='lookup' && c.ids.includes(otherID)).length===2 && !iconCalls.some(c=>c.appId===fakeID)",12000);
            await web.ExecuteScriptAsync("filterPurchases('Авито');details(dataRows()[0]);lookupIcons();lookupIcons()");
            await Check("one image request shared by modal and restored row", "$$('.badge img.loaded').length===2 && iconCalls.filter(c=>c.appId===fakeID).length===1 && iconCalls.filter(c=>c.ids?.includes(fakeID)).length===1");
            await Click("dialog .x");
            await web.ExecuteScriptAsync("purchases=[{id:retryID,name:'Retry',purchase:true}];filterPurchases('')");
            await Check("automatic retry after an archive outage", "$('.entry img')?.naturalWidth>0 && iconCalls.filter(c=>c.action==='archiveIcon' && c.appId===retryID).length===2",31000);
            await web.ExecuteScriptAsync(@"window.reconnected='910000000004';window.recoveryCalls=0;
                rpc=async(action,args,progress)=>{
                    if(action==='cachedIcons')return artRPC(action,args,progress);
                    if(action==='appleIcon' && ++recoveryCalls>1)return iconImage;
                    throw Error('offline');
                };
                purchases=[{id:reconnected,name:'Recovery',art:'https://is1.mzstatic.com/image/4.png',purchase:true}];filterPurchases('')");
            await Check("network loss leaves a retryable badge", "recoveryCalls===1 && $('.entry .badge[data-lookup]') && !$('.entry img') && !iconLoads.appleIcon && !iconLoads.lookup");
            await web.ExecuteScriptAsync("window.dispatchEvent(new Event('online'))");
            await Check("online event resumes pending icons", "recoveryCalls===2 && $('.entry img.loaded')?.naturalWidth>0");
            await web.ExecuteScriptAsync(@"window.diskIDs=new Set();window.unexpectedOnline=0;
                rpc=async(action,args)=>{
                    if(action!=='cachedIcons'){unexpectedOnline++;throw Error('network disabled')}
                    args.ids.forEach(id=>diskIDs.add(id));
                    return Object.fromEntries(args.ids.map(id=>[id,iconImage]));
                };
                purchases=Array.from({length:625},(_,i)=>({id:String(920000000000+i),name:'Cache '+i,purchase:true}));
                limit=672;renderCatalog();$('.entry:last-child').scrollIntoView({block:'end'})");
            await Check("625 distinct cached IDs render without network access", "diskIDs.size===625 && !unexpectedOnline && $$('.entry .badge img.loaded').length===625 && $('.entry:last-child img').naturalWidth>0",12000);
            await web.ExecuteScriptAsync("for(const id of diskIDs)iconCache.delete(id);limit=48");
            await web.ExecuteScriptAsync("purchases=actualPurchases;rpc=artRPC;filterPurchases('');$('#scroll').scrollTop=0");
            await Click("[data-page=catalog]");await Check("catalog for batch", "!transition && activePage==='catalog'");
            await Check("catalog independent of purchase history", "dataRows().length===chart.length && dataRows().every(a=>a.store && !a.purchase && !a.date)");
            await web.ExecuteScriptAsync("query.value='417281773';enterSearch()");
            await Check("no synthetic app from history or archived ID", "!remoteBusy && !searchPending && !remoteStatus && dataRows().length===remote.length && dataRows().every(a=>a.store && !a.date)",22000);
            await web.ExecuteScriptAsync("query.value='686449807,324684580,686449807';query.dispatchEvent(new Event('input'))");
            await Check("Apple resolves comma separated IDs", "!remoteBusy && !searchPending && remote.length===2",22000);
            await Click("[data-action=select]");await Click("[data-action=pickAll]");
            await Check("multiple IDs, no duplicates", "selection.size===2 && $$('.pick[aria-pressed=true]').length===2");
            await Check("selection bar left corners", "parseFloat(getComputedStyle($('#selection')).borderTopLeftRadius)>=16 && parseFloat(getComputedStyle($('#selection')).borderBottomLeftRadius)>=16");
            await Capture("selection");
            await Click("[data-action=batchDownload]");await Check("batch account selection", "$$('.batch-profiles input').length===2 && checkedProfiles()[0]==='default'");await Capture("batch");
            await Click("dialog .x");await Click("[data-action=batchPurchase]");await Click("[data-action=confirmClaims]");
            await Check("batch purchase", "!batchBusy && dialog.innerText.includes('Выполнено 2 из 2')",15000);await Click("dialog .x");
            await web.ExecuteScriptAsync(@"window.previousRPC=rpc;
                rpc=async(action,params,progress)=>{
                    if(action==='devices')return [{name:'iPhone 16 Pro',id:'000000001111111122222222',os:'18.6',connection:'USB'}];
                    if(action==='deviceIcons')return {};
                    if(action==='deviceApps')return [...featured.slice(0,16).map(([name],i)=>({name,bundle:'test.app.'+i,id:'686449807 324684580 6448311069 389801252 544007664 985746746 310633997 835599320 429047995 333903271 535886823 460177396 1064216828 6473753684 284993459 284882215'.split(' ')[i],installed:'1.2.'+i,offloaded:false})),{name:'Offloaded App',id:'',bundle:'test.app.offloaded',installed:'8.2.0',offloaded:true}];
                    return previousRPC(action,params,progress);
                }");
            await Click("[data-page=devices]");await Check("interactive iPhone card", "!transition && $('.device-card .handset')");await Capture("devices");
            await Click(".device-card");await Check("device app list", "phone?.loaded && $$('.phone-entries .entry').length===17");await Capture("phone");
            await web.ExecuteScriptAsync("$('#phone-query').value='test.app.0';$('#phone-query').dispatchEvent(new Event('input'))");
            await Check("search phone by bundle", "$$('.phone-entries .entry').length===1 && $('.phone-entries').innerText.includes('Telegram')");
            await web.ExecuteScriptAsync("$('#phone-query').value='';$('#phone-query').dispatchEvent(new Event('input'))");
            await Click("[data-filter=offloaded]");await Check("offloaded filter", "phoneRows().length===1 && phoneRows()[0].id==='test.app.offloaded'");
            await Click(".get");await Check("device version separate from store", "dialog.innerText.includes('8.2.0') && dialog.innerText.includes('Последняя') && !dialog.querySelector('.heart')");await Click("dialog .x");
            await Click("[data-action=select]");await Click(".pick");await Click("[data-action=batchDownload]");await Click("[data-action=batchVersion]");
            await Check("versions by bundle ID", "$('[data-id-version=\\\"1928375\\\"]')",10000);
            await Click("[data-id-version='1928375']");await Check("selected version metadata", "dialog.innerText.includes('16.1') && $('[data-action=useBuild]')",10000);
            await Click("[data-action=useBuild]");await Click("[data-action=confirmBatch]");
            await Check("versioned download using bundle ID", "!transfer && !jobs.length && files.some(f=>f.name==='Example (3).ipa')",15000);
            await web.ExecuteScriptAsync(@"window.installedTargets=[];
                rpc=async(action,params,progress)=>{
                    if(action==='devices')return [{name:'iPhone Test',id:'aaa',os:'18.6'},{name:'iPad Test',id:'bbb',os:'17.6'}];
                    if(action==='install'){installedTargets.push(params);return true;}
                    return previousRPC(action,params,progress);
                }");
            await Click("[data-action=select]");await Click(".pick");await Click("[data-action=batchInstall]");
            await Check("no preselection on multiple devices", "$$('.batch-profiles input').length===2 && $('[data-action=installMany]').disabled");
            await Click(".batch-profiles input");await Click("[data-action=installMany]");
            await Check("install only on selected test device", "!batchBusy && installedTargets.length===1 && installedTargets[0].device==='aaa'");await Click("dialog .x");
            await web.ExecuteScriptAsync("rpc=previousRPC");
            if(Environment.GetEnvironmentVariable("IPA_PHONE_CHECK")=="1"){
                await Click("[data-page=devices]");
                await Check("USB card in real window", "!transition && devices.length===1 && $('.device-card')",18000);
                await Click(".device-card");
                await Check("USB user apps in real window", "phone?.loaded && phone.apps.length>0 && $$('.phone-entries .entry').length>0",35000);
                await Check("USB artwork in real window", "phoneIcons.size>0 && $$('.phone-entries img').some(x=>x.src.startsWith('data:image/png') && x.naturalWidth>0)",20000);
                log("Connected device app count "+await web.ExecuteScriptAsync("phone.apps.length"));
                await Click("[data-action=backDevices]");await Click("[data-page=downloads]");
                await Check("leave device while icons load", "!transition && activePage==='downloads' && !phone");
            }
            await Click(".account");await Click("[data-action=logout]");await Click("[data-action=confirmLogout]");
            await Check("logout selects remaining account", "!dialog.open && system.email==='single@example.test' && system.accounts.length===1",10000);
            await Check("account change clears old purchases", "purchases===null && purchaseQuery===''");
            await SignOut();
            await Click(".account");await Credentials("single");
            await Check("sign-in without second factor", "system.signed && !dialog.open",12000);
            await SignOut();
            await Click("[data-page=catalog]");await Check("return to catalog", "!transition && activePage==='catalog'");
            Size=new Size((int)(805*scale),(int)(583*scale));
            await Check("compact", "innerWidth<900 && !document.documentElement.scrollLeft");
            await web.ExecuteScriptAsync("document.getElementById('notice').hidden=true;");
            await Capture("small");
            await Click("[data-page=settings]");await Check("compact settings", "!transition && !!$('#region') && !!componentReport");await Click("[data-action=components]");
            await Check("compact component scrolling", "$('#component-list').scrollHeight>$('#component-list').clientHeight && $('dialog .primary').getBoundingClientRect().bottom<innerHeight && dialog.scrollHeight<=dialog.clientHeight+1");
            await Capture("components-small");await Click("dialog .x");
            await Click("[data-action=max]");await Check("maximize", "innerWidth>900");
            await Click("[data-action=max]");await Check("restore", "innerWidth<900");
            await Click(".nav-toggle");await Check("drawer", "document.body.classList.contains('expanded')");
            await web.ExecuteScriptAsync("document.dispatchEvent(new KeyboardEvent('keydown',{code:'KeyK',ctrlKey:true}))");
            await Check("search closes drawer", "!document.body.classList.contains('expanded') && document.activeElement===query");
            await web.ExecuteScriptAsync("query.value='686449807';query.dispatchEvent(new Event('input'));searchStore();");
            await Check("App Store lookup completed", "!remoteBusy",20000);
            log(await web.ExecuteScriptAsync("remote.length ? remote[0].id + ' v' +remote[0].version : remoteStatus"));
            await Check("App Store ID and version", "remote.length && remote[0].id==='686449807' && remote[0].version");
            await Click("dialog .x");
            await web.ExecuteScriptAsync("query.value='telegram';query.dispatchEvent(new Event('input'));searchStore();");
            await Check("App Store text search completed", "!remoteBusy",20000);
            await Check("App Store name", "remote.some(app=>app.id==='686449807')");
            await Check("online artwork", "$$('.entry img').some(img=>publicIcon(iconUrls.get(img.parentElement.dataset.app)) && img.src.startsWith('data:image/') && img.naturalWidth>0)",14000);
            log("PASS");Close();
        }
    }
}

'use strict';

// Key all asynchronous work by App Store ID. A render can replace the entire
// list while a request is in flight, including the row that started it.
const publicIcon=url=>typeof url==='string' && url.length<=2048 && !url.includes('..') &&
  /^https:\/\/[a-z0-9-]+\.mzstatic\.com\/image\/[a-z0-9._%+@/~\-]+\.(?:jpe?g|png)$/i.test(url);
const iconCache=new Map(),phoneArtById=new Map(),iconJobs=new Map(),iconUrls=new Map();
const failedImages=new Set();
const iconLoads={cachedIcons:0,lookup:0,appleIcon:0,archiveIcon:0};
let iconFrame,iconTimer,nextLookup=0,nextArchive=0,archiveEnabled=true;
function restoreIcons(){
  archiveEnabled=read('archiveIcons',true)!==false;
  // Older profiles stored only hints. Disk images always take precedence.
  for(const [id,url] of Object.entries(read('art',{})))if(idPattern.test(id)&&publicIcon(url))iconUrls.set(id,url);
}
function retryIcons(){
  failedImages.clear();
  for(const [id,job] of iconJobs)if(!job.busy)iconJobs.delete(id);
  lookupIcons();
}
function imageSource(item){
  const id=String(item.id),device=phoneIcons.get(item.bundle)||phoneArtById.get(id);
  const local=idPattern.test(id)?(Object.hasOwn(covers,id)?id:null):bundleIds.get(item.bundle?.toLowerCase());
  const bundled=local?`covers/${local}.webp`:'';
  if(publicIcon(item.art)&&idPattern.test(id))iconUrls.set(id,item.art);
  const cached=iconCache.get(id);
  const source=device || cached || (failedImages.has(bundled)?'':bundled);
  const waitingForPhone=Object.hasOwn(item,'installed') && phone && !phone.attempted?.has(item.bundle);
  const lookup=idPattern.test(id) && !waitingForPhone && !device && !cached && (!source || (item.store && publicIcon(item.art)));
  return {source,lookup};
}
function setBadge(el,src){
  delete el.dataset.lookup;
  const img=el.querySelector('img');
  if(img?.getAttribute('src')===src)return;
  img?.remove();
  el.insertAdjacentHTML('beforeend',coverImg(src));
}
function showIcon(id,src){
  if(!/^data:image\/(?:png|jpeg);base64,/.test(src))return false;
  iconJobs.delete(id);
  iconCache.set(id,src);
  for(const el of $$(`.badge[data-app="${id}"][data-lookup]`))setBadge(el,phoneArtById.get(id)||src);
  return true;
}
function iconFailed(img){
  const el=img.parentElement,{app:id,bundle}=el.dataset,src=img.getAttribute('src');
  img.remove();
  if(src.startsWith('covers/'))failedImages.add(src);
  if(phoneIcons.get(bundle)===src)phoneIcons.delete(bundle);
  if(phoneArtById.get(id)===src)phoneArtById.delete(id);
  if(iconCache.get(id)===src)iconCache.delete(id);
  if(!idPattern.test(id))return;
  el.dataset.lookup='';
  if(src.startsWith('data:')){
    const job=iconJob(id);
    job.disk=true;
    deferIcon(job);
  }
  lookupIcons();
}
function iconJob(id){
  if(!iconJobs.has(id))iconJobs.set(id,{id,attempt:0,after:0,regions:new Set(),failed:new Set()});
  return iconJobs.get(id);
}
function deferIcon(job){
  const delay=[2500,10000,30000][job.attempt++];
  job.after=delay?Date.now()+delay:Infinity;
  job.regions.clear();job.failed.clear();job.temporary=false;
}
async function loadArtwork(action,jobs,args){
  jobs.forEach(job=>job.busy=true);
  iconLoads[action]++;
  const [job]=jobs;
  try{
    const result=await rpc(action,args);
    if(action==='cachedIcons'){
      for(const {id} of jobs)if(result?.[id])showIcon(id,result[id]);
    }else if(action==='lookup'){
      for(const {id,art} of result)if(args.ids.includes(id) && publicIcon(art))iconUrls.set(id,art);
    }else if(action==='appleIcon'){
      if(!showIcon(job.id,result))throw new Error('Invalid image');
    }else if(result?.retryAfter){
      nextArchive=Date.now()+result.retryAfter;
    }else if(!showIcon(job.id,result?.image)){
      if(job.temporary)deferIcon(job);
      else job.after=Infinity;
    }
  }catch{
    if(action==='archiveIcon')deferIcon(job);
    if(action==='appleIcon')job.failed.add(args.artworkUrl);
    if(action==='lookup'||action==='appleIcon')for(const item of jobs)item.temporary=true;
  }finally{
    for(const item of jobs){
      if(action==='cachedIcons')item.disk=true;
      if(action==='lookup')item.regions.add(args.region);
      item.busy=false;
    }
    iconLoads[action]--;
    lookupIcons();
  }
}
function lookupIcons(){
  if(host && !iconFrame)iconFrame=requestAnimationFrame(processIcons);
}
function processIcons(){
  iconFrame=0;clearTimeout(iconTimer);
  const now=Date.now(),visible=new Set(),pending=new Map();
  let wake=Infinity;
  const area=dialog.open?dialog:content;
  for(const el of area.querySelectorAll('.badge[data-lookup]')){
    const id=el.dataset.app;
    if(!idPattern.test(id))continue;
    const ready=phoneArtById.get(id)||iconCache.get(id);
    if(ready){setBadge(el,ready);continue}
    const job=iconJob(id);
    if(job.busy)continue;
    if(job.after>now){wake=Math.min(wake,job.after);continue}
    const rect=el.getBoundingClientRect();
    if(!rect.height)continue;
    if(rect.top<innerHeight+80 && rect.bottom>0)visible.add(id);
    pending.set(id,job);
  }
  const jobs=[...pending.values()].sort((a,b)=>Number(visible.has(b.id))-Number(visible.has(a.id)));
  const disk=jobs.filter(j=>!j.disk);
  while(disk.length && iconLoads.cachedIcons<2){
    const group=disk.splice(0,12);
    loadArtwork('cachedIcons',group,{ids:group.map(j=>j.id)});
  }
  if(!navigator.onLine)return;
  const regions=[...new Set([(system.storefront||'').toLowerCase(),region,'us','ru','kz'].filter(c=>countryCodes.includes(c)))];
  const batch=[];
  let country;
  for(const job of jobs){
    if(!job.disk)continue;
    const {id}=job,url=iconUrls.get(id);
    if(url && !job.failed.has(url) && !failedImages.has(url)){
      if(iconLoads.appleIcon<6)loadArtwork('appleIcon',[job],{appId:id,artworkUrl:url});
      continue;
    }
    const next=regions.find(c=>!job.regions.has(c));
    if(next){
      country??=next;
      if(country===next && batch.length<50)batch.push(job);
    }else if(!archiveEnabled || (job.temporary && job.attempt===0)){
      if(job.temporary){deferIcon(job);wake=Math.min(wake,job.after)}
      else job.after=Infinity;
    }else if(visible.has(id)){
      if(nextArchive>now)wake=Math.min(wake,nextArchive);
      else if(iconLoads.archiveIcon<2)loadArtwork('archiveIcon',[job],{appId:id});
    }
  }
  // Coalesce disk misses into one Apple request per region. CDN and archive
  // downloads can continue independently of slower regional lookups.
  if(batch.length && !iconLoads.lookup && !iconLoads.cachedIcons){
    if(nextLookup>now)wake=Math.min(wake,nextLookup);
    else {
      nextLookup=now+3000;
      loadArtwork('lookup',batch,{region:country,ids:batch.map(j=>j.id)});
    }
  }
  if(Number.isFinite(wake))iconTimer=setTimeout(lookupIcons,Math.min(2147483647,Math.max(1,wake-now)));
}
window.addEventListener('online',retryIcons);

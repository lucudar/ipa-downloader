'use strict';
const $ = selector => document.querySelector(selector);
const $$ = selector => Array.from(document.querySelectorAll(selector));
const html = document.documentElement;
const dialog = $('#dialog'), query = $('#query'), popup = $('#popup'), content = $('#content');
const narrow = matchMedia('(max-width: 920px)');
const reduced = matchMedia('(prefers-reduced-motion: reduce)');
const host = window.chrome?.webview;
const esc = text => String(text ?? '').replace(/[&<>"']/g, char => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[char]));
const svg = (name, brand=false) => `<svg width="18" height="18" viewBox="0 0 24 24" aria-hidden="true" ${brand?'fill="currentColor"':'fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"'} class="${name==='loader-circle'?'busy':''}">${symbols[name] || ''}</svg>`;
const btn = (action, text, icon='', cls='secondary', attrs='') => `<button type="button" data-action="${action}" class="${cls}" ${attrs}>${icon?svg(icon):''}${esc(text)}</button>`;
const iconBtn = (action,title,icon,cls='',attrs='') => btn(action,'',icon,'icon '+cls,`title="${esc(title)}" aria-label="${esc(title)}" ${attrs}`);
const closeIcon = () => iconBtn('dismiss','Закрыть','x','x');
const idPattern = /^\d{6,15}$/;
const waiting = new Map();
let requestId=0, toastTimer, searchNumber=0, pageNumber=0, modalNumber=0;
function rpc(action, data={}, progress) {
  if (!host) return Promise.reject(new Error('Эта функция доступна в IPA Downloader.exe.'));
  return new Promise((resolve,reject) => {
    const id = ++requestId;
    waiting.set(id,{resolve,reject,progress});
    host.postMessage({id,action,...data});
  });
}
host?.addEventListener('message', event => {
  const {id, error, result} = event.data;
  const job = waiting.get(id);
  if (!job) return;
  if(event.data.kind==='progress'){job.progress?.(event.data);return}
  waiting.delete(id);
  if (error) job.reject(new Error(error)); else job.resolve(result);
});
function read(key,def) {
  try {return JSON.parse(localStorage.getItem('mono.'+key)) ?? def} catch {return def}
}
function save(key,val) {try{localStorage.setItem('mono.'+key,JSON.stringify(val))}catch{}}
function toast(text) {
  const n = $('#notice');
  clearTimeout(toastTimer);
  n.textContent=text; n.hidden=false;
  toastTimer=setTimeout(()=>n.hidden=true,3600);
}
function showModal(markup) {
  ++modalNumber;
  const replace=dialog.open;
  dialog.innerHTML=closeIcon()+markup;
  if(!dialog.open) dialog.showModal();
  if(replace && motion)dialog.animate([{opacity:.76,transform:'scale(.985)'},{opacity:1,transform:'none'}],{duration:210,easing:'ease-out'});
  dialog.scrollTop=0;
  if(dialog.querySelector('.badge[data-lookup]'))lookupIcons();
  (dialog.querySelector('[autofocus]') || dialog.querySelector('.primary') || dialog.querySelector('button'))?.focus({preventScroll:true});
  return modalNumber;
}
function message(title,text,buttons='') {
  return showModal(`<h2 id="dialog-title">${esc(title)}</h2><p>${esc(text)}</p><div class="actions">${buttons || btn('dismiss','Закрыть','','secondary')}</div>`);
}
function fail(err) {message('Не удалось завершить действие',err.message || String(err))}
function showLoading(title,desc='') {
  return showModal(`<h2 id="dialog-title">${esc(title)}</h2><div class="status">${svg('loader-circle')}${esc(desc || 'Подождите немного…')}</div>`);
}
const currentModal = id => id===modalNumber && dialog.open;
// Desktop transitions stay enabled even for profiles saved with the old toggle off.
const motion=!!host || !reduced.matches;
let theme=read('theme','dark')==='light'?'light':'dark';
let transition;
const animated=()=>motion;
function beginTransition(mode,change) {
  transition?.skipTransition();
  html.classList.remove('swap','fill');
  html.classList.add(mode);
  const tr=transition=document.startViewTransition(change);
  const done=()=>{if(tr===transition){html.classList.remove(mode);transition=null}};
  tr.finished.then(done,done);
  return tr;
}
function applyTheme() {
  html.dataset.theme=theme;
  if(host)host.postMessage({action:'theme',theme});
  $$('button[data-theme]').forEach(b=>b.setAttribute('aria-pressed',String(b.dataset.theme===theme)));
  if(activePage==='settings' && $('.sheet .line .caption small'))$('.sheet .line .caption small').textContent=theme==='dark'?'Тёмная тема':'Светлая тема';
  html.classList.toggle('still',!motion);
}
async function fillTheme(button) {
  if (button.dataset.theme===theme) return;
  const rect=button.getBoundingClientRect();
  const x=rect.left+rect.width/2, y=rect.top+rect.height/2;
  const radius=Math.ceil(Math.hypot(Math.max(x,innerWidth-x),Math.max(y,innerHeight-y)));
  theme=button.dataset.theme;save('theme',theme);
  if(!motion)return applyTheme();
  if(!document.startViewTransition){
    applyTheme();
    document.body.animate([{opacity:.2},{opacity:1}],{duration:420,easing:'ease-out'});
    return;
  }
  const tr=beginTransition('fill',applyTheme);
  try {
    await tr.ready;
    const r=radius*1.083;
    html.animate([{maskSize:'1px 1px',maskPosition:`${x}px ${y}px`},
      {maskSize:`${2*r}px ${2*r}px`,maskPosition:`${x-r}px ${y-r}px`}],
      {duration:820,easing:'cubic-bezier(.35,.04,.2,1)',fill:'both',pseudoElement:'::view-transition-new(root)'});
    await tr.finished;
  } catch {applyTheme()}
}
function swapPage(name){
  const change=()=>{selectPage(name);updateMenu()};
  if(!motion || name===activePage)return change();
  const order=Object.keys(pageTitles);
  const shift=order.indexOf(name)>order.indexOf(activePage)?'34px':'-34px';
  if(!document.startViewTransition || document.body.classList.contains('expanded')){
    change();
    $('#scroll').animate([{opacity:0,transform:`translateY(${shift})`},{opacity:1,transform:'none'}],{duration:420,easing:'cubic-bezier(.21,.77,.19,1)'});
    return;
  }
  html.style.setProperty('--shift',shift);
  const tr=beginTransition('swap',change);
  tr.ready.catch(()=>{});
}
function swapLayout(change) {
  if(!animated())return change();
  const rects=new Map();
  $$('.entry').forEach(el=>{
    const r=el.getBoundingClientRect();
    if(r.top<innerHeight && r.bottom>0)rects.set(el.dataset.id,r);
  });
  change();
  for(const el of $$('.entry')){
    const r=el.getBoundingClientRect(),old=rects.get(el.dataset.id);
    if(r.top>innerHeight)break;
    const x=old?old.x-r.x:0,y=old?old.y-r.y:14;
    el.animate([{transform:`translate(${x}px,${y}px)`,opacity:old ? .73 : 0},
      {transform:'translate(0,0)',opacity:1}],{duration:450,easing:'cubic-bezier(.24,.72,.2,1)'});
  }
}

// Catalog order and offline icon art are independent of the user's purchases.
const featured=[
  ['Telegram','Общение','telegram','white plane'],['Spotify','Музыка','spotify',''],['ChatGPT','Продуктивность','openai','white'],
  ['Instagram','Фото и видео','instagram',''],['YouTube','Фото и видео','youtube','white'],['Discord','Общение','discord','mid'],
  ['WhatsApp','Общение','whatsapp','mid'],['TikTok','Развлечения','tiktok',''],['Pinterest','Образ жизни','pinterest','white'],
  ['X','Новости','twitter-x',''],['Google Chrome','Утилиты','googlechrome','white'],['Twitch','Развлечения','twitch',''],
  ['Reddit','Социальные сети','reddit','white'],['Claude','Продуктивность','claude','mid'],['Shazam','Музыка','shazam',''],
  ['Facebook','Социальные сети','facebook',''],['ВКонтакте (VK)','Общение','vk','mid'],['Snapchat','Фото и видео','snapchat','white'],
  ['Google Карты','Навигация','googlemaps','white'],['Threads','Социальные сети','threads',''],['Duolingo','Образование','duolingo','mid'],
  ['Signal','Общение','signal',''],['Gmail','Почта','gmail','white'],['Perplexity','Продуктивность','perplexity',''],
  ['Google Drive','Продуктивность','googledrive','white'],['Google Gemini','Продуктивность','googlegemini',''],['Skype','Общение','skype','mid'],
  ['YouTube Music','Музыка','youtubemusic',''],['Zoom Workplace','Бизнес','zoom','white'],['Viber','Общение','viber','mid'],
  ['Dropbox','Продуктивность','dropbox',''],['Steam Mobile','Развлечения','steam',''],['Strava','Спорт','strava','white']
];
const featureFor=new Map(featured.map(([name,category,mark,tone],rank)=>[name,{category,mark,tone,rank}]));
const library = new Map();
function addApp({name,id,...rest}) {
  id=String(id);
  if(!idPattern.test(id))return;
  const prior=library.get(id);
  const item={name:name || `Приложение ${id}`,id,rank:9999,...featureFor.get(name),...prior,...rest};
  if(name && (!prior || prior.direct)) {item.name=name;item.direct=false}
  library.set(id,item);
  return item;
}
const favorites=new Map(read('favorites',[]).filter(o=>idPattern.test(o.id)).map(o=>[o.id,addApp(o)]));
let custom=[],files=[],devices=[],purchases=null,system={},remote=[],remoteStatus='',remoteBusy=false;
let activePage='catalog',sort=read('sort','featured'),view=read('view','grid'),limit=48,region=read('region','us');
if(!countryCodes.includes(region))region='us';
let chosen,chosenVersion,selectedFile,jobs=[],transfer=false;
let accountRevision=0,componentReport,componentRequest;
const sorts={featured:'По умолчанию',az:'А — Я',za:'Я — А'};
const pageTitles={catalog:'App Store',downloads:'Загрузки',favorites:'Избранное',devices:'Устройства',list:'Мой список',purchases:'Покупки iCloud',settings:'Настройки'};
const bundleIds=new Map(Object.entries(covers).filter(([,bundle])=>bundle).map(([id,bundle])=>[bundle.toLowerCase(),id]));
const phoneIcons=new Map();
const brandColors=[[/^ВК|^ВКонтакте/i,'#0077ff'],[/^Альфа/i,'#ef3124'],[/^Сбер/i,'#21a038'],[/^ВТБ/i,'#0043b2'],[/^Газпром/i,'#0079c1'],[/^(Т-Банк|Тинькофф)/i,'#ffdd2d'],[/^МТС/i,'#e90423'],[/^Яндекс/i,'#fc3f1d'],[/^S7 /i,'#83b807'],[/^Райффайзен/i,'#ffdd2d'],[/^Rutube/i,'#13141c'],[/^Microsoft/i,'#1269cc'],[/^Теле2|^Tele2/i,'#141416']];
const swatches=['#125dbb','#6c43c0','#008874','#b13a66','#bd512b','#15799c','#544bb8','#b92937'];
const coverImg=src=>`<img src="${esc(src)}" referrerpolicy="no-referrer" draggable="false" alt="">`;
document.addEventListener('error',e=>{if(e.target.matches?.('.badge img'))iconFailed(e.target)},true);
document.addEventListener('load',e=>{if(e.target.matches?.('.badge img'))e.target.classList.add('loaded')},true);
function badge(item) {
  const key=item.mark || item.name.toLowerCase().replace(/\s/g,'');
  const mark=Object.hasOwn(symbols,key) && (item.mark || ['vlc','adidas','nike','wechat','wireguard','openvpn','firefox','google','roblox','capcut','vk'].includes(key));
  const {source,lookup}=imageSource(item);
  const hue=brandColors.find(([pattern])=>pattern.test(item.name))?.[1] || swatches[Array.from(String(item.id)).reduce((v,c)=>(v*31+c.charCodeAt(0))%swatches.length,0)];
  const fallback=mark?svg(key,true):`<span class="generic-app">${svg('layout-grid')}</span>`;
  return `<span class="badge" aria-hidden="true" data-app="${esc(item.id)}" data-bundle="${esc(item.bundle)}" ${lookup?'data-lookup':''} style="--tint:${hue};color:${hue==='#ffdd2d'?'#171717':'white'}">${fallback}${source?coverImg(source):''}</span>`;
}
function entry(app) {
  const {id,name}=app, loved=favorites.has(id);
  const phone=activePage==='devices',ref=idPattern.test(id)?`ID ${id}`:id;
  const subtitle=phone?[app.offloaded?'Сгружено':'',app.installed?`Версия ${app.installed}`:app.bundle].filter(Boolean).join(' · '):activePage==='purchases' && app.date ? app.date : app.category || ref;
  const price=app.paid && !phone?`<span class="price" data-price="${esc(id)}">${esc(appPrice(app)||'Платное')}</span>`:'';
  return `<div class="entry" data-id="${esc(id)}">
    <button class="app-title" data-action="${selection?'pick':'details'}" title="${esc(name+' · '+(phone?app.bundle:ref))}">${badge(app)}
    <span class="caption"><b>${esc(name)}</b><small class="byline">${price}<span class="truncate">${esc(subtitle)}</span></small></span></button>
    <div class="aux">${subtitle!==ref?`<small>${esc(ref)}</small>`:''}</div>
    ${selection?pickButton(id,name):`${idPattern.test(id)?iconBtn('favorite',loved?'Убрать из избранного':'В избранное','heart',`aux heart ${loved?'on':''}`):''}
    ${iconBtn('details','Скачать '+name,phone&&app.offloaded||activePage==='purchases'?'cloud-download':'arrow-down-to-line','get')}`}
  </div>`;
}
function empty(icon,title,description,buttons='') {
  return `<div class="empty">${svg(icon)}<h3>${esc(title)}</h3><p>${esc(description)}</p>${buttons}</div>`;
}
function bar(title,actions='',count=null,sub=true) {
  return `<div class="bar ${sub?'subbar':''}"><h2>${esc(title)}</h2>${count!==null?`<span class="count">${count}</span>`:''}<div class="group">${actions}</div></div>`;
}
function switches() {
  return `<button type="button" data-action="sort" class="icon sort" aria-label="Сортировка" title="Сортировка · ${esc(sorts[sort])}" aria-haspopup="true">${svg('arrow-up-down')}</button>
   <div class="switch view" role="group" aria-label="Вид каталога">${iconBtn('grid','Сетка','layout-grid','','aria-pressed="'+(view==='grid')+'"')}${iconBtn('listview','Список','list','','aria-pressed="'+(view==='list')+'"')}</div>`;
}
function extractedId(text) {
  if(idPattern.test(text)) return text;
  return /^(?:https?:\/\/)?(?:apps|itunes)\.apple\.com\/[^\s?#]*?\/id(\d{6,15})(?:$|[/?#])/i.exec(text)?.[1];
}
function dataRows() {
  if(activePage==='devices')return phoneRows();
  let rows;
  if(activePage==='catalog')rows=query.value.trim()?[...remote]:chartKey===storeKey()?[...chart]:[];
  else if(activePage==='favorites')rows=[...favorites.values()].reverse();
  else rows=activePage==='list'?[...custom]:[...(purchases||[])];
  if(activePage==='list' && savedIOS)rows=rows.filter(a=>savedBuilds.has(a.id));
  if(activePage==='purchases' && purchaseQuery){
    const text=purchaseQuery.trim().toLocaleLowerCase('ru');
    rows=rows.filter(a=>a.name.toLocaleLowerCase('ru').includes(text)||a.id.includes(text)||a.date?.includes(text));
  }
  if(sort!=='featured') rows.sort((a,b)=>a.name.localeCompare(b.name,'ru',{numeric:true})*(sort==='az'?1:-1));
  return rows;
}
function renderCatalog() {
  if(activePage==='devices')return renderPhoneRows();
  if(!['catalog','list','purchases','favorites'].includes(activePage))return;
  const rows=dataRows();
  const found=!!query.value.trim();
  const main=activePage==='catalog';
  const history=activePage==='purchases';
  const busy=main && (found?remoteBusy||searchPending:chartBusy);
  const issue=main && (found?remoteStatus:chartError);
  const title=main?(found?'Результаты поиска':'Топ приложений'):history?'Мои покупки':pageTitles[activePage];
  let tools=switches();
  if(activePage==='list')tools=btn('addCustom','Добавить','plus','secondary')+tools;
  if(history)tools=iconBtn(purchases?.full?'allPurchases':'loadPurchases','Обновить покупки','refresh-cw')+switches();
  if(activePage==='list' && custom.length)tools=iconBtn('customVersions','Версии из списка для iOS','history')+tools;
  if(rows.length || selection)tools=(selection?'':selectButton())+tools;
  if(main)tools=storeControls(found)+tools;
  let markup=bar(title,tools,busy&&!rows.length?null:rows.length,!main);
  if(activePage==='list' && savedIOS)markup+=`<div class="status">Сборки для iOS ${esc(savedIOS)} ${btn('clearIOS','Все версии','x','ghost')}</div>`;
  if(history)markup+=`<div class="phone-tools history-tools"><label class="field">${svg('search')}<input id="purchase-query" value="${esc(purchaseQuery)}" autocomplete="off" placeholder="Поиск по покупкам" aria-label="Поиск по покупкам"></label>
    <div class="segments" role="group" aria-label="Период покупок">${btn('loadPurchases','90 дней','','',`aria-pressed="${!purchases?.full}"`)}${btn('allPurchases','Все годы','','',`aria-pressed="${!!purchases?.full}"`)}</div></div>`;
  if(busy)markup+=`<div class="status">${svg('loader-circle')}${found?'Поиск в App Store…':'Загружаем чарт App Store…'}</div>`;
  if(!rows.length) {
    if(main && !busy)markup+=issue?empty('globe','App Store недоступен',issue,btn('reloadStore','Повторить','refresh-cw','primary')):empty('search','Ничего не найдено',`В регионе «${regionName(region)}» нет совпадений. Ранее полученные приложения ищите в покупках.`,btn('purchases','Покупки iCloud','cloud-download','secondary'));
    if(activePage==='favorites') markup+=empty('heart','Сохраните нужные приложения','Откройте приложение в каталоге и нажмите на сердце.',btn('catalog','Открыть каталог','layout-grid','primary'));
    if(activePage==='list')markup+=empty('list','Соберите свой список','Вставьте ссылку из App Store или добавьте приложение из каталога.',btn('addCustom','Добавить приложение','plus','primary'));
    if(history)markup+=empty('history',purchaseQuery?'Ничего не найдено':'Покупок за этот период нет',purchases?.full?'Проверьте выбранный аккаунт и запрос.':'Выберите «Все годы», чтобы найти более ранние покупки.');
  } else {
    markup+=`<div class="rows ${view==='list'?'list':''}">${rows.slice(0,limit).map(entry).join('')}</div>`;
    if(rows.length>limit)markup+=btn('more','Показать ещё','chevron-down','secondary more');
  }
  const editing=history && document.activeElement?.id==='purchase-query',caret=editing?document.activeElement.selectionStart:0;
  content.innerHTML=markup;
  if(history){
    const input=$('#purchase-query');
    input.oninput=()=>{purchaseQuery=input.value;limit=48;renderCatalog()};
    if(editing){input.focus({preventScroll:true});input.setSelectionRange(caret,caret)}
  }
  lookupIcons();
  paintSelection();
}
function resetQuery() {
  clearTimeout(searchDelay);searchPending=false;
  ++searchNumber;remote=[];remoteStatus='';remoteBusy=false;limit=48;
  $('#search kbd').hidden=!!query.value;
  $('[data-action=clear]').hidden=!query.value;
}
async function searchStore(openResult=true) {
  clearTimeout(searchDelay);searchPending=false;
  const term=query.value.trim();
  if(!term) {query.focus();return loadChart(true)}
  if(!host){
    const app=dataRows()[0];
    if(app) return details(app);
    return toast('Онлайн-поиск доступен в IPA Downloader.exe');
  }
  const id=extractedId(term);
  if(term.includes('://') && !id){remoteStatus='Нужна ссылка App Store с ID приложения.';return renderCatalog()}
  const token=++searchNumber;
  remoteBusy=true;remoteStatus='';renderCatalog();
  try {
    const result=await rpc('search',{term:id || term, region});
    if(token!==searchNumber) return;
    remote=storeRows(result);
    if(openResult && id && remote.length && !dialog.open && !selection)details(remote[0]);
  }catch(e){if(token===searchNumber)remoteStatus=e.message}
  finally{if(token===searchNumber){remoteBusy=false;renderCatalog()}}
}
function updateRail(){
  $('#fav-count').textContent=favorites.size||'';
  const current=jobs.find(job=>job.state==='running');
  $('#file-count').textContent=current?.progress?.percent>=0?current.progress.percent+'%':files.length+jobs.filter(j=>j.state==='queued'||j.state==='running').length||'';
  $('#who').textContent=system.signed?system.email||'Вход выполнен':system.checking?'Проверка…':'Войти';
  $('.account').disabled=!!system.checking;
  const selected=$(`nav [data-page="${activePage}"]`);
  $('.marker').style.opacity=selected?'1':'0';
  if(selected)$('.marker').style.transform=`translateY(${selected.offsetTop}px)`;
}
function selectPage(name) {
  if(name!==activePage)$('#notice').hidden=true;
  clearSelection();purchaseQuery='';savedIOS=null;savedBuilds.clear();
  ++phoneRevision;phone=null;
  activePage=name; ++pageNumber; popup.hidden=true;
  document.body.classList.remove('expanded');
  if(dialog.open)dialog.close();
  query.value='';resetQuery();
  $('h1').textContent=pageTitles[name];
  $$('[data-page]').forEach(b=>{const on=b.dataset.page===name;b.classList.toggle('active',on);if(on)b.setAttribute('aria-current','page');else b.removeAttribute('aria-current')});
  $('#hero').hidden=name!=='catalog';
  $('#scroll').scrollTop=0;updateRail();
  if(name==='settings') settings();
  else if(name==='catalog'){renderCatalog();loadChart()}
  else if(name==='downloads') {showFiles();if(host)refreshFiles().catch(fail)}
  else if(name==='devices') loadDevices();
  else if(name==='purchases' && !purchases) purchaseIntro();
  else {
    renderCatalog();
    if(name==='favorites' && host)loadPrices([...favorites.values()],region);
  }
}
function favorite(app) {
  if(favorites.has(app.id))favorites.delete(app.id);else {
    if(!library.has(app.id))addApp({id:app.id,name:app.name,bundle:app.bundle});
    favorites.set(app.id,app);
  }
  save('favorites',[...favorites.values()].map(({id,name,category,mark,tone,bundle,art,paid})=>({id,name,category,mark,tone,bundle,art,paid})));
  updateRail();renderCatalog();
  if(dialog.open)details(app,chosenVersion);
  const heart=dialog.open?$('dialog .heart'):$(`[data-id="${CSS.escape(app.id)}"] .heart`);
  if(motion)heart?.querySelector('svg')?.animate([{transform:'scale(.72)'},{transform:'scale(1.27)'},{transform:'scale(1)'}],{duration:370,easing:'ease-out'});
}
function details(app,version=null) {
  chosen=app;chosenVersion=version;
  const numeric=idPattern.test(app.id),onPhone=Object.hasOwn(app,'installed');
  const loved=favorites.has(app.id),inList=custom.some(item=>item.id===app.id);
  const opt=(action,label,icon,value)=>`<button type="button" class="option" data-action="${action}"><span>${svg(icon)}${esc(label)}</span><span><span ${action==='openStore'&&app.paid?`class="price" data-price="${esc(app.id)}"`:''}>${esc(value)}</span>${svg('chevron-right')}</span></button>`;
  const extra=onPhone?[app.offloaded?'Сгружено':'На устройстве',app.installed].filter(Boolean).join(' · '):[app.category,app.version?'Версия '+app.version:null,app.min?'iOS '+app.min+'+':null].filter(Boolean).join(' · ');
  showModal(`<div class="info-text">${badge(app)}<div class="caption"><h2 id="dialog-title">${esc(app.name)}</h2><small title="${esc(app.bundle||app.id)}">${numeric?'ID ':''}${esc(app.id)}</small></div></div>
    ${extra?`<div class="detail">${esc(extra)}</div>`:''}
    ${opt('versions',onPhone?'Версия для загрузки':'Версия','history',version?.name || 'Последняя')}
    ${numeric?opt('custom',inList?'Убрать из моего списка':'В мой список',inList?'minus':'plus','')+opt('openStore','Открыть в App Store','external-link',appPrice(app)):opt('resolveBundle','Найти в App Store','search','')}
    <p class="dialog-note">${onPhone?'IPA загружается из App Store. Версия может отличаться от установленной.':app.paid?'Для загрузки войдите в аккаунт Apple, с которого купили приложение.':system.signed?'Файл будет сохранён в папку Apps.':'Для загрузки потребуется вход в аккаунт Apple.'}</p>
    <div class="actions">${numeric?iconBtn('favorite',loved?'Убрать из избранного':'В избранное','heart',`heart ${loved?'on':''}`):''}
    ${app.paid||app.purchase?'':btn('purchase','Получить','','secondary')}${btn('download','Скачать IPA','download','primary')}</div>`);
  lookupIcons();
}
function setAccount(result) {
  ++accountRevision;
  Object.assign(system,{signed:false,email:'',storefront:'',checking:false,accounts:[]},result);
  purchases=null;purchaseQuery='';clearSelection();updateRail();
  if(activePage==='purchases')purchaseIntro();
  else if(activePage==='catalog'||activePage==='list'||activePage==='favorites'||phone)renderCatalog();
}
async function refreshAccount(){
  const revision=++accountRevision;
  system.checking=true;updateRail();
  try {
    const result=await rpc('accountInfo');
    if(revision===accountRevision)setAccount(result);
  }catch(e){if(revision===accountRevision){setAccount({});toast(e.message)}}
}
const appleHeader=(title,subtitle)=>`<div class="apple-heading"><span>${svg('apple',true)}</span><div><h2 id="dialog-title">${esc(title)}</h2><p>${esc(subtitle)}</p></div></div>`;
function account(fromDetails=false) {
  if(!host)return message('Аккаунт Apple','Откройте IPA Downloader.exe, чтобы войти в аккаунт.');
  if(system.checking)return toast('Проверяем аккаунт Apple…');
  if(transfer||batchBusy)return message('Идёт операция','Дождитесь завершения очереди, чтобы сменить аккаунт.');
  if(!system.signed)return loginForm(fromDetails);
  showModal(appleHeader('Аккаунты Apple','Выберите аккаунт для покупок и загрузок.')+
    `<div class="profiles">${system.accounts.map(a=>`<button class="profile" data-action="switchAccount" data-profile="${esc(a.key)}" aria-pressed="${a.key===system.key}">${svg('user-round')}<span class="caption"><b>${esc(a.email)}</b><small>${esc([a.storefront,a.key===system.key?'Текущий аккаунт':''].filter(Boolean).join(' · '))}</small></span>${svg(a.key===system.key?'check':'chevron-right')}</button>`).join('')}</div>`+
    `<div class="actions">${btn('logout','Выйти','','ghost')}${btn('addAccount','Добавить аккаунт','plus','primary')}</div>`);
}
function loginForm(fromDetails,email='',codeStep=false,error=''){
  const title=codeStep?'Код подтверждения':system.signed?'Добавить аккаунт':'Аккаунт Apple';
  const subtitle=codeStep?'Введите 6 цифр с устройства Apple.':fromDetails?`Войдите для работы с «${chosen.name}».`:'Войдите для загрузки из App Store.';
  const inputs=codeStep?
    `<input class="input code" id="apple-code" aria-label="Код подтверждения" inputmode="numeric" pattern="[0-9]{6}" maxlength="6" autocomplete="one-time-code" required autofocus placeholder="000000">`:
    `<label>Электронная почта<input class="input" type="email" id="apple-email" maxlength="254" value="${esc(email)}" placeholder="name@example.com" spellcheck="false" autocomplete="off" required ${email?'':'autofocus'}></label>
     <label>Пароль аккаунта Apple<input class="input" type="password" id="apple-password" maxlength="256" autocomplete="off" required ${email?'autofocus':''}></label>
     <p id="email-hint" hidden>Для адреса Gmail используйте пароль аккаунта Apple. Пароль Google здесь не нужен.</p>`;
  const token=showModal(appleHeader(title,subtitle)+`<form id="apple-form" autocomplete="off">${inputs}
    <p role="alert" class="auth-error" ${error?'':'hidden'}>${esc(error)}</p>
    <div class="actions">${btn('dismiss','Отмена','','ghost')}<button type="submit" class="primary">${codeStep?'Подтвердить':'Войти'}${svg('arrow-right')}</button></div></form>`);
  const form=$('#apple-form'),submit=form.querySelector('[type=submit]');
  if(codeStep){
    form.dataset.pending='true';
    const code=$('#apple-code');
    code.oninput=()=>code.value=code.value.replace(/\D/g,'').slice(0,6);
    code.onpaste=e=>{
      const digits=e.clipboardData.getData('text/plain').replace(/[\s-]/g,'');
      if(/^\d{6}$/.test(digits)){e.preventDefault();code.value=digits}
    };
  }else{
    const input=$('#apple-email');
    input.oninput=()=>{
      const cleaned=input.value.replace(/[\u200B-\u200F\u202A-\u202E\u2060\u2066-\u2069\uFEFF]/g,'').trim().replace(/^mailto:/i,'');
      if(input.value!==cleaned)input.value=cleaned;
      $('#email-hint').hidden=!/@(?:gmail|googlemail)\.com$/i.test(cleaned);
    };
    input.oninput();
  }
  form.onsubmit=async e=>{
    e.preventDefault();
    if(submit.disabled)return;
    const address=codeStep?email:$('#apple-email').value.trim();
    const value=codeStep?$('#apple-code'):$('#apple-password');
    form.dataset.pending='true';submit.disabled=true;
    submit.innerHTML=svg('loader-circle')+'Проверяем…';
    form.querySelector('.auth-error').hidden=true;
    const task=codeStep?rpc('verifyCode',{code:value.value}):rpc('signin',{email:address,secret:value.value});
    value.value='';form.querySelectorAll('input').forEach(input=>input.disabled=true);
    try {
      const result=await task;
      if(!currentModal(token))return;
      delete form.dataset.pending;
      if(result.needsCode)return loginForm(fromDetails,address,true);
      if(!result.signed)throw new Error('Не удалось подтвердить вход. Проверьте данные аккаунта.');
      setAccount(result);
      if(fromDetails)details(chosen,chosenVersion);
      else {dialog.close();toast('Вход в аккаунт Apple выполнен')}
    }catch(err){if(currentModal(token))loginForm(fromDetails,address,false,err.message)}
  };
}
dialog.addEventListener('close',()=>{
  if(dialog.open)return;
  lookupIcons();
  if(menuSession){rpc('menuClose').catch(e=>toast(e.message));return}
  const form=$('#apple-form');
  if(!form)return;
  const pending=form.dataset.pending;
  dialog.replaceChildren();
  if(pending)rpc('cancelSignIn').then(refreshAccount).catch(e=>toast(e.message));
});
async function logout(){
  const token=showLoading('Выход из аккаунта Apple');
  setAccount(await rpc('logout'));
  if(currentModal(token))dialog.close();
  toast('Вы вышли из аккаунта Apple');
}
async function versions() {
  if(!system.signed)return account(true);
  const token=showLoading('Доступные версии');
  const list=await rpc('versions',{appId:chosen.id});
  if(!currentModal(token))return;
  showModal(`<h2 id="dialog-title">Выберите версию</h2><p>Нажмите на ID сборки, чтобы посмотреть её версию и требования к iOS.</p>
    <div class="version-list">${btn('latest','Последняя версия','download','secondary')}${list.map(id=>btn('build','ID '+id,'chevron-right','','data-version="'+esc(id)+'"')).join('')}</div>`);
}
async function buildDetails(id){
  const token=showLoading('Сведения о версии');
  const info=await rpc('build',{appId:chosen.id,version:id});
  if(!currentModal(token))return;
  chosenVersion={id,name:info.name||'ID '+id};
  message('Версия '+chosenVersion.name,[chosen.name,'ID '+id,info.min?'iOS '+info.min+'+':'',info.date].filter(Boolean).join(' · '),btn('versions','Назад','','ghost')+btn('confirmVersion','Выбрать','check','primary'));
}
async function claim() {
  const app=chosen,token=showLoading('Получение приложения');
  await rpc('purchase',{appId:app.id,name:app.name});purchases=null;
  if(currentModal(token))details(app);
  toast('Приложение добавлено в покупки');
}
async function setCustom(app,remove=false) {
  if(host)custom=(await rpc('custom',{appId:app.id,name:app.name,remove})).map(addApp).filter(Boolean);
  else {custom=custom.filter(a=>a.id!==app.id);if(!remove)custom.unshift(app);save('custom',custom)}
  dialog.close();renderCatalog();toast(remove?'Убрано из списка':'Добавлено в мой список');
}
function addCustom() {
  showModal(`<h2 id="dialog-title">Добавить в мой список</h2><form id="custom-form">
    <label>Ссылка App Store или ID<input class="input" id="custom-id" required autofocus maxlength="180" placeholder="686449807"></label>
    <label>Название<input class="input" id="custom-name" required maxlength="110" placeholder="Telegram"></label>
    <div class="actions">${btn('dismiss','Отмена','','ghost')}<button class="primary">Добавить</button></div></form>`);
  const idInput=$('#custom-id'),nameInput=$('#custom-name');
  idInput.oninput=()=>{const id=extractedId(idInput.value.trim());idInput.setCustomValidity(id?'':'Укажите ID или ссылку App Store');if(library.has(id))nameInput.value=library.get(id).name};
  nameInput.oninput=()=>nameInput.setCustomValidity(nameInput.value.trim()?'':'Введите название');
  $('#custom-form').onsubmit=e=>{e.preventDefault();const id=extractedId(idInput.value.trim());if(id)setCustom(addApp({id,name:nameInput.value.trim()})).catch(fail)};
}
function purchaseIntro() {
  const periods=`<div class="periods">${btn('loadPurchases','За 90 дней','refresh-cw','primary')}${btn('allPurchases','Все годы','history')}</div>`;
  content.innerHTML=empty('cloud-download','Покупки iCloud','Здесь собраны приложения, которые вы получали с выбранным аккаунтом Apple, включая старые покупки.',system.signed?periods:btn('account','Войти в Apple','log-in','primary'));
}
async function getPurchases(full=false) {
  if(!system.signed)return account();
  clearSelection();limit=48;
  const token=pageNumber,revision=accountRevision;
  content.innerHTML=empty('loader-circle','Загружаем покупки',full?'Получение полной истории может занять несколько минут.':'За последние 90 дней.');
  try {
    const data=await rpc('purchases',{full});
    if(revision!==accountRevision)return;
    const rows=data.filter(a=>idPattern.test(a.id)).map(a=>({...a,id:String(a.id),name:a.name||`ID ${a.id}`,purchase:true}));
    purchases=[...new Map(rows.map(a=>[a.id,a])).values()];purchases.full=full;
    if(pageNumber===token)renderCatalog();
  }catch(e){if(pageNumber===token){purchaseIntro();fail(e)}}
}
function line(icon,title,description,actions='') {
  return `<div class="line"><div class="info-text">${svg(icon)}<span class="caption"><b title="${esc(title)}">${esc(title)}</b><small>${esc(description)}</small></span></div>${actions}</div>`;
}
function formatSize(n) {
  if(n<1024)return n+' Б';
  const i=Math.min(4,Math.floor(Math.log(n)/Math.log(1024)));
  return (n/1024**i).toLocaleString('ru',{maximumFractionDigits:1})+' '+['Б','КБ','МБ','ГБ','ТБ'][i];
}
function jobRow(job,index){
  const attrs=`data-job="${index}"`,version=(job.version?.name?` · ${job.version.name}`:'')+(job.owner?` · ${job.owner}`:'');
  const running=job.state==='running',retry=job.state==='error'||job.state==='cancelled';
  let controls=retry?btn('again','Повторить','rotate-cw','secondary',attrs):'';
  controls+=running?iconBtn('cancelDownload','Отменить загрузку','x','',attrs+(job.cancelling?' disabled':'')):iconBtn('removeJob','Убрать из очереди','x','',attrs);
  return `<div class="line transfer ${running?'current':''}">${badge(job.app)}<div class="caption">
    <div class="file-title"><b>${esc(job.app.name+version)}</b>${running?'<strong id="percent"></strong>':''}</div>
    ${running?`<div class="track" role="progressbar" aria-label="Загрузка ${esc(job.app.name)}"><div></div></div><small id="received"></small>`:
      `<small>${esc(job.error||(retry?'Загрузка отменена':'В очереди'))}</small>`}</div>${controls}</div>`;
}
function paintProgress(job){
  if(job.state!=='running')return;
  const {percent=-1,bytes=0,total=0,speed=0,estimated=false}=job.progress||{};
  $('#file-count').textContent=percent>=0?percent+'%':'…';
  const track=$('.current .track');
  if(!track)return;
  $('#percent').textContent=percent>=0?percent+'%':'';
  if(percent>=0)track.setAttribute('aria-valuenow',percent);else track.removeAttribute('aria-valuenow');
  track.style.setProperty('--portion',Math.max(0,percent)/100);
  const size=(estimated?'≈ ':'')+formatSize(bytes)+(total?' из '+formatSize(total):'');
  const rate=speed>0?' · '+formatSize(speed)+'/с':'';
  $('#received').textContent=job.cancelling?'Отменяем загрузку…':percent===100?'Сохраняем файл…':bytes||percent>=0?size+rate:'Подключаемся к App Store…';
}
function showFiles(){
  if(activePage!=='downloads') return;
  const actions=iconBtn('refreshFiles','Обновить','refresh-cw')+btn('folder','Папка Apps','folder-open')+btn('import','Добавить IPA','plus','primary');
  const tools=files.length?`<div class="file-tools">${btn('compatibility','Проверить iOS','circle-check','ghost')}${selection?'':selectButton()}</div>`:'';
  content.innerHTML=(jobs.length?bar('Очередь',actions,jobs.length)+jobs.map(jobRow).join(''):'')+
    (files.length||!jobs.length?bar('Файлы IPA',jobs.length?'':actions,files.length,!jobs.length)+tools:'')+
    files.map((file,index)=>line('file-box',file.name,formatSize(file.size)+' · '+file.date,
      iconBtn('metadata','Сведения о файле','info','',`data-file="${index}"`)+(selection?pickButton(file.name,file.name):btn('chooseDevice','Установить','smartphone','secondary',`data-file="${index}"`)))).join('')+
    (!files.length&&!jobs.length?empty('folder-down','Здесь появятся файлы IPA','Загрузите приложение из каталога или добавьте готовый файл с компьютера.',btn('catalog','Перейти в каталог','layout-grid','primary')):'');
  jobs.forEach(paintProgress);paintSelection();lookupIcons();
}
let filesRevision=0;
async function refreshFiles() {
  const revision=++filesRevision,result=await rpc('files');
  if(revision!==filesRevision)return;
  files=result.files;Object.assign(system,result);
  if(activePage==='downloads' && selection)for(const key of selection.keys())if(!files.some(f=>f.name===key))selection.delete(key);
  updateRail();showFiles();
}
async function startQueue() {
  if(transfer)return;
  transfer=true;
  try {
    let job;
    while((job=jobs.find(j=>j.state==='queued'))) {
      job.state='running';job.progress=null;job.cancelling=false;showFiles();
      try {
        const task=rpc('download',{appId:job.app.id,profile:job.profile,version:job.version?.id || ''},progress=>{job.progress=progress;paintProgress(job)});
        job.target=requestId;
        const result=await task;
        if(result.cancelled)job.state='cancelled';
        else {
          jobs=jobs.filter(j=>j!==job);
          await refreshFiles().catch(e=>toast(e.message));toast('Файл сохранён в Apps · '+result.name);
        }
      }catch(e){job.state='error';job.error=e.message;if(activePage!=='downloads')toast(job.app.name+' · '+e.message)}
      showFiles();updateRail();
    }
  } finally {transfer=false}
}
async function cancelDownload(job){
  if(job.state!=='running'||job.cancelling)return;
  job.cancelling=true;showFiles();
  try{await rpc('cancelDownload',{target:job.target})}
  catch(e){job.cancelling=false;showFiles();throw e}
}
function enqueue(app,version,profile=system.key){
  const existing=jobs.find(j=>j.app.id===app.id && j.version?.id===version?.id && j.profile===profile);
  if(existing){
    if(existing.state==='error'||existing.state==='cancelled'){existing.state='queued';existing.error='';return true}
    return false;
  }
  const owner=system.accounts.length>1?system.accounts.find(a=>a.key===profile)?.email:'';
  jobs.push({app,version,profile,owner,state:'queued'});return true;
}
function download(){
  if(!system.signed)return account(true);
  if(!enqueue(chosen,chosenVersion))toast('Приложение уже в списке загрузок');
  selectPage('downloads');startQueue();
}
async function metadata(file) {
  const token=showLoading('Сведения о файле');
  const m=await rpc('metadata',{file:file.name});
  if(!currentModal(token))return;
  selectedFile=file;
  const desc=[m.version && 'Версия '+m.version,m.min && `Требуется ${m.platform || 'iOS'} ${m.min} или новее`,formatSize(file.size)].filter(Boolean).join(' · ');
  showModal(`<h2 id="dialog-title">${esc(m.name||file.name)}</h2><p>${esc(desc)}</p><p class="dialog-note">${esc(file.name)}</p><div class="actions">${btn('folder','Папка Apps','folder-open')}${btn('chooseDevice','Установить','smartphone','primary')}</div>`);
}
function connectionHelp(){return 'Подключите iPhone или iPad по USB, разблокируйте его и подтвердите доверие компьютеру. В Windows нужен драйвер из Apple Devices или iTunes.'}
async function loadDevices(install=false) {
  const page=pageNumber;
  if(!install){++phoneRevision;phone=null;clearSelection()}
  const token=install?showLoading('Поиск устройств'):null;
  if(!install)content.innerHTML=empty('loader-circle','Поиск устройств','Проверяем USB и Wi-Fi…');
  try {
    const found=await rpc('devices');
    if(page!==pageNumber || (install && !currentModal(token)))return;
    devices=found;
    if(install){
      const rows=devices.map((d,i)=>line('smartphone',d.name,`${d.connection} · iOS ${d.os}`,btn('install','Выбрать','','secondary',`data-device="${i}"`))).join('');
      if(!found.length)message('Устройства не найдены',connectionHelp(),btn('chooseDevice','Повторить','refresh-cw','primary'));
      else showModal(`<h2 id="dialog-title">Установить на устройство</h2><p>${esc(selectedFile.name)}</p>${rows}`);
    }else displayDevices();
  }catch(e){if(install)throw e;if(page===pageNumber)content.innerHTML=empty('smartphone','Поиск недоступен',e.message,btn('devices','Повторить','refresh-cw','primary'))}
}
async function installFile(index) {
  const file=selectedFile.name,d=devices[index];
  const token=showLoading('Установка приложения',`${file} на ${d.name}`);
  await rpc('install',{file,device:d.id});
  if(currentModal(token))dialog.close();toast('Установка завершена');
}
function componentRows(c){
  if(!c)return `<div class="status">${componentRequest?svg('loader-circle')+'Проверяем компоненты…':'Не удалось проверить компоненты. Попробуйте ещё раз.'}</div>`;
  const check=(ok,title,desc,actions='')=>line(ok?'circle-check':'circle-alert',title,desc,actions);
  const driver={running:'Служба Apple Mobile Device работает.',stopped:'Запустите службу Apple Mobile Device в Windows.',missing:'Установите Apple Devices для подключения по USB.',unknown:'Не удалось проверить службу Apple Mobile Device.'};
  return check(!!c.runtime,'WebView2',c.runtime||'Установите Microsoft Edge WebView2 Runtime.')+
    check(c.psOK,'Windows PowerShell',c.psOK?c.ps:'Требуется Windows PowerShell 5.1.')+
    check(c.tools&&c.ipa,'IPA Downloader и ipatool',c.tools&&c.ipa?'Файлы программы на месте.':'Перезапустите приложение, чтобы восстановить файлы.')+
    check(c.terminal,'Вход в аккаунт Apple',c.terminal?'Встроенный вход поддерживается.':'Требуется Windows 10 версии 1809 или новее.')+
    check(c.writable,'Папка Apps',c.writable?'Можно сохранять файлы.':'Проверьте права на запись в папку загрузок.')+
    check(!c.missing.length,'Утилиты для iPhone и iPad',c.missing.length?'Отсутствуют '+c.missing.join(', '):'Файлы для установки IPA на месте.')+
    check(c.driver==='running','Драйвер Apple',driver[c.driver],c.driver==='missing'?btn('appleDevices','Установить','external-link'):'')+
    `<details class="bonjour-help"><summary>Windows сообщает о блокировке mdnsNSP.dll</summary><p>Этот модуль входит в Bonjour от Apple. Для входа в Apple Account и поиска приложений Bonjour не нужен. Обновите программы Apple через Microsoft Store или Apple Software Update. Если сообщение повторяется, обратитесь в поддержку Apple.</p></details>`;
}
async function checkComponents(){
  if(!host||componentRequest)return;
  componentRequest=rpc('components');
  renderComponents();
  try{componentReport=await componentRequest}
  catch(e){componentReport=null;toast(e.message)}
  finally{componentRequest=null;renderComponents()}
}
function renderComponents(){
  const target=$('#components');
  if(!target)return;
  if(!host){target.textContent='Проверка доступна в IPA Downloader.exe.';return}
  const c=componentReport;
  const main=c?.runtime && c.psOK && c.ipa && c.tools && c.writable && c.terminal;
  const status=!c?'Проверка недоступна':!main?'Требуется проверка компонентов':c.missing.length||c.driver!=='running'?'Для установки на устройство нужна настройка':'Все компоненты доступны';
  target.innerHTML=line(componentRequest?'loader-circle':main&&!c.missing.length&&c.driver==='running'?'circle-check':'circle-alert',componentRequest?'Проверяем компоненты…':status,
    'Вход, загрузка и установка на устройство',!c&&!componentRequest?btn('recheck','Повторить','refresh-cw'):btn('components','Подробнее','chevron-right','secondary',componentRequest?'disabled':''));
  if(dialog.open&&$('#component-list')){
    $('#component-list').innerHTML=componentRows(componentRequest?null:c);
    $('dialog [data-action=recheck]').disabled=!!componentRequest;
  }
}
function components(){
  showModal(`<h2 id="dialog-title">Компоненты</h2><div id="component-list">${componentRows(componentReport)}</div>
    <div class="actions">${btn('recheck','Проверить снова','refresh-cw')}${btn('dismiss','Готово','','primary')}</div>`);
}
let checkingUpdates=false,updateError='';
function renderUpdates(){
  const target=$('#updates'),v=system.versions;
  if(!target || !v)return;
  const date=v.last?new Date(v.last).toLocaleString('ru-RU',{day:'numeric',month:'long',hour:'2-digit',minute:'2-digit'}):'';
  const status=v.pending?`Версия ${v.pending} установится при следующем запуске.`:checkingUpdates?'Проверяем обновления на GitHub…':updateError || (date?`Последняя проверка ${date}`:'Автоматическая проверка при запуске.');
  const button=btn('updates',checkingUpdates?'Проверяем…':'Проверить',checkingUpdates?'loader-circle':'refresh-cw','secondary',checkingUpdates?'disabled':'');
  target.innerHTML=line('package-open',`IPA Downloader ${v.engine} · ipatool ${v.tool}`,status,button);
}
async function checkUpdates(manual=false){
  if(!host || checkingUpdates)return;
  checkingUpdates=true;updateError='';renderUpdates();
  try{
    const info=await rpc('updates',{full:manual});
    system.versions=info;
    if(info.pending)toast(`IPA Downloader ${info.pending} готов к установке при следующем запуске`);
    else if(manual)toast('Установлена последняя версия IPA Downloader');
  }catch(e){updateError=e.message;if(manual)toast(updateError)}
  finally{checkingUpdates=false;renderUpdates()}
}
function settings(){
  const select=`<button type="button" class="secondary" id="region" data-action="region" aria-haspopup="dialog"><small>${region.toUpperCase()}</small><span class="truncate">${esc(regionName(region))}</span>${svg('chevrons-up-down')}</button>`;
  content.innerHTML=`<div class="sheet"><h2 class="section-title">Интерфейс</h2>`+
    line('sun','Оформление',theme==='light'?'Светлая тема':'Тёмная тема',$('#themes').outerHTML.replace('id="themes"',''))+
    line('globe','Регион App Store','Используется для чартов и поиска.',select)+
    line('layout-grid','Архив иконок','Если Apple не нашла значок, искать его в Sensor Tower по ID приложения.',btn('archiveIcons',archiveEnabled?'Включён':'Выключен','','secondary',`aria-pressed="${archiveEnabled}"`))+
    `<div class="release-heading"><h2 class="section-title">IPA Downloader Mono ${esc(system.versions?.mono)}</h2>${host?btn('releases','Релизы','external-link','ghost'):''}</div><div id="updates" role="status"></div>`+
    `<h2 class="section-title">Компоненты</h2><div id="components"></div>`+
    `<h2 class="section-title">Файлы и данные</h2>`+
    line('folder','Папка загрузок',system.apps || 'Apps',btn('folder','Открыть','folder-open'))+
    line('hard-drive','Данные приложения',system.data || 'Настройки и избранное',btn('data','Открыть','folder-open'))+
    line('terminal','Встроенное меню','Все команды исходной программы в этом окне.',btn('console','Открыть','chevron-right'))+
    line('book-open','Компоненты и лицензии','IPA Downloader, WebView2, Inter, Lucide, Simple Icons и xterm.js.',btn('notices','Открыть','folder-open'))+'</div>';
  renderUpdates();renderComponents();checkComponents();
}
async function sync(){
  if(!host){custom=read('custom',[]).map(addApp).filter(Boolean);return}
  const first=!system.versions;
  const data=await rpc('init');system=data;files=data.files;
  if(first)checkUpdates();
  refreshAccount();
  custom=data.custom.map(addApp).filter(Boolean);updateRail();
  if(activePage==='catalog'||activePage==='list')renderCatalog();
  else if(activePage==='settings')settings();
  else if(activePage==='downloads')showFiles();
}
function sortMenu(button) {
  const rect=button.getBoundingClientRect();
  popup.innerHTML=Object.entries(sorts).map(([key,title])=>btn('order',title,sort===key?'check':'','',`data-sort="${key}"`)).join('');
  popup.hidden=false;
  popup.style.left=Math.max(8,rect.right-popup.offsetWidth)+'px';
  popup.style.top=(rect.bottom+popup.offsetHeight+12>innerHeight?rect.top-popup.offsetHeight-6:rect.bottom+6)+'px';
  popup.querySelector('button')?.focus();
}
function updateMenu(){
  const collapsed=narrow.matches?!document.body.classList.contains('expanded'):document.body.classList.contains('slim');
  const b=$('.nav-toggle');b.title=collapsed?'Показать меню':'Свернуть меню';b.setAttribute('aria-label',b.title);b.setAttribute('aria-expanded',String(!collapsed));
  updateRail();
}
async function act(button) {
  const {action,file,job,device}=button.dataset;
  const id=button.closest('[data-id]')?.dataset.id;
  const currentApp=()=>dataRows().find(app=>app.id===id);
  switch(action) {
    case 'sidebar':
      if(narrow.matches) document.body.classList.toggle('expanded');
      else save('slim',document.body.classList.toggle('slim'));
      updateMenu();break;
    case 'min':case 'max':case 'close':case 'folder':case 'data':case 'notices':case 'appleDevices':case 'releases':await rpc(action);break;
    case 'updates':await checkUpdates(true);break;
    case 'components':components();break;
    case 'recheck':await checkComponents();break;
    case 'console':await openConsole();break;
    case 'region':chooseRegion();break;
    case 'setRegion':changeRegion(button.dataset.region);break;
    case 'archiveIcons':
      archiveEnabled=!archiveEnabled;save('archiveIcons',archiveEnabled);
      button.setAttribute('aria-pressed',String(archiveEnabled));button.textContent=archiveEnabled?'Включён':'Выключен';
      retryIcons();break;
    case 'chartType':if(chartPaid!==(button.dataset.paid==='1')){chartPaid=button.dataset.paid==='1';clearSelection();limit=48;await loadChart()}break;
    case 'reloadStore':retryIcons();if(query.value.trim())await searchStore(false);else await loadChart(true);break;
    case 'phone':await openPhone(devices[device]);break;
    case 'refreshPhone':phoneIcons.clear();phoneArtById.clear();retryIcons();await openPhone(phone.device);break;
    case 'backDevices':clearSelection();phone=null;++phoneRevision;displayDevices();break;
    case 'phoneFilter':phone.filter=button.dataset.filter;limit=48;$$('[data-filter]').forEach(b=>b.setAttribute('aria-pressed',String(b===button)));renderPhoneRows();break;
    case 'resolveBundle':{
      const app=chosen,token=showLoading('Поиск по Bundle ID');
      const matches=await rpc('search',{term:app.bundle,region,full:true});if(!currentModal(token))break;
      const match=matches.find(x=>x.bundle?.toLowerCase()===app.bundle.toLowerCase());
      if(match){addApp(match);details({...app,id:match.id,art:match.art})}
      else message('Нет в выбранном регионе','Можно попробовать загрузку по Bundle ID, если приложение есть в покупках.',btn('backDetails','Вернуться','arrow-left','primary'));
      break;
    }
    case 'backDetails':details(chosen,chosenVersion);break;
    case 'select':selection=new Map();redraw();break;
    case 'cancelSelect':clearSelection();redraw();break;
    case 'pick':pick(button.dataset.key??id);break;
    case 'pickAll':pickAll();break;
    case 'customVersions':await chooseIOS();break;
    case 'clearIOS':savedIOS=null;savedBuilds.clear();clearSelection();renderCatalog();break;
    case 'batchDownload':case 'batchPurchase':reviewBatch(action==='batchPurchase');break;
    case 'batchVersion':await batchVersion(Number(button.dataset.index));break;
    case 'confirmBatch':queueBatch();break;
    case 'confirmClaims':await claimBatch();break;
    case 'batchInstall':await chooseTargets();break;
    case 'compatibility':await compatibility();break;
    case 'clear':query.value='';enterSearch();query.focus();break;
    case 'sort':sortMenu(button);break;
    case 'order':sort=button.dataset.sort;save('sort',sort);swapLayout(renderCatalog);$('.sort')?.focus();break;
    case 'grid':case 'listview':view=action==='grid'?'grid':'list';save('view',view);swapLayout(renderCatalog);break;
    case 'more':limit+=48;renderCatalog();break;
    case 'details':details(currentApp(),savedBuilds.get(id));break;
    case 'favorite':favorite(id?currentApp():chosen);break;
    case 'dismiss':dialog.close();break;
    case 'catalog':case 'devices':case 'downloads':case 'purchases':swapPage(action);break;
    case 'versions':await versions();break;
    case 'latest':details(chosen);break;
    case 'build':await buildDetails(button.dataset.version);break;
    case 'confirmVersion':details(chosen,chosenVersion);break;
    case 'purchase':
      if(!system.signed)return account(true);
      message('Получить приложение?',`Добавить «${chosen.name}» в покупки аккаунта Apple без загрузки файла. Доступно для бесплатных приложений.`,btn('dismiss','Отмена','','ghost')+btn('claim','Получить','check','primary'));break;
    case 'claim':await claim();break;
    case 'account':account();break;
    case 'addAccount':loginForm(false);break;
    case 'switchAccount':{
      if(button.dataset.profile===system.key)return dialog.close();
      const token=showLoading('Переключаем аккаунт');
      setAccount(await rpc('switchAccount',{profile:button.dataset.profile}));
      if(currentModal(token))dialog.close();toast('Выбран аккаунт '+system.email);break;
    }
    case 'logout':message('Выйти из аккаунта Apple?',`Завершить сеанс ${system.email}? Скачанные файлы останутся в Apps.`,btn('dismiss','Отмена','','ghost')+btn('confirmLogout','Выйти','','primary'));break;
    case 'confirmLogout':await logout();break;
    case 'addCustom':addCustom();break;
    case 'custom':await setCustom(chosen,custom.some(a=>a.id===chosen.id));break;
    case 'openStore':
      if(host)await rpc('openStore',{appId:chosen.id,region});
      else window.open(`https://apps.apple.com/${region}/app/id${chosen.id}`,'_blank','noopener');break;
    case 'download':download();break;
    case 'loadPurchases':case 'allPurchases':retryIcons();await getPurchases(action==='allPurchases');break;
    case 'import':await rpc('import');await refreshFiles();break;
    case 'refreshFiles':await refreshFiles();break;
    case 'removeJob':jobs.splice(Number(job),1);showFiles();updateRail();break;
    case 'again':if(!system.signed)return account();if(!system.accounts.some(a=>a.key===jobs[job].profile))return message('Аккаунт недоступен','Откройте приложение и добавьте его в очередь с текущим аккаунтом.');jobs[job].state='queued';jobs[job].error='';showFiles();updateRail();startQueue();break;
    case 'cancelDownload':await cancelDownload(jobs[job]);break;
    case 'metadata':await metadata(files[file]);break;
    case 'chooseDevice':if(file!==undefined)selectedFile=files[file];await loadDevices(true);break;
    case 'install':message('Установить приложение?',`${selectedFile.name} на ${devices[device].name}`,btn('dismiss','Отмена','','ghost')+btn('startInstall','Установить','smartphone','primary',`data-device="${device}"`));break;
    case 'startInstall':await installFile(device);break;
  }
}
document.addEventListener('click',e=>{
  const b=e.target.closest('button');
  if(document.body.classList.contains('expanded') && !e.target.closest('aside,dialog')){document.body.classList.remove('expanded');updateMenu();return}
  if(b?.dataset.action!=='sort')popup.hidden=true;
  if(e.target===dialog){const r=dialog.getBoundingClientRect();if(e.clientX<r.left || e.clientX>r.right || e.clientY<r.top || e.clientY>r.bottom)dialog.close()}
  if(!b)return;
  if(motion && b.querySelector('svg') && ['devices','reloadStore','refreshPhone','refreshFiles','recheck','loadPurchases','again'].includes(b.dataset.action))b.querySelector('svg').animate([{transform:'rotate(0)'},{transform:'rotate(360deg)'}],{duration:550,easing:'ease-out'});
  if(b.dataset.theme){fillTheme(b);return}
  if(b.dataset.page){swapPage(b.dataset.page);return}
  if(b.dataset.action)act(b).catch(fail);
});
document.addEventListener('copy',e=>{if(!document.activeElement?.matches('input,textarea'))e.preventDefault()});
$('#search').addEventListener('submit',e=>{e.preventDefault();searchStore()});
query.addEventListener('input',enterSearch);
$('#scroll').addEventListener('scroll',()=>{popup.hidden=true;lookupIcons()},{passive:true});
dialog.addEventListener('scroll',lookupIcons,{passive:true,capture:true});
window.addEventListener('resize',()=>{popup.hidden=true;updateMenu();lookupIcons()});
narrow.addEventListener('change',()=>{document.body.classList.remove('expanded');updateMenu()});
document.addEventListener('keydown',e=>{
  if(dialog.open)return;
  if(e.key==='Escape'){
    if(!popup.hidden){popup.hidden=true;$('.sort')?.focus()}
    else if(document.body.classList.contains('expanded')){document.body.classList.remove('expanded');updateMenu()}
    else if(selection){clearSelection();redraw()}
    else if(phone){$('[data-action=backDevices]')?.click()}
    else if(document.activeElement===query){query.value='';enterSearch();query.blur()}
    else if(document.activeElement?.id==='purchase-query'){purchaseQuery='';renderCatalog()}
  }
  if((e.ctrlKey && e.code==='KeyK') || (e.key==='/' && e.target.tagName!=='INPUT')){
    e.preventDefault();
    document.body.classList.remove('expanded');popup.hidden=true;updateMenu();
    if(phone?.loaded){$('#phone-query').focus();$('#phone-query').select();return}
    if(activePage==='purchases' && $('#purchase-query')){$('#purchase-query').focus();$('#purchase-query').select();return}
    if(activePage!=='catalog')selectPage('catalog');
    $('#scroll').scrollTop=0;query.focus();query.select();
  }
});
$('#sidebar').addEventListener('pointermove',e=>{
  if(!motion)return;
  e.currentTarget.style.setProperty('--halo-x',e.clientX+'px');e.currentTarget.style.setProperty('--halo-y',e.clientY+'px');
});
$('#hero').addEventListener('pointermove',e=>{
  if(!motion)return;
  const r=e.currentTarget.getBoundingClientRect(),x=(e.clientX-r.x)/r.width-.5,y=(e.clientY-r.y)/r.height-.5;
  $('.art').style.cssText=`--turn:${x*12}deg;--shift-x:${x*11}px;--shift-y:${y*9}px`;
});
$('#hero').addEventListener('pointerleave',()=>$('.art').removeAttribute('style'));
$$('[data-icon]').forEach(node=>node.innerHTML=svg(node.dataset.icon));
$('#apple').innerHTML=svg('apple',true);
$('.win-controls').hidden=!host;
document.body.classList.toggle('slim',!!read('slim',false));
restoreIcons();
applyTheme();selectPage('catalog');updateMenu();sync().catch(fail);

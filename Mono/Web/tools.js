'use strict';

// Storefronts from Apple's App Store localizations table. Search both locales.
const countryCodes='af al dz ao ai ag ar am au at az bs bh bb by be bz bj bm bt bo ba bw br vg bn bg bf kh cm ca cv ky td cl cn co cd cg cr ci hr cy cz dk dm do ec eg sv ee sz fj fi fr ga gm ge de gh gr gd gt gw gy hn hk hu is in id iq ie il it jm jp jo kz ke xk kw kg la lv lb lr ly lt lu mo mg mw my mv ml mt mr mu mx fm md mn me ms ma mz mm na nr np nl nz ni ne ng mk no om pk pw pa pg py pe ph pl pt qa kr ro ru rw st sa sn rs sc sl sg sk si sb za es lk kn lc vc sr se ch tw tj tz th to tt tn tr tm tc ug ua ae gb us uy uz vu ve vn ye zm zw'.split(' ');
const localizedRegion=lang=>new Intl.DisplayNames([lang],{type:'region'});
const ruNames=localizedRegion('ru'),enNames=localizedRegion('en');
const regionName=id=>({us:'США',gb:'Великобритания',ae:'ОАЭ',kr:'Южная Корея',hk:'Гонконг',mo:'Макао',tr:'Турция'})[id]||ruNames.of(id.toUpperCase());
const regions=countryCodes.map(id=>{
  const code=id.toUpperCase(),name=regionName(id);
  const keywords=[name,code,ruNames.of(code),enNames.of(code),{us:'USA Америка Соединённые Штаты',gb:'UK Англия',ae:'UAE Эмираты',tr:'Turkey'}[id]].join(' ').toLowerCase().replace(/ё/g,'е');
  return {id,code,name,keywords};
}).sort((a,b)=>a.name.localeCompare(b.name,'ru'));

function chooseRegion(){
  showModal(`<h2 id="dialog-title">Регион App Store</h2><p>Выбор влияет на чарты и поиск приложений.</p>
    <label class="field region-field">${svg('search')}<input id="region-search" placeholder="Страна или код региона" aria-label="Поиск региона" autocomplete="off" autofocus role="combobox" aria-controls="regions" aria-expanded="true"></label>
    <div class="picker" role="listbox" id="regions" aria-label="Страны и регионы"></div>`);
  const field=$('#region-search'),list=$('#regions');
  let matches=[],index=0;
  function highlight(next){
    if(!matches.length){field.removeAttribute('aria-activedescendant');return}
    list.querySelector('.cursor')?.classList.remove('cursor');
    index=(next+matches.length)%matches.length;
    const row=list.children[index];row.classList.add('cursor');row.scrollIntoView({block:'nearest'});
    field.setAttribute('aria-activedescendant',row.id);
  }
  function filter(){
    const term=field.value.trim().toLowerCase().replace(/ё/g,'е');
    const top=[...new Set([region,'us','ru','kz','tr','ua','gb','de'])];
    const rank=r=>term?r.id===term?0:r.keywords.startsWith(term)?1:2:top.includes(r.id)?top.indexOf(r.id):99;
    matches=regions.filter(r=>r.keywords.includes(term)).sort((a,b)=>rank(a)-rank(b));
    list.innerHTML=matches.map(r=>`<button id="region-${r.id}" type="button" role="option" data-action="setRegion" data-region="${r.id}" tabindex="-1" aria-selected="${r.id===region}"><small>${r.code}</small><span>${esc(r.name)}</span>${r.id===region?svg('check'):''}</button>`).join('')||'<p class="status">Нет совпадений. Попробуйте код страны.</p>';
    list.scrollTop=0;highlight(0);
  }
  field.oninput=filter;
  field.onkeydown=e=>{
    if(!['ArrowDown','ArrowUp','Enter'].includes(e.key)||!matches.length)return;
    e.preventDefault();
    if(e.key==='Enter')list.children[index].click();else highlight(index+(e.key==='ArrowDown'?1:-1));
  };
  filter();
}

let phone=null,phoneRevision=0;
function phoneCard(d,i){
  const model=/ipad/i.test(d.name)?'iPad':'iPhone';
  return `<button class="device-card" data-action="phone" data-device="${i}">
    <span class="handset ${model==='iPad'?'ipad':''}" aria-hidden="true"><i></i></span>
    <span class="device-text"><b>${esc(d.name==='Unknown'?model:d.name)}</b><small>${svg(d.connection==='USB'?'usb':'globe')}${esc(d.connection)}${d.os!=='?'?' · iOS '+esc(d.os):''}</small>
    <span class="device-open">Приложения на ${model} ${svg('arrow-right')}</span></span></button>`;
}
function displayDevices(){
  content.innerHTML=bar('Подключённые устройства',btn('devices','Обновить','refresh-cw'),devices.length)+
    (devices.length?`<div class="devices">${devices.map(phoneCard).join('')}</div>`+
      line('folder-down','Скачать IPA','Откройте устройство и выберите приложения. Доступные версии загружаются из App Store.')+
      line('file-box','Установить на устройство','Выберите один или несколько файлов в загрузках.',btn('downloads','Файлы IPA','folder-open')):
      empty('smartphone','Устройства не найдены',connectionHelp()));
}
async function openPhone(device){
  clearSelection();const revision=++phoneRevision;
  phone={device,apps:[],search:'',filter:'all',loaded:false};limit=48;
  $('#scroll').scrollTop=0;
  const head=bar(device.name,iconBtn('refreshPhone','Обновить список приложений','refresh-cw'),null);
  content.innerHTML=`<div class="phone-head">${iconBtn('backDevices','Все устройства','arrow-left')}${head}</div><div id="phone-content">${empty('loader-circle','Читаем приложения','Оставьте устройство подключённым.')}</div>`;
  try {
    const data=await rpc('deviceApps',{device:device.id});
    if(revision!==phoneRevision)return;
    phone.apps=data.map(a=>{
      const id=idPattern.test(a.id)?String(a.id):bundleIds.get(a.bundle.toLowerCase())||a.bundle;
      return {...featureFor.get(a.name),...a,id};
    });
    phone.loaded=true;
    const filters=[['all','Все',data.length],['installed','Установленные',data.filter(a=>!a.offloaded).length],['offloaded','Сгруженные',data.filter(a=>a.offloaded).length]];
    $('#phone-content').innerHTML=`<div class="phone-tools"><label class="field">${svg('search')}<input id="phone-query" autocomplete="off" placeholder="Название или Bundle ID" aria-label="Поиск на устройстве"></label>
      <div class="segments" role="group" aria-label="Приложения на устройстве">${filters.map(([id,title,n])=>btn('phoneFilter',`${title} · ${n}`,'','',`data-filter="${id}" aria-pressed="${id==='all'}"`)).join('')}</div></div>
      <p class="status">${svg('cloud-download')}Список с устройства. Файлы IPA загружаются из App Store.</p><div id="phone-rows"></div>`;
    $('#phone-query').oninput=e=>{phone.search=e.target.value.trim().toLowerCase();limit=48;renderPhoneRows()};
    renderPhoneRows();
  }catch(e){if(revision===phoneRevision)$('#phone-content').innerHTML=empty('smartphone','Не удалось прочитать приложения',e.message,btn('refreshPhone','Повторить','refresh-cw','primary'))}
}
function phoneRows(){
  if(!phone)return [];
  const {apps,filter,search}=phone;
  return apps.filter(a=>(filter==='all'||a.offloaded===(filter==='offloaded')) && (!search||[a.name,a.bundle,a.id].some(text=>text.toLowerCase().includes(search))));
}
function renderPhoneRows(){
  const target=$('#phone-rows');if(!phone?.loaded||!target)return;
  const rows=phoneRows();
  const tools=selection?'':selectButton();
  target.innerHTML=rows.length?bar('Приложения',tools,rows.length,false)+`<div class="rows phone-entries">${rows.slice(0,limit).map(entry).join('')}</div>`+
    (rows.length>limit?btn('more','Показать ещё','chevron-down','secondary more'):''):
    empty('search',phone.search?'Ничего не найдено':phone.filter==='offloaded'?'Нет сгруженных приложений':'Приложений нет','Измените запрос или выберите другой фильтр.');
  paintSelection();loadPhoneIcons(phone);
}
async function loadPhoneIcons(state){
  if(state.loading)return;
  state.loading=true;state.attempted??=new Set();
  try {
    while(phone===state){
      const group=phoneRows().slice(0,limit).filter(a=>!phoneIcons.has(a.bundle)&&!state.attempted.has(a.bundle)).slice(0,12);
      const bundles=group.map(a=>a.bundle);
      if(!bundles.length)break;
      bundles.forEach(b=>state.attempted.add(b));
      const icons=await rpc('deviceIcons',{device:state.device.id,bundles,ids:group.map(a=>idPattern.test(a.id)?a.id:'')});
      if(state!==phone)break;
      for(const [bundle,src] of Object.entries(icons)){
        if(!src.startsWith('data:image/png;base64,'))continue;
        phoneIcons.set(bundle,src);
        const match=group.find(a=>a.bundle===bundle);
        if(match && idPattern.test(match.id)){
          phoneArtById.set(match.id,src);showIcon(match.id,src);
        }
        $$(`.badge[data-bundle="${CSS.escape(bundle)}"]`).forEach(el=>setBadge(el,src));
      }
    }
  }catch{/* Icons are optional when the home screen service is unavailable. */}
  finally{
    state.loading=false;
    if(phone===state){
      for(const el of $$('.phone-entries .badge')){
        if(!el.querySelector('img') && idPattern.test(el.dataset.app))el.dataset.lookup='';
      }
      lookupIcons();
    }
  }
}

let menuSession=null;
async function openConsole(){
  if(menuSession||transfer||batchBusy)return toast('Дождитесь окончания текущей операции');
  const token=showModal(`<h2 id="dialog-title">Меню IPA Downloader</h2><div id="terminal"></div><div class="menu-footer"><small>Введите номер команды и нажмите Enter</small>${btn('dismiss','Закрыть меню','','secondary')}</div>`);
  if(!window.Terminal || !window.FitAddon){
    await Promise.all(['xterm','addon-fit'].map(file=>new Promise((resolve,reject)=>{
      const script=document.createElement('script');script.src=`terminal/${file}.js`;script.onload=resolve;script.onerror=()=>reject(new Error('Не удалось открыть терминал. Перезапустите программу.'));document.head.append(script);
    })));
  }
  if(!currentModal(token))return;
  const terminal=new Terminal({fontSize:14,fontFamily:'Consolas, monospace',scrollback:2000,allowProposedApi:false,cursorBlink:motion,theme:{background:'#101011',foreground:'#f8f8f8',green:'#b6b6bc',brightGreen:'#dededf'}});
  const fit=new FitAddon.FitAddon();terminal.loadAddon(fit);terminal.open($('#terminal'));fit.fit();terminal.focus();
  const geometry=()=>({cols:terminal.cols,rows:terminal.rows});
  const observer=new ResizeObserver(()=>fit.fit());observer.observe($('#terminal'));
  const session=menuSession={terminal,observer};
  terminal.onResize(()=>rpc('menuResize',geometry()).catch(()=>{}));
  terminal.onData(term=>{if(term.length<=4096)rpc('menuInput',{term}).catch(()=>{})});
  terminal.onSelectionChange(()=>{if(terminal.hasSelection())terminal.clearSelection()});
  try{
    await rpc('menu',geometry(),event=>{if(menuSession===session)terminal.write(event.output)});
  }finally{
    menuSession=null;observer.disconnect();terminal.dispose();
    if(currentModal(token))dialog.close();
    await sync();
  }
}

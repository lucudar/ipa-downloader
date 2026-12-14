'use strict';

let selection=null,batchBusy=false,savedIOS=null;
const savedBuilds=new Map();
const selectButton=()=>btn('select','Выбрать','circle-check','ghost');
const selectionRows=()=>activePage==='downloads'?files:dataRows();
const keyOf=row=>row.id??row.name;
const redraw=()=>activePage==='downloads'?showFiles():renderCatalog();
const pickButton=(id,name)=>iconBtn('pick','Выбрать '+name,'check','pick',`data-key="${esc(id)}" aria-pressed="${selection.has(id)}"`);
function clearSelection(){
  selection=null;$('#selection').hidden=true;$('#selection').replaceChildren();
}
function paintSelection(){
  if(!selection)return;
  const target=$('#selection'),count=selection.size,local=activePage==='downloads';
  target.hidden=false;
  const all=selectionRows().every(a=>selection.has(keyOf(a)));
  target.innerHTML=iconBtn('cancelSelect','Снять выделение и закрыть','x')+`<b>Выбрано ${count}</b>`+
    btn('pickAll',all?'Снять все':'Выбрать все','','ghost')+'<div class="group">'+
    (local?btn('batchInstall','Установить','smartphone','primary',count?'':'disabled'):
      (activePage==='purchases'||[...selection.values()].some(x=>x.row.paid)?'':btn('batchPurchase','Получить','','secondary',count?'':'disabled'))+btn('batchDownload','Скачать IPA','download','primary',count?'':'disabled'))+'</div>';
  $$('.pick').forEach(button=>button.setAttribute('aria-pressed',String(selection.has(button.dataset.key))));
}
function pick(id){
  if(!selection)return;
  const row=selectionRows().find(a=>keyOf(a)===id);
  if(!row)return;
  if(selection.has(id))selection.delete(id);
  else selection.set(id,{row,version:savedBuilds.get(id)});
  paintSelection();
}
function pickAll(){
  const rows=selectionRows(),remove=rows.every(a=>selection.has(keyOf(a)));
  for(const row of rows){
    const id=keyOf(row);
    if(remove)selection.delete(id);else if(!selection.has(id))selection.set(id,{row,version:savedBuilds.get(id)});
  }
  paintSelection();
}
async function chooseIOS(){
  const token=showLoading('Сохранённые сборки');
  const records=await rpc('customVersions');if(!currentModal(token))return;
  if(!records.length)return message('Версии для iOS','В списке нет сохранённых сборок. В AppsListCustom.txt после ID можно указать диапазон iOS и номер сборки, например «| 15-16=123456789».',btn('data','Папка данных','folder-open')+btn('dismiss','Готово','','primary'));
  const levels=[...new Set(records.map(r=>r.ios))].sort((a,b)=>b-a);
  showModal(`<h2 id="dialog-title">Версии для iOS</h2><p>Показать сохранённые в списке сборки для выбранной системы.</p><div class="version-list">${levels.map(value=>`<button data-ios="${value}">iOS ${value}${svg('chevron-right')}</button>`).join('')}</div>`);
  $$('[data-ios]').forEach(b=>b.onclick=()=>{
    savedIOS=Number(b.dataset.ios);savedBuilds.clear();clearSelection();
    for(const r of records)if(r.ios===savedIOS)savedBuilds.set(r.id,{id:r.version,name:'ID '+r.version});
    dialog.close();renderCatalog();
  });
}

function reviewBatch(purchase=false,profiles=[system.key]){
  if(!system.signed)return account();
  if(!selection?.size||batchBusy)return;
  const items=[...selection.values()];
  const title=purchase?'Получить приложения?':'Скачать приложения';
  const note=purchase?'Добавить бесплатные приложения в покупки без загрузки файлов.':'Нажмите на версию, чтобы выбрать другую сборку.';
  showModal(`<h2 id="dialog-title">${title}</h2><p>${note}</p>
    <div class="review">${items.map(({row,version},i)=>`<div class="line">${badge(row)}<b class="truncate">${esc(row.name)}</b>${purchase?'':btn('batchVersion',version?.name||'Последняя','chevron-down','ghost',`data-index="${i}"`)}</div>`).join('')}</div>
    ${system.accounts.length>1?`<div class="batch-profiles">${system.accounts.map(a=>`<label><input type="checkbox" value="${esc(a.key)}" ${profiles.includes(a.key)?'checked':''}>${esc(a.email)}</label>`).join('')}</div>`:''}
    <div class="actions">${btn('dismiss','Отмена','','ghost')}${btn(purchase?'confirmClaims':'confirmBatch',purchase?'Получить':'В очередь',purchase?'check':'download','primary')}</div>`);
  const update=()=>{const count=checkedProfiles().length;$('dialog .primary').disabled=!count;$('dialog .primary').textContent=(purchase?'Получить':'В очередь')+' · '+count*items.length};
  $$('.batch-profiles input').forEach(el=>el.onchange=update);update();
}
const checkedProfiles=()=>$('.batch-profiles')?$$('.batch-profiles input:checked').map(el=>el.value):[system.key];
async function batchVersion(index){
  const item=[...selection.values()][index],profiles=checkedProfiles();
  const token=showLoading('Доступные версии');
  const list=await rpc('versions',{appId:item.row.id,profile:profiles[0]||system.key});
  if(!currentModal(token))return;
  showModal(`<h2 id="dialog-title">${esc(item.row.name)}</h2><p>Выберите сборку для загрузки.</p><div class="version-list"><button data-id-version="">Последняя версия</button>${list.map(id=>`<button data-id-version="${esc(id)}">ID ${esc(id)}${svg('chevron-right')}</button>`).join('')}</div>`);
  $$('[data-id-version]').forEach(el=>el.onclick=async()=>{
    const id=el.dataset.idVersion;
    if(!id){item.version=null;return reviewBatch(false,profiles)}
    const loading=showLoading('Сведения о версии');
    try{
      const info=await rpc('build',{appId:item.row.id,version:id,profile:profiles[0]||system.key});
      if(!currentModal(loading))return;
      message('Версия '+(info.name||id),[item.row.name,info.min?'iOS '+info.min+'+':'',info.date].filter(Boolean).join(' · '),btn('backBatch','Назад','','ghost')+btn('useBuild','Выбрать','check','primary'));
      $('[data-action=backBatch]').onclick=()=>reviewBatch(false,profiles);
      $('[data-action=useBuild]').onclick=()=>{item.version={id,name:info.name||'ID '+id};reviewBatch(false,profiles)};
    }catch(e){if(currentModal(loading))fail(e)}
  });
}
function queueBatch(){
  const choices=checkedProfiles();
  for(const profile of choices)for(const {row,version} of selection.values())enqueue(row,version,profile);
  selectPage('downloads');startQueue();
}
async function runGroup(title,actions){
  if(batchBusy||transfer)return toast('Дождитесь окончания текущей операции');
  batchBusy=true;let done=0,stopped=false;
  const errors=[];
  const token=showModal(`<h2 id="dialog-title">${esc(title)}</h2><div class="status">${svg('loader-circle')}<span id="step"></span></div><div class="actions">${btn('stopGroup','Остановить после текущего','','secondary')}</div>`);
  $('[data-action=stopGroup]').onclick=e=>{stopped=true;e.currentTarget.disabled=true};
  try{
    for(const item of actions){
      if(stopped||!currentModal(token))break;
      $('#step').textContent=`${done+errors.length+1} из ${actions.length} · ${item.label}`;
      try{await item.run();done++}catch(e){errors.push(`${item.label} — ${e.message}`)}
    }
  }finally{batchBusy=false;clearSelection();redraw()}
  const summary=`Выполнено ${done} из ${actions.length}`;
  if(currentModal(token))showModal(`<h2 id="dialog-title">${summary}</h2><div class="review">${errors.map(text=>`<p class="dialog-note">${esc(text)}</p>`).join('')}</div><div class="actions">${btn('dismiss','Готово','','primary')}</div>`);
  else toast(summary);
}
function claimBatch(){
  const actions=[];
  for(const profile of checkedProfiles())for(const {row} of selection.values()){
    actions.push({label:row.name+' · '+system.accounts.find(a=>a.key===profile).email,run:async()=>{
      await rpc('purchase',{profile,appId:row.id,name:row.name});
      if(profile===system.key && activePage!=='purchases')purchases=null;
    }});
  }
  return runGroup('Получаем приложения',actions);
}

const versionNumber=os=>String(os).split('.').slice(0,3).reduce((v,n,i)=>v+Number(n)*1000**(2-i),0);
function compatibilityText(file,os){
  if(file.invalid)return 'Не удалось прочитать Info.plist';
  if(!file.min)return 'Версия системы не указана';
  const platform=file.platform||'iOS',base=`${platform} ${file.min}+`;
  if(!['iOS','iPadOS'].includes(platform))return `${base} · Другая платформа`;
  if(!os||os==='?')return base;
  return `${base} · ${versionNumber(os)>=versionNumber(file.min)?'Подходит по версии':'Требуется обновление'}`;
}
async function compatibility(){
  const token=showLoading('Проверка файлов IPA','Читаем требования к системе…');
  const [records,targets]=await Promise.all([rpc('compatibility'),rpc('devices').catch(()=>[])]);
  if(!currentModal(token))return;
  const display=index=>{
    const device=targets[index];
    showModal(`<h2 id="dialog-title">Совместимость IPA</h2><p>${device?esc(`${device.name} · iOS ${device.os}`):'Минимальная версия для каждого файла'}</p>
      <div class="review">${records.map(r=>line('file-box',r.file,compatibilityText(r,device?.os))).join('')||'<p>Добавьте IPA в загрузки.</p>'}</div>
      <div class="actions">${targets.length>1?btn('nextDevice','Другое устройство','smartphone'):''}${btn('dismiss','Готово','','primary')}</div>`);
    if(targets.length>1)$('[data-action=nextDevice]').onclick=()=>display((index+1)%targets.length);
  };display(0);
}
async function chooseTargets(){
  const token=showLoading('Поиск устройств');
  const targets=await rpc('devices');if(!currentModal(token))return;
  if(!targets.length)return message('Устройства не найдены',connectionHelp(),btn('batchInstall','Повторить','refresh-cw','primary'));
  const packages=[...selection.values()].map(x=>x.row.name);
  showModal(`<h2 id="dialog-title">Установить IPA</h2><p>Выбрано файлов — ${packages.length}. Отметьте устройства для установки.</p>
    <div class="batch-profiles">${targets.map((d,i)=>`<label><input type="checkbox" value="${i}" ${targets.length===1?'checked':''}>${esc(d.name)} · iOS ${esc(d.os)}</label>`).join('')}</div>
    <div class="actions">${btn('dismiss','Отмена','','ghost')}${btn('installMany','Установить','smartphone','primary')}</div>`);
  const install=$('[data-action=installMany]');
  const update=()=>install.disabled=!$('.batch-profiles input:checked');
  $$('.batch-profiles input').forEach(el=>el.onchange=update);update();
  install.onclick=()=>{
    const chosenTargets=$$('.batch-profiles input:checked').map(el=>targets[Number(el.value)]);
    const actions=packages.flatMap(file=>chosenTargets.map(d=>({label:`${file} · ${d.name}`,run:()=>rpc('install',{file,device:d.id})})));
    runGroup('Установка IPA',actions).catch(fail);
  };
}

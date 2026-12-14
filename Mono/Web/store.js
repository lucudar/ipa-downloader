'use strict';

// Only Apple's chart and search responses supply catalog rows. Never construct an
// entry for an unverified number, even if one of the personal lists has that ID.
let chart=[],chartBusy=false,chartError='',chartPaid=false,chartKey='',chartAt=0,chartRequest=0;
let searchDelay,searchPending=false,purchaseQuery='';
const storeKey=()=>region+(chartPaid?'-paid':'-free');
function storeRows(rows){
  const unique=new Map();
  for(const row of rows){
    const id=String(row.id);
    if(idPattern.test(id) && row.name && !unique.has(id))unique.set(id,{...row,id,store:true,market:region});
  }
  return [...unique.values()];
}
async function loadChart(force=false){
  const key=storeKey();
  const changed=chartKey!==key;
  if(!changed && !force && (chartBusy || (chart.length && Date.now()-chartAt<10*60*1000)))return;
  const token=++chartRequest;
  chartKey=key;chartBusy=true;chartError='';
  if(changed){chart=[];chartAt=0}
  if(activePage==='catalog' && !query.value.trim())renderCatalog();
  try{
    const rows=await rpc('chart',{region,full:chartPaid});
    if(token!==chartRequest)return;
    chart=storeRows(rows);chartAt=Date.now();
    if(chartPaid)loadPrices(chart,region);
    if(!chart.length)chartError='Чарт недоступен в этом регионе. Попробуйте поиск.';
  }catch(error){if(token===chartRequest){chart=[];chartError=error.message}}
  finally{
    if(token===chartRequest){
      chartBusy=false;
      if(activePage==='catalog' && !query.value.trim())renderCatalog();
    }
  }
}
function appPrice(app){return app.paid && app.market===region ? app.price || '' : ''}
// The alternate Apple RSS feed has no prices. Fill only missing values, without
// replacing the grid or stealing focus from an open app or the search field.
async function loadPrices(rows,market){
  const missing=rows.filter(row=>row.paid && !appPrice(row));
  for(let start=0;start<missing.length;start+=50){
    const group=missing.slice(start,start+50);
    try{
      const results=await rpc('lookup',{region:market,ids:group.map(row=>row.id)});
      if(market!==region)return;
      for(const {id,price} of results){
        const row=group.find(app=>app.id===id);
        if(!row || !price)continue;
        row.market=market;row.price=price;
        for(const label of $$(`[data-price="${id}"]`))label.textContent=price;
      }
    }catch{return}
  }
}
function storeControls(searching){
  const regionButton=`<button class="ghost chart-country" data-action="region" title="${esc(regionName(region))} · Сменить регион" aria-haspopup="dialog">${svg('globe')}${region.toUpperCase()}${svg('chevron-down')}</button>`;
  const tabs=`<div class="segments charts" role="group" aria-label="Чарт App Store">${['Бесплатные','Платные'].map((title,i)=>btn('chartType',title,'','',`data-paid="${i}" aria-pressed="${chartPaid===!!i}"`)).join('')}</div>`;
  return (searching?'':tabs)+regionButton+iconBtn('reloadStore','Обновить App Store','refresh-cw','',searching?remoteBusy?'disabled':'':chartBusy?'disabled':'');
}
function changeRegion(next){
  if(!countryCodes.includes(next))return;
  const changed=region!==next;
  region=next;save('region',region);dialog.close();
  if(changed)retryIcons();
  if(activePage==='settings'){
    $('#region small').textContent=region.toUpperCase();$('#region span').textContent=regionName(region);$('#region').focus();
  }else if(activePage==='catalog' && changed){
    clearSelection();resetQuery();
    if(query.value.trim())searchStore(false);else loadChart();
  }
}
function enterSearch(){
  resetQuery();
  const term=query.value.trim();
  if(!term){renderCatalog();loadChart();return}
  searchPending=true;renderCatalog();
  searchDelay=setTimeout(()=>searchStore(false),530);
}

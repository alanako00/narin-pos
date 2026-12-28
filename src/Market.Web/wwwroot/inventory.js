import {can} from './ui.js';
import {$,state as s,t,esc,btn,tool,fmt,money,stamp,serial,units,qty,rawQty,lineValue,id,num,field,hidden,select,dialog,notify,api,search,matches,expired,find,table,toolbar,limits,serialField,serialCodes} from './ui.js';

const byGroup=field=>[...new Set(s.products.map(p=>p[field]).filter(Boolean))].sort();
const supplierSelect=(value,mandatory=false)=>select('supplier',[['',t(mandatory?'Select supplier':'None')],...s.suppliers.map(x=>[x.id,x.name])],value,mandatory?'required':'');
const productSelect=(name,value,required=false)=>select(name,[['',t(required?'Select product':'All products')],...s.products.filter(p=>!required||p.trackStock!==false).map(p=>[p.id,p.name+' · '+p.barcode])],value,required?'required':'');
const tag=p=>expired(p)?'Expired':p.expiry&&p.expiry<=s.soon?'Expiring soon':'';
export const warnings=()=>s.products.filter(p=>p.trackStock!==false&&(p.stock<=p.minimum||(s.business?.expiryAlerts!==false&&tag(p)))).length;
export function inventory(){
  const filters=[['','All products',()=>true],['low','Low stock',p=>p.trackStock!==false&&p.stock<=p.minimum],['out','Sold out',p=>p.trackStock!==false&&!p.stock]];
  if(s.business?.expiryAlerts!==false)filters.push(['soon','Expiring soon',p=>tag(p)==='Expiring soon'],['expired','Expired',expired]);
  if(can('serialTracking'))filters.push(['serial','Serial numbers',p=>p.serialized]);
  if(!filters.some(x=>x[0]===s.filter))s.filter='';
  $('#filters').innerHTML=filters.map(([key,label,test])=>btn('filter:'+key,t(label)+' · '+s.products.filter(test).length,s.filter===key?'selected':'')).join('');
  const filtered=s.products.filter(p=>matches(p)&&filters.find(x=>x[0]===s.filter)[2](p));
  $('#stock').innerHTML=table(['Product','Category','Cost (IQD)','Price (IQD)','In stock','Expiry','Supplier',''],
    filtered.slice(0,s.limit).map(p=>[
      `<strong>${esc(p.name)}</strong><small>${esc(p.barcode)} ${esc(p.brand)}</small>`,esc(p.category),fmt(p.cost),fmt(p.price),
      `<b class="${p.trackStock!==false&&p.stock<=p.minimum?'warn':''}">${p.trackStock===false?t('Service'):esc(units(p.stock,p))}</b>`,esc(p.expiry||'—')+`<small class="warn">${s.business?.expiryAlerts!==false?t(tag(p)):''}</small>`,
      esc(s.suppliers.find(x=>x.id===p.supplier)?.name||'—'),
      (can('inventory')?tool('movements:'+p.id,'Receipts','Movements'):'')+tool('product:'+p.id,'edit','Edit product')+
      (can('serialTracking')&&p.trackStock&&!p.weighted?btn('serials:'+p.id,'Serial numbers',p.serialized?'primary':'secondary'):'')]));
  if(filtered.length>s.limit)$('#stock').insertAdjacentHTML('beforeend',btn('more','Show more products','secondary'));
}
function productForm(key){
  const p=find(key);
  const group=(name,title)=>field(title,name,p?.[name],`${name==='category'?'required':''} list="${name}List" maxlength="${name==='category'?40:60}"`)+
    `<datalist id="${name}List">${byGroup(name).map(x=>`<option value="${esc(x)}"></option>`).join('')}</datalist>`;
  dialog(p?'Edit product':'Add product',`${field('Product name','name',p?.name,'required maxlength="80"')}
    <div class="pair">${field('Barcode','barcode',p?.barcode,'required maxlength="64"')}<label>${t('Unit')}${select('unit',[['item',t('item')],['kg',t('kg')]],p?.weighted?'kg':'item',p?'disabled':'')}</label></div>
    <label class="tick"><input type="checkbox" name="trackStock" ${(p?p.trackStock!==false:s.business?.defaultTrackStock!==false)?'checked':''} ${p?'disabled':''}>${t('Track inventory')}</label>
    ${field('Custom unit label','unitLabel',p?.unitLabel,'maxlength="24"')}
    <div class="pair">${group('category','Category')}${group('brand','Brand')}</div>
    <div class="pair">${num('Unit cost (IQD)','cost',p?.cost)}${num('Sale price (IQD)','price',p?.price,1)}</div>
    <div class="pair">${num('Stock on hand','stock',p?qty(p.stock,p):0,0,limits.stock)}${num('Low-stock level','minimum',p?qty(p.minimum,p):5,0,limits.stock)}</div>
    <div class="pair">${field('Expiry','expiry',p?.expiry,'type="date"')}${can('purchasing')?`<label>${t('Supplier')}${supplierSelect(p?.supplier)}</label>`:''}</div>
    ${p?field('Stock adjustment reason','reason','','maxlength="120"'):''}
    ${hidden('id',p?.id)}${hidden('revision',p?.revision||0)}`,'product','Save product');
  if(p?.serialized)$('#product [name=stock]').readOnly=true;
  const unit=$('[name=unit]');
  unit.onchange=()=>{for(const el of [$('#product [name=stock]'),$('[name=minimum]')]){
    el.step=unit.value==='kg'?0.001:1;el.max=unit.value==='kg'?limits.stock/1000:limits.stock;
  }};
  unit.onchange();
  const track=$('[name=trackStock]');
  function updateTracking(){
    for(const name of ['stock','minimum','expiry','supplier']){
      const el=$('#product [name='+name+']');if(!el)continue;el.disabled=!track.checked;
      if(!track.checked)el.value=['stock','minimum'].includes(name)?'0':'';
    }
    if(!p){unit.disabled=!track.checked;if(!track.checked)unit.value='item';unit.onchange();}
  }
  track.onchange=updateTracking;updateTracking();
}
function pagination(rows){
  return `<div class="buttons pager">${s.offset?btn('offset:'+(s.offset-100),'Previous','secondary'):''}${rows.length===100?btn('offset:'+(s.offset+100),'Next','secondary'):''}</div>`;
}
let orders=[], balances=[];
async function movements(){
  const rows=await api('movements?offset='+s.offset+(s.product?'&product='+s.product:''));
  $('#view').innerHTML=toolbar('Stock history',productSelect('movementFilter',s.product))+table(['Date and time','Product','Change','Reason','Employee','Receipt'],rows.map(r=>[
    stamp(r.occurred),esc(r.name),units(r.delta,r),esc(t(r.reason)),esc(r.employee),r.receipt?serial(r.receipt):'—']))+pagination(rows);
}
function addLine(){
  const line=document.createElement('div');
  line.className='poLine';
  line.innerHTML=`<div class="buttons">${productSelect('product','',true)}${tool('removeLine','trash','Remove')}</div>
    <div class="pair">${num('Quantity','quantity',1,1,limits.stock)}${num('Unit cost (IQD)','cost',0)}</div>${field('Expiry','expiry','','type="date"')}`;
  $('#poLines').append(line);
  line.querySelector('select').onchange=e=>{
    const p=find(e.target.value);
    if(!p)return;
    const q=line.querySelector('[name=quantity]');
    q.max=p.weighted?limits.stock/1000:limits.stock;q.step=q.min=p.weighted?0.001:1;
    line.querySelector('[name=cost]').value=p.cost;
    line.querySelector('[name=expiry]').value=p.expiry||'';
  };
}
function showOrder(order){
  const rows=order.items.map(x=>{
    const p=find(x.product);
    return [esc(p.name),esc(units(x.quantity,p)),money(x.cost),esc(x.expiry||'—')];
  });
  dialog(t('Purchase order')+' '+serial(order.number),`<p>${esc(order.supplier)} · ${t(order.state)}</p>`+
    table(['Product','Quantity','Unit cost','Expiry'],rows)+
    (order.state==='Pending'?order.items.filter(x=>find(x.product).serialized).map(x=>serialField(find(x.product),x.quantity)).join(''):'')+`<div class="actions">${order.state==='Pending'?
      btn('receive:'+order.id,'Receive stock','primary')+btn('cancelOrder:'+order.id,'Cancel order','secondary'):''}</div>`);
}
export async function inventoryPage(){
  const view=$('#view');
  if(s.page==='Movements')return movements();
  s.suppliers=can('purchasing')||can('settleOrders')?await api('suppliers'):[];
  if(s.page==='Inventory'){
    view.innerHTML=toolbar('Products',btn('rename','Categories & brands','secondary')+(can('bulkPrices')?btn('batchPrices','Bulk price updates','secondary'):'')+
      (can('stocktaking')?btn('batchStocktake','Stocktaking','secondary')+btn('batchStockHistory','Stocktake history','secondary'):'')+(can('catalogImport')?btn('batchImport','Import Excel','secondary'):'')+btn('product','Add product','primary'))+
      search('Search inventory')+'<div class="chips" id="filters"></div><div id="stock"></div>';
    inventory();
  }else if(s.page==='Suppliers'){
    balances=await api('supplier-balances');
    view.innerHTML=toolbar('Supplier directory',can('purchasing')?btn('supplier','Add supplier','primary'):'')+table(['Name','Phone','Products','Outstanding',''],balances.map(({supplier:x,balance})=>[
      esc(x.name),esc(x.phone),s.products.filter(p=>p.supplier===x.id).length,money(balance),
      (balance>0?btn('supplierPayment:'+x.id,'Record supplier payment','secondary'):'')+
      (can('purchasing')?tool('supplier:'+x.id,'edit','Edit supplier'):'')]));
  }else{
    orders=await api('orders?offset='+s.offset);
    view.innerHTML=toolbar('Purchase orders',can('purchasing')?btn('newOrder','New order','primary'):'')+table(['Order','Created','Supplier','Status','Total',''],orders.map(x=>[
      serial(x.number),stamp(x.created),esc(x.supplier),t(x.state),
      money(x.items.reduce((n,l)=>n+lineValue(l.quantity,l.cost,find(l.product)),0)),btn('order:'+x.id,'View','secondary')]))+pagination(orders);
  }
}
export async function inventoryAction(cmd,key,b){
  switch(cmd){
    case 'serials':{
      const p=find(key),units=await api('serials/'+key);
      const options=p.serialized?[['add',t('Add units')],['remove',t('Remove units')],['disable',t('Disable tracking')]]:[['enable',t('Enable tracking')]];
      dialog('Serial numbers',`<h3>${esc(p.name)} · ${t('In stock')} ${p.stock}</h3>`+
        (units.length?field('Find serial','searchCodes','','autocomplete="off"')+'<div id="codeList"></div>':'')+
        select('mode',options)+(p.serialized?'':`<p>${t('Assign one serial to each unit already in stock.')}</p>`)+
        `<label>${t('One serial per line')}<textarea dir="ltr" name="codes" rows="4"></textarea></label>`,'serialChange');
      const form=$('#serialChange');form.dataset.product=key;
      form.elements.mode.onchange=()=>form.elements.codes.disabled=form.elements.mode.value==='disable';
      if(units.length){
        const search=form.elements.searchCodes;
        search.oninput=()=>$('#codeList').innerHTML=table(['Serial number','Status','Receipt'],units.filter(x=>x.code.includes(search.value.trim().toUpperCase()))
          .map(x=>[esc(x.code),t(x.sale?'Sold':'In stock'),x.sale?serial(x.sale):'—']));
        search.oninput();
      }
      form.elements.codes.focus();break;
    }
    case 'product':productForm(key);break;
    case 'filter':s.filter=key;s.limit=60;inventory();break;
    case 'supplierPayment':{
      const row=balances.find(x=>x.supplier.id===key);
      dialog('Record supplier payment',`<p>${esc(row.supplier.name)} · ${money(row.balance)}</p>`+
        hidden('supplier',key)+num('Amount','amount',row.balance,1,row.balance)+
        field('Reason','reason','','required maxlength="120"'),'supplierPayment','Save');
      break;
    }
    case 'supplier':{
      const v=s.suppliers.find(x=>x.id===key);
      dialog(v?'Edit supplier':'New supplier',field('Name','name',v?.name)+field('Phone','phone',v?.phone,'maxlength="40"')+
        hidden('id',key),'supplier','Save supplier');break;
    }
    case 'rename':{
      dialog('Categories & brands',select('field',[['category',t('Category')],['brand',t('Brand')]])+'<div id="groups"></div>'+field('New name','after'),'rename','Rename all matching products');
      const menu=$('[name=field]');
      menu.onchange=()=>$('#groups').innerHTML=select('before',byGroup(menu.value).map(v=>[v,v]),'','required');
      menu.onchange();break;
    }
    case 'newOrder':
      if(!s.suppliers.length||!s.products.length)return notify('Add products and a supplier first.');
      dialog('New order',supplierSelect('',true)+hidden('id',id())+'<div id="poLines"></div>'+btn('addLine','Add line','secondary'),'purchase','Create order');addLine();break;
    case 'addLine':addLine();break;
    case 'removeLine':if(document.querySelectorAll('.poLine').length>1)b.closest('.poLine').remove();break;
    case 'order':showOrder(orders.find(x=>x.id===key));break;
    case 'receive':case 'cancelOrder':
      if(!confirm(t(cmd==='receive'?'Receive all items into inventory?':'Cancel this order?')))return;
      const serials=Object.fromEntries([...document.querySelectorAll('#modal textarea[name^="sn-"]')].map(el=>[el.name.slice(3),serialCodes(el.value)]));
      await api('orders/'+key+'/'+(cmd==='receive'),{serials});return true;
  }
}
export async function inventorySubmit(form,d){
  switch(form.getAttribute('id')){
    case 'serialChange':{
      const p=find(form.dataset.product);
      if(d.mode==='disable'&&!confirm(t('Remove current serial assignments and keep stock quantities?')))return false;
      await api('serials',{product:p.id,revision:p.revision,action:d.mode,codes:serialCodes(d.codes)||[]});
      break;
    }
    case 'product':{
      const old=find(d.id);
      d.weighted=old?.weighted??(d.unit==='kg');
      d.trackStock=old?.trackStock??!!d.trackStock;
      for(const k of ['price','cost','revision'])d[k]=+d[k];
      for(const k of ['stock','minimum'])d[k]=d.trackStock?rawQty(d[k],d):0;
      if(old&&old.stock!==d.stock&&!d.reason.trim())throw Error('Enter a reason for changing stock.');
      await api('products',{...d,id:d.id||null,supplier:can('purchasing')?(d.supplier||null):(find(d.id)?.supplier||null),expiry:d.expiry||null});
      if(s.cart.some(x=>x.id===d.id)){s.cart=s.cart.filter(x=>x.id!==d.id);notify('Edited item removed from current sale. Scan it again.');}
      s.category=s.query=s.filter='';break;
    }
    case 'supplierPayment':await api('supplier-payment',{...d,amount:+d.amount});break;
    case 'supplier':await api('suppliers',{...d,id:d.id||null});break;
    case 'rename':await api('rename',d);break;
    case 'purchase':{
      const items=[...document.querySelectorAll('.poLine')].map(line=>{
        const get=k=>line.querySelector('[name='+k+']').value;
        return {product:get('product'),cost:+get('cost'),quantity:rawQty(get('quantity'),find(get('product'))),expiry:get('expiry')||null};
      });
      await api('orders',{id:d.id,supplier:d.supplier,items});break;
    }
  }
  return true;
}

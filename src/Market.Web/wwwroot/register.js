import {can} from './ui.js';
import {directPrint} from "./thermal.js";
import {desktop,prefs,transient,persist,setCart} from './platform.js';
import {$,state as s,t,esc,btn,tool,icon,fmt,money,stamp,serial,units,qty,rawQty,lineValue,id,num,field,tick,select,dialog,notify,api,search,matches,expired,find,table,limits,serialField,serialCodes} from './ui.js';
import {picture} from './art.js';
import {receiptLogo} from './batch.js';

let receipt;
const total=()=>s.cart.reduce((v,x)=>v+lineValue(x.quantity,x.price,x),0);
const available=p=>p.trackStock===false?limits.pieces:Math.min(p.stock,p.weighted?limits.stock:limits.pieces);
export function checkout(){
  const options=['',...new Set(s.products.map(p=>p.category))];
  $('#view').innerHTML=`<div class="checkout"><section class="shelf">
    ${search('Search products or scan a barcode')}
    <div class="chips">${options.map((x,i)=>btn('category:'+i,esc(x||t('All products')),x===s.category?'selected':'')).join('')}</div>
    <div id="grid"></div></section><section class="panel cart" id="cart"></section></div>`;
  grid();basket();$('#search').focus({preventScroll:true});
}
export function grid(){
  const cards=s.products.filter(p=>matches(p)&&(!s.category||p.category===s.category));
  $('#grid').innerHTML=cards.slice(0,s.limit).map(p=>{
    const tag=p.trackStock===false?'Service':expired(p)?'Expired':!p.stock?'Sold out':p.stock<=p.minimum?'Low stock':'';
    return btn('add:'+p.id,`<div class="image ${esc(p.art)}">${picture(p.art)}
      ${tag?`<small class="tag">${t(tag)}</small>`:''}</div>
      <strong>${esc(p.displayName||p.name)}</strong><div><b>${money(p.price)}${p.weighted?' / '+t('kg'):p.unitLabel?' / '+esc(p.unitLabel):''}</b><span>${icon('plus',16)}</span></div>`,
      'product',available(p)>0&&!expired(p)?'':'disabled');
  }).join('')||`<div class="empty">${icon('Inventory',40)}<h3>${t(s.products.length?'No matches':'Your shelves are empty')}</h3>
    ${!s.products.length&&can('products')?btn('product','Add first product','primary'):''}</div>`;
  if(cards.length>s.limit)$('#grid').insertAdjacentHTML('beforeend',btn('more','Show more products','secondary'));
}
function setQuantity(p,q){
  if(q>available(p)||expired(p))return notify('No more units available.');
  const line=s.cart.find(x=>x.id===p.id);
  if(q>0&&!line&&s.cart.length>=limits.lines)return notify('Check product quantities and duplicates.');
  if(q>0&&total()-(line?lineValue(line.quantity,line.price,line):0)+lineValue(q,p.price,p)>limits.sale)
    return notify('Sale total exceeds the limit.');
  if(line)line.quantity=q;else if(q>0)s.cart.push({...p,quantity:q});
  s.cart=s.cart.filter(x=>x.quantity>0);
  basket();$('#search').focus({preventScroll:true});
}
function adjust(key,delta){
  const p=find(key);
  const line=s.cart.find(x=>x.id===key);
  if(!p||expired(p)||available(p)<=0)return notify('No more units available.');
  if(p.weighted&&delta>0){
    dialog(p.name,num('Weight (kg)','weight',line?.quantity/1000||'',0.001,available(p)/1000,0.001)+
      `<div class="between">${money(p.price)} / ${t('kg')}<b id="weightTotal"></b></div>`,'weight','Set weight');
    $('#weight').dataset.product=key;
    const input=$('[name=weight]');
    input.oninput=()=>$('#weightTotal').textContent=money(lineValue(rawQty(input.value,p),p.price,p));
    input.oninput();input.focus();input.select();
    return;
  }
  setQuantity(p,p.weighted?0:(line?.quantity||0)+delta);
}
function basket(){
  if(!s.cart.length)s.held=null;
  setCart(!!s.cart.length);
  const count=s.cart.reduce((n,x)=>n+(x.weighted?1:x.quantity),0);
  $('#cart').innerHTML=`<div class="between"><h2>${t('Current sale')} <em>${count}</em></h2>${s.cart.length?tool('clear','trash','Clear sale'):''}</div>
    ${s.cart.length?(can('heldSales')&&!s.held?btn('hold','Hold sale','secondary'):''):
      (can('heldSales')||can('resume')?btn('resume','Resume sale','secondary'):'')}
    <div class="lines">${s.cart.map(x=>`<div class="line"><div class="between"><strong>${esc(x.displayName||x.name)}</strong><b>${fmt(lineValue(x.quantity,x.price,x))}</b></div>
    <div class="between"><small>${money(x.price)} / ${esc(x.weighted?t('kg'):x.unitLabel||t('item'))}</small><div class="step">${tool('down:'+x.id,x.weighted?'trash':'minus','Remove one')}${esc(units(x.quantity,x))}${tool('add:'+x.id,x.weighted?'edit':'plus',x.weighted?'Set weight':'Add one')}</div></div></div>`).join('')||
    `<div class="empty"><div class="round">${icon('basket',38)}</div><h3>${t('No items yet')}</h3>${t('Scan a barcode or select a product')}</div>`}</div>
    <div class="totals"><div class="between muted">${t('Items')} <span>${count}</span></div><div class="between"><h2>${t('Total')}</h2><h2>${money(total())}</h2></div>
    <button class="primary" data-do="charge" ${count?'':'disabled'}>${icon('cash',21)} ${t('Take payment')}</button>
    <div class="keys"><kbd>F2</kbd> ${t('Search')} <kbd>F4</kbd> ${t('Payment')}</div></div>`;
}
let expectedTotal=null;
async function charge(){
  if(!s.cart.length)return;
  const customers=can('customers')?await api('customers'):[];
  dialog('Payment',`<div class="summary">${t('Total due')}<h1 id="due">${money(total())}</h1></div>
    ${s.cart.filter(x=>find(x.id)?.serialized).map(x=>serialField(x,x.quantity)).join('')}
    ${s.business?.promotions!==false?tick('offers','Apply special offers',true):''}
    <div class="pair">${num('Discount (IQD)','discount',0,0,total()-1)}${num('Discount (%)','percent',0,0,99)}</div>
    ${can('customers')?select('customer',[['',t('None')],...customers.map(c=>[c.id,c.name+' · '+c.phone])],'')+num('Credit sale (IQD)','credit',0,0,total()):''}
    ${num('Card (IQD)','card',0,0,total())}
    ${num('Cash received (IQD)','cash',total(),0,limits.tender)}
    <div class="between"><strong>${t('Change')}</strong><strong id="change">${money(0)}</strong></div>
    ${desktop?select('Printer',[['dialog',t('Print dialog')],['384','ESC/POS · 384 dots · '+t('Default printer')],['576','ESC/POS · 576 dots · '+t('Default printer')]],prefs.printer):''}
    ${tick('print',desktop?'Print after payment':'Open print dialog after payment',s.access.rules.printAfterPayment??(prefs.print==='yes'))}
    ${s.active?'':`<small>${t('This payment opens a shift with zero starting cash.')}</small>`}`,'charge','Complete sale');
  const form=$('#charge'),cash=form.elements.cash,card=form.elements.card,discount=form.elements.discount;
  for(const name of ['card','discount','credit','percent'])form.elements[name]?.removeAttribute('required');
  form.elements.print.disabled=s.access.rules.printAfterPayment!=null;
  cash.focus();cash.select();
  const submit=form.querySelector('.primary');
  let revision=0,manualCash=false;
  function update(exact){
    if(expectedTotal===null)return;
    const due=expectedTotal;
    const credit=Number(form.elements.credit?.value||0);
    card.max=Math.max(0,due-credit);
    if(form.elements.credit)form.elements.credit.max=Math.max(0,due-Number(card.value));
    cash.max=limits.tender-Number(card.value)-credit;
    const remaining=Math.max(0,due-Number(card.value)-credit);
    if(exact)cash.value=remaining;
    $('#due').textContent=money(due);
    $('#change').textContent=due<=0||due<Number(card.value)+credit||credit>0&&(!form.elements.customer?.value||Number(cash.value)!==remaining)?t('Check cash and card amounts.'):
      +cash.value>=remaining?money(cash.value-remaining):t('Insufficient cash');
  }
  async function refreshQuote(){
    // A slower reply for an earlier discount must never replace the displayed quote.
    const current=++revision;
    expectedTotal=null;
    manualCash=false;
    submit.disabled=true;
    form.querySelector('.error').textContent='';
    try{
      const quote=await api('quote',{
        items:s.cart.map(({id,quantity,price})=>({id,quantity,price})),
        discount:Number(discount.value||0),percent:Number(form.elements.percent.value||0),
        offers:!!form.elements.offers?.checked
      });
      if(current!==revision||!form.isConnected)return;
      expectedTotal=quote.total;
      update(!manualCash);
      submit.disabled=false;
    }catch(e){
      if(current===revision&&form.isConnected)form.querySelector('.error').textContent=t(e.message);
    }
  }
  form.oninput=e=>{
    if(['discount','percent','offers'].includes(e.target.name))return refreshQuote();
    if(e.target.tagName==='TEXTAREA')return;
    manualCash=e.target===cash;
    update(!manualCash);
  };
  await refreshQuote();
}
async function pay(body,print){
  const key=JSON.stringify([s.user.id,body]);
  let pending=JSON.parse(transient.pending||'null');
  if(pending?.key!==key)pending={key,id:id()};
  transient.pending=JSON.stringify(pending);
  const result=await api('pay',{...body,id:pending.id});
  transient.removeItem('pending');
  if(!body.original){s.held=null;s.cart=[];setCart(false);}
  showReceipt(result,true);
  if(print)await printReceipt();
  return true;
}
async function printReceipt(){
  const status=$('#modal .error');
  status.textContent='';
  try{
    if(desktop&&prefs.printer!=='dialog')await directPrint($('#modal .paper'),Number(prefs.printer));
    else window.print();
  }catch(e){
    // A print error must never resubmit or hide a completed payment.
    status.textContent=t(e.message);
  }
}
function showReceipt(r,completed=false){
  receipt=r;
  const refund=!!r.original;
  const amount=(name,value)=>`<div class="between">${t(name)} <b>${money(value)}</b></div>`;
  const settings=s.receiptSettings||{};
  const paper=`<div class="paper"><img width="80" alt="" src="${receiptLogo(settings.logo)}"><h2>${esc(settings.title||s.store)}</h2>
    ${settings.address?`<p>${esc(settings.address)}</p>`:''}${settings.phone?`<p>${esc(settings.phone)}</p>`:''}
    <p>${t(refund?'Refund':'Sale')} ${serial(r.number)} ${refund?t('for')+' '+serial(r.original):''}<br>${stamp(r.occurred)} · ${esc(r.employee)}</p>
    ${r.items.map(x=>`<div class="between"><span>${esc(x.name)}<small>${esc(units(x.quantity,x))} × ${fmt(x.price)}</small>${x.warrantyUntil?`<small>${t('Warranty until')} ${esc(x.warrantyUntil)}</small>`:''}${(x.serials||[]).map(code=>`<small dir="ltr">S/N ${esc(code)}</small>`).join('')}</span><b>${fmt(x.net)}</b></div>`).join('')}
    ${r.discount?amount('Discount included',r.discount):''}
    <div class="between"><strong>${t(refund?'Refund':'Total')}</strong><strong>${money(r.total)}</strong></div>
    ${amount(refund?'Cash refunded':'Cash received',r.cash)}${r.card?amount('Card',r.card):''}
    ${r.customerName?`<p>${t('Customer')} · ${esc(r.customerName)}</p>`:''}${r.credit?amount(refund?'Credit reduction':'Credit sale (IQD)',r.credit):''}
    ${refund?'':amount('Change',r.change)}${settings.footer?`<p>${esc(settings.footer)}</p>`:''}</div>`;
  $('#print').innerHTML=paper;
  dialog(completed?(refund?'Refund complete':'Sale complete'):t('Receipt')+' '+serial(r.number),paper+
    `<div class="error" role="alert"></div><div class="actions">${btn('print',icon('print')+' '+t('Print receipt'),'primary')}
    ${can('warrantyTracking')&&!refund&&r.items.some(x=>!x.warrantyUntil&&x.quantity>x.returned)?btn('featureWarranty:'+r.id,'Add warranty','secondary'):''}
    ${can('invoices')&&!refund?btn('insightInvoice:'+r.id,'Invoice','secondary'):''}
    ${can('returns')&&!refund&&r.items.some(x=>x.returned<x.quantity)?btn('refund','Return items','secondary'):''}</div>`);
}
function returnItems(){
  return receipt.items.map(x=>({...x,take:rawQty($('#refund').elements[x.id].value,x)})).filter(x=>x.take>0);
}
async function refund(){
  dialog('Return items',`<p>${serial(receipt.number)} · ${t('Returned items go back into stock.')}</p>
    ${receipt.items.map(x=>num(esc(x.name)+' · '+esc(units(x.quantity-x.returned,x))+' '+t('available'),x.id,0,0,qty(x.quantity-x.returned,x),x.weighted?0.001:1)+
      (x.quantity>x.returned&&(x.serials||find(x.id)?.serialized)?
        `<small dir="ltr">${esc(x.returnableSerials?.join(' · '))}</small>`+serialField(x,x.quantity-x.returned):'')).join('')}
    <strong id="due"></strong>`,'refund','Confirm refund');
  const form=$('#refund'),submit=form.querySelector('.primary');
  let revision=0;
  form.oninput=async e=>{
    if(e.target.tagName==='TEXTAREA')return;
    const current=++revision;
    submit.disabled=true;
    form.querySelector('.error').textContent='';
    form.querySelector('#due').textContent='';
    try{
      const items=returnItems().map(x=>({id:x.id,quantity:x.take,price:x.price}));
      if(!items.length){submit.disabled=false;return;}
      const result=await api('refund-quote',{receipt:receipt.id,items});
      if(current!==revision||!form.isConnected)return;
      form.querySelector('#due').textContent=t('Cash')+' '+money(result.cash)+' · '+t('Card')+' '+money(result.card)+' · '+t('Credit reduction')+' '+money(result.credit);
      submit.disabled=false;
    }catch(e){
      if(current===revision&&form.isConnected)form.querySelector('.error').textContent=t(e.message);
    }
  };
}
export async function history(number=''){
  const rows=await api('receipts'+(number?'?number='+Number(number):''));
  $('#records').innerHTML=table(['Receipt','Date and time','Cashier','Type','Total',''],rows.map(x=>[
    serial(x.number),stamp(x.occurred),esc(x.employee),x.original?t('Refund for')+' '+serial(x.original):t('Sale'),
    money(x.original?-x.total:x.total),btn('receipt:'+x.id,'View','secondary')]));
}
export async function registerAction(cmd,key){
  switch(cmd){
    case 'category':s.limit=60;s.category=['',...new Set(s.products.map(p=>p.category))][key];checkout();break;
    case 'add':adjust(key,1);break;
    case 'down':adjust(key,-1);break;
    case 'hold':
      dialog('Hold sale',field('Name','label','','required maxlength="80"'),'holdSale','Hold sale');break;
    case 'resume':{
      const rows=await api('held');
      if(!rows.length)return notify('No held sales.');
      dialog('Resume sale',select('held',rows.map(r=>[r.id,r.label+' · '+stamp(r.updated)])),'resumeSale','Resume sale');
      break;
    }
    case 'clear':if(confirm(t('Clear all items from this sale?'))){s.cart=[];basket();}break;
    case 'charge':await charge();break;
    case 'print':return printReceipt();
    case 'refund':await refund();break;
    case 'receipt':showReceipt(await api('receipts/'+key));break;
  }
}
export function scan(){
  const match=s.products.find(p=>p.barcode===s.query.trim());
  if(!match){$('#search').select();return notify('Barcode not found.');}
  s.query=s.category='';checkout();adjust(match.id,1);
}
export async function registerSubmit(form,d){
  switch(form.id){
    case 'holdSale':
      if(!s.cart.length||s.held)return;
      await api('held',{label:d.label,items:s.cart.map(({id,quantity,price})=>({id,quantity,price}))});
      s.cart=[];$('#modal').close();basket();return;
    case 'resumeSale':{
      if(s.cart.length)return;
      const held=(await api('held')).find(r=>r.id===d.held);
      if(!held)throw Error('Held sale not found.');
      s.cart=held.items.map(x=>{
        const p=find(x.id);
        if(!p)throw Error('Product not found.');
        return {...p,quantity:x.quantity};
      });
      s.held=held.id;$('#modal').close();basket();return;
    }
    case 'weight':setQuantity(find(form.dataset.product),Math.round(+d.weight*1000));$('#modal').close();return;
    case 'charge':
      if(expectedTotal===null)throw Error('Check cash and card amounts.');
      if(desktop)prefs.printer=d.Printer;
      prefs.print=(s.access.rules.printAfterPayment??!!d.print)?'yes':'no';await persist();
      return pay({held:s.held||null,items:s.cart.map(({id,quantity,price})=>({id,quantity,price,serials:serialCodes(d['sn-'+id])})),cash:+d.cash,card:+(d.card||0),discount:+(d.discount||0),
        percent:+(d.percent||0),applyOffers:!!d.offers,customer:d.customer||null,credit:+(d.credit||0),expectedTotal},s.access.rules.printAfterPayment??!!d.print);
    case 'refund':{
      const items=returnItems().map(x=>({id:x.id,quantity:x.take,price:x.price,serials:serialCodes(d['sn-'+x.id])}));
      if(!items.length)throw Error('Select at least one item.');
      return pay({items,cash:0,original:receipt.id},false);
    }
    case 'find':return history(d.number);
  }
}

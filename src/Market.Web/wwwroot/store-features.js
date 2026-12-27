import {$,state as s,t,esc,btn,fmt,money,units,field,num,select,tick,dialog,api,table,toolbar,find,limits} from './ui.js';

import {registerAction} from './register.js';

const title=p=>(p.displayName||p.name)+' · '+p.barcode;
const productOptions=products=>products.map(p=>[p.id,title(p)]);
const plans=()=>s.products.filter(p=>p.trackStock);
const receiptButton=row=>btn('receipt:'+row.receipt,'#'+row.number,'secondary');
const note=key=>`<p class="muted">${t(key)}</p>`;

function listing(actions,description,filters,rows,headers,fields,text,filterBy){
  $('#view').innerHTML=toolbar(s.page,actions)+note(description)+
    `<div class="buttons bar">${field('Search','featureQuery','','type="search" autocomplete="off"')}
    ${select('featureFilter',filters)}</div><div id="featureRows"></div>`;
  const search=$('[name=featureQuery]'),filter=$('[name=featureFilter]');
  function render(){
    const query=search.value.trim().toLowerCase();
    const results=rows.filter(x=>(!filter.value||filterBy(x)===filter.value)&&text(x).join(' ').toLowerCase().includes(query));
    $('#featureRows').innerHTML=table(headers,results.map(fields));
  }
  search.oninput=filter.onchange=render;
  render();
}

export async function storeFeaturePage(){
  if(s.page==='Product variants'){
    const rows=plans().filter(p=>p.family).sort((a,b)=>a.family.localeCompare(b.family)||a.choice.localeCompare(b.choice));
    const groups=[...new Set(rows.map(x=>x.family))];
    listing(btn('featureNew','New variant','primary')+btn('featureLink','Link product','secondary'),
      'Each option has its own barcode, price and stock.',[['',t('All groups')],...groups.map(g=>[g,g])],rows,
      ['Product group','Option','Product','Barcode','In stock','Price (IQD)',''],
      p=>[esc(p.family),esc(p.choice),esc(p.name),esc(p.barcode),esc(units(p.stock,p)),fmt(p.price),
        btn('featureLink:'+p.id,'Edit variant','secondary')+btn('product:'+p.id,'Edit product','secondary')+btn('featureUnlink:'+p.id,'Unlink','secondary')],
      p=>[p.name,p.barcode,p.family,p.choice],p=>p.family);
    return;
  }
  const states=keys=>[['',t('All')],...keys.map(k=>[k,t(k)])];
  if(s.page==='Warranty tracking'){
    const rows=await api('warranties');
    listing(btn('featureTerms','Product warranties','primary')+btn('page:Receipts','Receipts','secondary')+btn('page:Warranty tracking','Refresh','secondary'),
      'Set warranty months for future sales or add a warranty from a receipt.',
      states(['Active','Expiring soon','Expired','Returned']),rows,
      ['Status','Warranty until','Receipt','Day','Product','Serial number','Qty','Customer'],
      x=>[esc(t(x.status)),esc(x.expires),receiptButton(x),esc(x.day),esc(x.name),esc(x.serial||'—'),esc(units(x.quantity,x)),esc(x.customer)],
      x=>[x.name,x.barcode,x.serial,x.customer,'#'+x.number],x=>x.status);
    return;
  }
  listing(btn('page:Debt reminders','Refresh','secondary'),'Reminders are local. Account repayments apply to the oldest credit sales first.',
    states(['Overdue','Due today','Upcoming']),s.debts,
    ['Status','Reminder date','Customer','Phone','Outstanding','Receipt','Day','Source',''],
    x=>[`<strong class="${x.status==='Upcoming'?'':'warn'}">${esc(t(x.status))}</strong>`,esc(x.due),esc(x.name),esc(x.phone),
      money(x.outstanding),receiptButton(x),esc(x.day),esc(t(x.source)),btn('featureDate:'+x.receipt,'Reminder date','secondary')+
      btn('businessRepayment:'+x.customer,'Record repayment','primary')],x=>[x.name,x.phone,'#'+x.number],x=>x.status);
}

function variantDialog(create,key){
  const p=find(key);
  const groups=[...new Set(plans().filter(x=>x.family).map(x=>x.family))];
  const available=plans().filter(x=>p?x.id===key:!x.family);
  if(!create&&!available.length)throw Error('Choose a stock-tracked product.');
  const details=create?
    `<div class="pair">${field('Barcode','barcode','','required maxlength="64"')}${field('Category','category','','required maxlength="40"')}</div>
     <div class="pair">${num('Unit cost (IQD)','cost',0)}${num('Sale price (IQD)','price','',1)}</div>
     ${num('Stock on hand','stock',0,0,limits.stock)}`:
    `<label>${t('Product')}${select('product',productOptions(available),key||'','required')}</label>`;
  dialog(create?'New variant':p?'Edit variant':'Link product',
    field('Product group','family',p?.family||$('[name=featureFilter]').value,'required maxlength="60" list="groups"')+
    `<datalist id="groups">${groups.map(g=>`<option value="${esc(g)}"></option>`).join('')}</datalist>`+
    field('Option','choice',p?.choice,'required maxlength="60"')+note('For example, Blue / Medium')+details,'variantForm');
}

export async function storeFeatureAction(cmd,key){
  if(cmd==='featureNew'||cmd==='featureLink')return variantDialog(cmd==='featureNew',key);
  if(cmd==='featureUnlink'){
    if(!confirm(t('Remove from group and keep this product in inventory?')))return;
    await api('variants/'+key+'/unlink',{});
    return true;
  }
  if(cmd==='featureTerms'){
    if(!s.products.length)throw Error('Select a product.');
    dialog('Product warranties',select('product',productOptions(s.products))+
      num('Warranty months','months',0,0,120)+note('Use 0 to stop coverage for future sales. Existing warranties stay valid.'),'warrantyForm');
    const el=$('#warrantyForm').elements;
    el.product.onchange=()=>el.months.value=find(el.product.value).warrantyMonths;
    el.product.onchange();
  }
  if(cmd==='featureWarranty'){
    const sale=await api('receipts/'+key);
    const items=sale.items.filter(x=>x.quantity>x.returned&&!x.warrantyUntil);
    if(!items.length||sale.original)throw Error('Choose an unreturned sale item without a warranty.');
    dialog('Add warranty',select('product',productOptions(items))+num('Warranty months','months',12,1,120)+
      note('Coverage starts on the sale date.'),'warrantyForm');
    $('#warrantyForm').dataset.receipt=key;
  }
  if(cmd==='featureDate'){
    const row=s.debts.find(x=>x.receipt===key);
    dialog('Reminder date',`<strong>${esc(row.name)} · #${row.number}</strong>`+
      field('Reminder date','due',row.due,`type="date" min="${esc(row.day)}" required`)+
      tick('useDefault','Use invoice due date or 30 days after sale'),'reminderForm');
    const form=$('#reminderForm');
    form.dataset.receipt=key;
    form.elements.useDefault.onchange=()=>form.elements.due.disabled=form.elements.useDefault.checked;
  }
}

export async function storeFeatureSubmit(form,d){
  if(form.id==='variantForm'){
    if(!d.product)for(const field of ['stock','cost','price'])d[field]=Number(d[field]);
    await api('variants',d);
  }
  if(form.id==='warrantyForm'){
    const receipt=form.dataset.receipt;
    await api('warranties',{receipt,product:d.product,months:+d.months});
    if(receipt){
      await registerAction('receipt',receipt);
      return false;
    }
  }
  if(form.id==='reminderForm')await api('debt-reminders',{receipt:form.dataset.receipt,due:d.useDefault?null:d.due});
  return true;
}

import {can} from './ui.js';
import {desktop,request} from './platform.js';
import {$,state as s,t,esc,btn,fmt,money,stamp,serial,units,field,tick,dialog,api,table,toolbar} from './ui.js';
import {receiptLogo} from './batch.js';

async function dashboard(){
  const data=await api('dashboard'),d=data.today;
  const metrics=[['Sales',fmt(d.sales)],['Net sales',money(d.net)],['Refunds',money(d.refunds)],['After expenses',money(d.afterExpenses)],
    ['Cash',money(d.cash)],['Card',money(d.card)],['Low stock',fmt(data.lowStock)],['Sold out',fmt(data.soldOut)]];
  const balances=[];
  if(can('customers'))balances.push(['Customer balances',money(data.receivables)]);
  if(can('purchasing'))balances.push(['Supplier balances',money(data.payables)]);
  const cards=rows=>rows.map(([title,value])=>`<div class="panel">${t(title)}<h2>${value}</h2></div>`).join('');
  $('#view').innerHTML=toolbar(t('Today')+' · '+esc(d.day),btn('page:Dashboard','Refresh','secondary')+btn('page:Custom reports','Custom reports','primary'))+
    `<div class="stats">${cards(metrics)}</div><div class="stats">${cards(balances)}</div>`+
    toolbar('Last 7 days')+table(['Day','Sales','Net sales','Refunds','Expenses','After expenses'],
      data.week.reverse().map(x=>[esc(x.day),fmt(x.sales),money(x.net),money(x.refunds),money(x.expenses),money(x.afterExpenses)]));
}

async function invoices(number=''){
  const rows=await api('invoices'+(number?'?number='+Number(number):''));
  $('#view').innerHTML=toolbar('Invoices',btn('page:Receipts','Create from receipt','primary'))+
    `<form id="findInvoice" class="bar">${field('Invoice number','number',number,'type="number" min="1"')}<button class="secondary">${t('Find')}</button></form>
    <p>${t('Open a sale in Receipts and choose Invoice.')}</p>`+
    table(['Invoice','Date and time','Receipt','Customer','Due date','Total',''],rows.map(h=>[
      invoiceNo(h.number),stamp(h.issued),serial(h.sale),esc(h.buyer),esc(h.due||'—'),money(h.total),btn('insightInvoice:'+h.receipt,'View','secondary')]));
}

const invoiceNo=n=>'INV-'+String(n).padStart(5,'0');
function preview({header:h,sale}){
  const amount=(key,value)=>`<div class="between"><span>${t(key)}</span><b>${money(value)}</b></div>`;
  const html=`<article class="invoice">
    <div class="between"><div><h2>${esc(h.seller)}</h2><p>${esc(h.address)}<br>${esc(h.phone)}</p></div>
      <img width="74" alt="" src="${receiptLogo(s.business?.logo)}"></div>
    <h2>${t('Invoice')} · ${invoiceNo(h.number)}</h2>
    <p>${stamp(h.issued)} · ${t('Receipt')} ${serial(h.sale)} · ${stamp(sale.occurred)}</p>
    <div class="between"><strong>${t('Bill to')} · ${esc(h.buyer)}</strong><span>${h.due?t('Due date')+' · '+esc(h.due):''}</span></div>
    ${table(['Product','Qty','Price (IQD)','Total'],sale.items.map(x=>[
      esc(x.name)+(x.warrantyUntil?`<small>${t('Warranty until')} ${esc(x.warrantyUntil)}</small>`:'')+(x.serials?`<small dir="ltr">S/N ${esc(x.serials.join(' · '))}</small>`:''),
      esc(units(x.quantity,x)),fmt(x.price),fmt(x.net)]))}
    ${sale.discount?amount('Discount included',sale.discount):''}
    ${amount('Total',sale.total)}${amount('Paid at sale',sale.total-sale.credit)}${amount('Credit at sale',sale.credit)}
    <p>${esc(h.note)}</p></article>`;
  $('#print').innerHTML=html;
  dialog('Invoice',html+btn('insightPrint','Print invoice','primary'));
}

async function custom(){
  const columns=await api('report-columns');
  const defaults=['Sales','Net sales','Refunds','Expenses','After expenses'];
  $('#view').innerHTML=`<form id="customReport" class="panel">
    <div class="pair">${field('Start date','from',s.today.slice(0,8)+'01','type="date" required')}
    ${field('End date','to',s.today,'type="date" required')}</div>
    <div class="metrics">${columns.map((c,i)=>tick('col'+i,c,defaults.includes(c))).join('')}</div>
    <div class="buttons"><button class="primary">${t('Run report')}</button></div></form><div id="customResults"></div>`;
  const form=$('#customReport');
  form.columnsList=columns;
  form.oninput=()=>{$('#customResults').replaceChildren();form.reportInput=null;};
  await insightSubmit(form,Object.fromEntries(new FormData(form)));
}

export async function insightPage(){
  if(s.page==='Dashboard')return dashboard();
  if(s.page==='Invoices')return invoices();
  return custom();
}
export async function insightAction(cmd,key){
  if(cmd==='insightPrint')return window.print();
  if(cmd==='insightInvoice'){
    const {invoice}=await api('invoices/'+key);
    if(invoice)return preview(invoice);
    const sale=await api('receipts/'+key);
    if(sale.original||sale.refunded)throw Error('Choose a sale without refunds.');
    dialog('Invoice',`<strong>${t('Receipt')} ${serial(sale.number)} · ${money(sale.total)}</strong>`+
      field('Bill to','buyer',sale.customerName,'required maxlength="80" '+(sale.customerName?'readonly':''))+
      field('Due date','due','','type="date" min="'+s.today+'"')+field('Note','note','','maxlength="240"'),'issueInvoice','Issue invoice');
    $('#issueInvoice').dataset.receipt=key;
  }
  if(cmd==='insightExcel'){
    const input=$('#customReport').reportInput;
    if(!input)return;
    if(desktop)return request('desktop/custom-excel',input);
    const res=await fetch('/api/custom-excel',{method:'POST',headers:{'Content-Type':'application/json','X-Narin':'1'},body:JSON.stringify(input)});
    if(!res.ok)throw Error('Export failed.');
    const a=document.createElement('a');
    a.href=URL.createObjectURL(await res.blob());
    a.download='Narin-'+input.from+'-'+input.to+'.xlsx';
    a.click();setTimeout(()=>URL.revokeObjectURL(a.href),10000);
  }
}
export async function insightSubmit(form,d){
  if(form.id==='issueInvoice'){
    const invoice=await api('invoices',{receipt:form.dataset.receipt,buyer:d.buyer,due:d.due||null,note:d.note});
    return preview(invoice);
  }
  if(form.id==='findInvoice')return invoices(d.number);
  const input={from:d.from,to:d.to,columns:form.columnsList.filter((c,i)=>d['col'+i])};
  const data=await api('custom-report',input);
  form.reportInput=input;
  $('#customResults').innerHTML=toolbar(esc(input.from)+' — '+esc(input.to)+' · '+t('IQD'),btn('insightExcel','Export Excel','secondary'))+
    table(['Day',...data.columns],[[t('Total'),...data.totals.map(fmt)],...data.rows.map(x=>[esc(x.day),...x.values.map(fmt)])]);
}

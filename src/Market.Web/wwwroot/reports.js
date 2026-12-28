import {can} from './ui.js';
import {desktop,request} from './platform.js';
import {$,state as s,t,esc,btn,fmt,money,units,id,num,field,tick,hidden,select,dialog,api,table,toolbar,limits} from './ui.js';
import {savePDF} from './pdf.js';

let report,detail='Daily',limit=100;
const total=key=>report.days.reduce((n,x)=>n+x[key],0);
const metrics=['Revenue','Refunds','Net sales','Gross profit','Expenses','After expenses','Card','Inventory value'];
function values(){
  return [total('revenue'),total('refunds'),total('net'),total('profit'),total('expenses'),total('afterExpenses'),total('card'),report.valuation];
}
function sections(){
  return {
    'Daily':[['Day','Sales','Net sales','Discounts','Refunds','Cash','Card','Credit sales','Cash repayments','Card repayments','Gross profit','Expenses','After expenses'],
      report.days.map(d=>[d.day,d.sales,d.net,d.discounts,d.refunds,d.cash,d.card,d.credit,d.cashRepayments,d.cardRepayments,d.profit,d.expenses,d.afterExpenses])],
    'Best sellers':[['Product','Barcode','Quantity','Net sales'],report.best.map(x=>[x.name,x.barcode,units(x.quantity,x),x.sales])],
    'Inventory value':[['Product','Barcode','In stock','Unit cost','Value'],report.stock.map(x=>[x.name,x.barcode,units(x.quantity,x),x.cost,x.value])],
    'Expenses':[['Day','Employee','Reason','From drawer','Amount'],report.expenses.map(x=>[x.day,x.employee,x.reason,t(x.drawer?'Yes':'No'),x.amount])],
    'Shifts':[['Day','Employee','Opening','Cash sales','Cash refunds','Cash repayments','Card repayments','Expenses','Expected','Counted','Difference'],
      report.shifts.map(x=>[x.day,x.name,x.opening,x.sales,x.refunds,x.cashRepayments,x.cardRepayments,x.expenses,x.expected,x.counted??t('Open'),x.difference??'—'])]
  };
}
function render(){
  const groups=sections();
  const [heads,rows]=groups[detail];
  const totals=values();
  $('#report').innerHTML=`<div class="stats">${metrics.map((title,i)=>`<div class="panel">${t(title)}<h2>${money(totals[i])}</h2></div>`).join('')}</div>
    <div class="chips">${Object.keys(groups).map(k=>btn('detail:'+k,k,detail===k?'selected':'')).join('')}</div>
    ${table(heads,rows.slice(0,limit).map(row=>row.map(value=>typeof value==='number'?fmt(value):esc(value))))}
    ${rows.length>limit?btn('nextRows','Show more','secondary'):''}
    <p>${t('All amounts in IQD. Inventory is valued at current cost. Best sellers are ranked by net sales.')}</p>`;
}
export async function reports(){
  const period=s.period||s.today.slice(0,7);
  const data=await api('overview/'+period);
  report=data;s.period=period;
  const kind=period.length===4?'Yearly':period.length===7?'Monthly':'Daily';
  const type=kind==='Yearly'?'number':kind==='Monthly'?'month':'date';
  $('#view').innerHTML=toolbar('Store performance',can('expenses')?btn('expense','Add expense','primary'):'')+
    `<div class="buttons bar">${select('range',['Daily','Monthly','Yearly'].map(x=>[x,t(x)]),kind)}
    <input type="${type}" value="${period}" id="period" aria-label="${t('Period')}" ${type==='number'?'min="1000" max="9999"':''}>
    ${desktop?btn('excel','Excel ↓','secondary'):`<a href="/api/excel/${period}" download class="secondary">Excel ↓</a>`}${btn('pdf','PDF ↓','secondary')}</div><div id="report"></div>`;
  render();
}
export async function reportAction(cmd,k){
  if(cmd==='expense')dialog('Add expense',hidden('reference',id())+field('Reason','reason')+num('Amount','amount','',1,limits.openingExpense)+tick('drawer','From drawer'),'expense');
  if(cmd==='detail'){detail=k;limit=100;render();}
  if(cmd==='nextRows'){limit+=100;render();}
  if(cmd==='excel')return request('desktop/excel',s.period);
  if(cmd==='pdf'){
    const entries=Object.entries(sections());
    const blocks=[['Summary',['Metric','IQD'],values().map((v,i)=>[t(metrics[i]),v])],
      ...entries.map(([name,[headers,rows]])=>[name,headers,rows])];
    await savePDF(s.store,s.period,blocks);
  }
}
export async function saveExpense(d){
  await api('expenses',{id:d.reference,amount:+d.amount,drawer:!!d.drawer,reason:d.reason});
  s.period=s.today;detail='Expenses';return true;
}

import {can} from './ui.js';
import {$,state as s,t,esc,btn,field,num,select,tick,dialog,table,toolbar,api,money,stamp,id,notify} from './ui.js';
import {receiptLogo} from './batch.js';

let logo=null;
const flags=[['expiryAlerts','Expiry alerts'],['purchasing','Purchasing'],['customers','Customer accounts and credit'],['promotions','Promotions'],['stocktaking','Stocktaking'],['heldSales','Hold and resume sales'],['barcodeLabels','Barcode label printing'],['productImages','Product images'],['serialTracking','Serial number tracking'],['warrantyTracking','Warranty tracking'],['productVariants','Product variants'],['debtReminders','Debt reminders']];
export async function businessPage(){
  const config=await api("configuration");
  const b=s.business;logo=b.logo;
  $('#view').innerHTML=`<div class="panel"><form id="businessSettings">
    ${field('Business name','name',b.name,'required maxlength="80"')}
    ${field('Business description (optional)','type',b.type,'maxlength="80"')}
    ${field('Choose logo','logo','','type="file" accept="image/png,image/jpeg"')}
    ${btn('businessDefaultLogo','Default logo','secondary')}<div id="businessPreview"></div>
    <h3>${t('Enabled features')}</h3>${flags.map(([key,label])=>tick(key,label,b[key])).join('')}
    <h3>${t('Product defaults')}</h3>${tick('defaultTrackStock','Track inventory by default for new products',b.defaultTrackStock)}
    <div class="error"></div><button class="primary">${t('Save')}</button></form></div>`;
  const form=$('#businessSettings');
  for(const [key] of flags){
    if(!config.authorized.includes(key))form.elements[key].closest('label').hidden=true;
  }
  function linkReminders(){form.elements.debtReminders.disabled=!form.elements.customers.checked;}
  linkReminders();form.elements.customers.onchange=linkReminders;
  function preview(){$('#businessPreview').innerHTML=`<img width="100" alt="" src="${receiptLogo(logo)}"><h2>${esc(form.elements.name.value)}</h2>`;}
  form.elements.name.oninput=preview;
  form.elements.logo.onchange=()=>{const file=form.elements.logo.files[0];if(!file)return;
    if(file.size>1048576||!['image/png','image/jpeg'].includes(file.type)){notify('Choose a PNG or JPEG image under 1 MB.');return;}
    const reader=new FileReader();reader.onload=()=>{logo=String(reader.result).split(',')[1];preview();};reader.readAsDataURL(file);};
  preview();
}
let customerList=[], offers=[];
export async function customersPage(){
  customerList=await api('customers');
  $('#view').innerHTML=toolbar('Customers',can('customers.edit')?btn('businessCustomer','New customer','primary'):'')+
    table(['Customer','Phone','Outstanding',''],customerList.map(c=>[esc(c.name),esc(c.phone),money(c.balance),
      btn('businessStatement:'+c.id,'Customer statement','secondary')+(can('customers.edit')?btn('businessCustomer:'+c.id,'Edit customer','secondary'):'')]));
}
export async function promotionsPage(){
  offers=await api('promotions');
  const product=x=>s.products.find(p=>p.id===x.product);
  $('#view').innerHTML=toolbar('Promotions',btn('businessOffer','New offer','primary'))+
    table(['Product','Discount (%)','Start date','End date',''],offers.map(x=>[esc(product(x)?.name||x.product),x.percent+'%',esc(x.starts),esc(x.ends),
      btn('businessOffer:'+x.product,'Edit offer','secondary')+btn('businessRemoveOffer:'+x.product,'Remove offer','secondary')]));
}
export async function businessAction(cmd,key){
  if(cmd==='businessDefaultLogo'){logo=null;$('#businessSettings').elements.logo.value='';$('#businessSettings').elements.name.oninput();return false;}
  if(cmd==='businessCustomer'){
    const c=customerList.find(x=>x.id===key);
    dialog(c?'Edit customer':'New customer',field('Name','name',c?.name)+field('Phone','phone',c?.phone,'maxlength="40"'),'businessCustomer','Save');
    $('#businessCustomer').dataset.customer=key||'';return false;
  }
  if(cmd==='businessStatement'){
    const c=(await api('customers')).find(x=>x.id===key),rows=await api('customers/'+key);
    dialog('Customer statement',`<h3>${esc(c.name)} · ${money(c.balance)}</h3>`+table(['Date and time','Reason','Employee','Amount','Cash','Card'],
      rows.map(x=>[stamp(x.occurred),esc(t(x.reason)),esc(x.employee),money(x.amount),money(x.cash),money(x.card)]))+
      btn('businessRepayment:'+key,'Record repayment','primary'));return false;
  }
  if(cmd==='businessRepayment'){
    const customer=(await api('customers')).find(c=>c.id===key);
    if(!customer)throw Error('Customer not found.');
    dialog('Record repayment',`<strong>${esc(customer.name)} · ${money(customer.balance)}</strong>`+
      num('Cash','cash',0,0,customer.balance)+num('Card','card',0,0,customer.balance),'businessRepayment','Record repayment');
    $('#businessRepayment').dataset.customer=key;$('#businessRepayment').dataset.reference=id();return false;
  }
  if(cmd==='businessOffer'){
    const offer=offers.find(x=>x.product===key);
    dialog('Special offer',select('product',s.products.map(p=>[p.id,p.name]),key||'')+num('Discount (%)','percent',offer?.percent||10,1,99)+
      field('Start date','starts',offer?.starts||s.today,'type="date" required')+field('End date','ends',offer?.ends||s.soon,'type="date" required'),'businessOffer','Save');
    return false;
  }
  if(cmd==='businessRemoveOffer'){if(!confirm(t('Remove offer')+'?'))return false;await api('promotions/'+key,{});return true;}
  return false;
}
export async function businessSubmit(form,d){
  switch(form.id){
    case 'businessSettings':await api('business-settings',{name:d.name,type:d.type,logo,defaultTrackStock:!!d.defaultTrackStock,...Object.fromEntries(flags.map(([key])=>[key,form.elements[key].checked]))});break;
    case 'businessCustomer':await api('customers',{id:form.dataset.customer||null,name:d.name,phone:d.phone});break;
    case 'businessRepayment':await api('customer-repayment',{customer:form.dataset.customer,reference:form.dataset.reference,cash:+d.cash,card:+d.card});break;
    case 'businessOffer':await api('promotions',{product:d.product,percent:+d.percent,starts:d.starts,ends:d.ends});break;
  }
  return true;
}

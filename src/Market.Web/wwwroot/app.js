import {configurationPage,configurationSubmit} from './configuration.js';
import {can} from './ui.js';
import {desktop,request,signOut,persist,setCart} from './platform.js';
import {$,app,modal,state as s,t,lang,esc,btn,tool,icon,field,languageMenu,toolbar,api,notify,error} from './ui.js';
import {checkout,grid,scan,history,registerAction,registerSubmit} from './register.js';
import {inventoryPage,inventory,inventoryAction,inventorySubmit,warnings} from './inventory.js';
import {reports,reportAction,saveExpense} from './reports.js';
import {adminPage,adminAction,adminSubmit,role} from './admin.js';
import {setLanguage} from './languages.js';
import {batchAction,batchSubmit,receiptDesign} from './batch.js';
import {receiptLogo} from './batch.js';
import {businessPage,customersPage,promotionsPage,businessAction,businessSubmit} from './business.js';

import {insightPage,insightAction,insightSubmit} from './insights.js';
import {storeFeaturePage,storeFeatureAction,storeFeatureSubmit} from './store-features.js';
const initial=JSON.stringify(s);
window.addEventListener('narin-signout',()=>{
  modal.close();$('#toast').hidden=true;setCart(false);
  const store=s.store,business=s.business;
  for(const k in s)delete s[k];
  Object.assign(s,JSON.parse(initial),{store,business});
  auth();
});
const brand=()=>`<div class="brand" dir="ltr"><img src="${receiptLogo(s.business?.logo)}" alt="">Narin <span>POS</span></div>`;
function auth(){
  const first=!s.store;
  app.innerHTML=`<main class="auth">
    <section class="welcome">${brand()}<div class="welcomeBody">
      <h1>${first?t('Your business, offline.'):esc(s.store)}</h1>
      <p>${t('Ring up sales, track stock and review your day.')}<br>${t('Everything stays on this computer.')}</p></div>
      <div class="local">${icon('shield')} ${t('Local database')} · ${t('IQD')}</div>
    </section>
    <section class="enter">${languageMenu()}<form id="auth">
      <h2>${t(first?'Set up your store':'Welcome back')}</h2>
      <p>${t(first?'Create the owner account for this computer.':'Sign in to open the register.')}</p>
      ${first?field('Business name','store','','required maxlength="80" autofocus')+field('Business description (optional)','businessType','','maxlength="80"'):''}
      ${field('Username','name','','required maxlength="40" autocomplete="username"')}
      ${field('Password','password','',`required type="password" maxlength="128" minlength="10" placeholder="${t('At least 10 characters')}" autocomplete="${first?'new':'current'}-password"`)}
      ${first?`<label class="tick"><input name="samples" type="checkbox"><span>${t('Include 12 sample products')}<small>${t('Adds editable items to your store inventory.')}</small></span></label>`:btn('recover','Recover owner account','link')}
      <div class="error" role="alert"></div><button class="primary">${t(first?'Create store':'Sign in')} ${icon('arrow')}</button>
    </form></section></main>`;
}
function navigation(){
  const u=s.user;
  const pages=[];
  if(can('checkout'))pages.push('Checkout');
  if(can('dashboard'))pages.push('Dashboard');
  pages.push('Receipts','Shifts');
  if(can('customers')||can('collect'))pages.push('Customers');
  if(can('debtReminders'))pages.push('Debt reminders');
  if(can('invoices'))pages.push('Invoices');
  if(can('products'))pages.push('Inventory');
  if(can('productVariants'))pages.push('Product variants');
  if(can('warrantyTracking'))pages.push('Warranty tracking');
  if(can('inventory'))pages.push('Movements');
  if(can('purchasing')||can('settleOrders'))pages.push('Orders','Suppliers');
  if(can('promotions'))pages.push('Promotions');
  if(can('reports'))pages.push('Reports');
  if(can('customReports'))pages.push('Custom reports');
  if(u.owner)pages.push('Business settings','Configuration','Team','Audit','Backups','Receipt customization');
  if(!pages.includes(s.page))s.page=pages[0];
  const count=warnings();
  const due=s.debts.filter(x=>x.status!=='Upcoming').length;
  const icons={'Debt reminders':'cash','Product variants':'Inventory','Warranty tracking':'shield',Dashboard:'Reports',Invoices:'Receipts','Custom reports':'Reports',Shifts:'cash',Movements:'arrow',Orders:'basket',Audit:'shield'};
  app.innerHTML=`<div class="layout">
  <aside>${brand()}<div class="store">${icon('store')}<strong>${esc(s.store)}</strong>${s.business?.type?`<small>${esc(s.business.type)}</small>`:''}</div>
  <nav>${pages.map(name=>btn('page:'+name,icon(icons[name]||name)+t(name)+(name==='Inventory'&&count?`<b>${count}</b>`:name==='Debt reminders'&&due?`<b>${due}</b>`:''),s.page===name?'active':'')).join('')}</nav>
  <footer>${btn('password',esc(u.name[0].toUpperCase()),'avatar',`title="${t('Change password')}"`)}<div><strong>${esc(u.name)}</strong><small>${esc(t(s.access.role))}</small></div>${tool('logout','logout','Sign out')}</footer>
  </aside>
  <main class="workspace">
  <header><h1>${t(s.page)}</h1><div class="status"><i></i>${t('Local mode')}</div>
  <span class="date">${new Date().toLocaleDateString(lang==='en'?'en-GB':lang,{day:'numeric',month:'short',year:'numeric'})}</span>
  ${btn('page:Shifts',icon('cash')+t(s.active?'Shift open':'Open shift'),'shiftLink')}${languageMenu()}
  ${desktop?btn('fullscreen','<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M3 9V3h6m6 0h6v6m0 6v6h-6m-6 0H3v-6"/></svg>','tool',`title="${t('Full screen')} (F11)" aria-label="${t('Full screen')}"`):''}</header>
  <div id="view"></div></main></div>`;
}
async function refresh(){
  const data=await api('state');
  Object.assign(s,data);
  if(!s.user){s.cart=[];return auth();}
  const soon=new Date(s.today+'T12:00:00Z');soon.setUTCDate(soon.getUTCDate()+s.access.rules.expiryWarningDays);s.soon=soon.toISOString().slice(0,10);
  [s.products,s.shifts,s.receiptSettings]=await Promise.all([api('products'),api('shifts'),api('receipt-settings')]);
  s.debts=can('debtReminders')?await api('debt-reminders'):[];
  s.active=s.shifts.find(x=>!x.closed&&x.employee===s.user.id);
  navigation();
  switch(s.page){
    case 'Checkout':checkout();break;
    case 'Receipts':
      $('#view').innerHTML=toolbar('Recent transactions',`<form id="find"><input type="number" min="1" name="number" placeholder="${t('Receipt number')}" aria-label="${t('Receipt number')}"><button class="secondary">${t('Find')}</button></form>`)+
        `<div id="records"></div><p>${t('Search by receipt number to find older sales.')}</p>`;
      await history();break;
    case 'Debt reminders':case 'Product variants':case 'Warranty tracking':await storeFeaturePage();break;
    case 'Dashboard':case 'Invoices':case 'Custom reports':await insightPage();break;
    case 'Reports':await reports();break;
    case 'Inventory':case 'Orders':case 'Movements':case 'Suppliers':await inventoryPage();break;
    case 'Receipt customization':await receiptDesign();break;
    case 'Configuration':await configurationPage();break;
    case 'Business settings':await businessPage();break;
    case 'Customers':await customersPage();break;
    case 'Promotions':await promotionsPage();break;
    default:await adminPage();
  }
}
function searchResults(){if(s.page==='Checkout')grid();else inventory();}
async function action(b){
  const [cmd,key,arg]=b.dataset.do.split(':');
  if(cmd.startsWith('insight'))return insightAction(cmd,key);
  if(cmd.startsWith('batch'))return batchAction(cmd,key);
  let update=false;
  if(cmd.startsWith('feature')){if(await storeFeatureAction(cmd,key)){modal.close();await refresh();}return;}
  if(cmd.startsWith('business')){if(await businessAction(cmd,key)){modal.close();await refresh();}return;}
  switch(cmd){
    case 'page':case 'movements':
      s.page=cmd==='page'?key:'Movements';s.product=cmd==='page'?'':key;
      s.category=s.query=s.filter='';s.limit=60;s.offset=0;return refresh();
    case 'more':s.limit+=60;return searchResults();
    case 'offset':s.offset=+key;return inventoryPage();
    case 'logout':
      if(s.cart.length&&!confirm(t('Discard the current sale and sign out?')))return;
      await api('logout',{});signOut();return;
    case 'close':modal.close();return;
    case 'fullscreen':return request('desktop/fullscreen');
    case 'excel':case 'detail':case 'nextRows':case 'pdf':case 'expense':return reportAction(cmd,key);
    case 'hold':case 'resume':case 'add':case 'down':case 'charge':case 'category':case 'clear':case 'print':case 'refund':case 'receipt':
      return registerAction(cmd,key);
    case 'supplierPayment':case 'serials':case 'product':case 'filter':case 'supplier':case 'rename':case 'newOrder':case 'addLine':
    case 'removeLine':case 'order':case 'receive':case 'cancelOrder':update=await inventoryAction(cmd,key,b);break;
    default:update=await adminAction(cmd,key,arg);
  }
  if(update){modal.close();await refresh();}
}
async function submit(form){
  const d=Object.fromEntries(new FormData(form));
  let update;
  switch(form.getAttribute('id')){
    case 'configurationImport':case 'roleSave':case 'roleAssign':
      await configurationSubmit(form,d);await refresh();return;
    case 'auth':
      await api(s.store?'login':'setup',{...d,samples:!!d.samples});
      return refresh();
    case 'holdSale':case 'resumeSale':case 'charge':case 'refund':case 'weight':case 'find':
      if(await registerSubmit(form,d))await refresh();
      return;
    case 'variantForm':case 'warrantyForm':case 'reminderForm':update=await storeFeatureSubmit(form,d);break;
    case 'issueInvoice':case 'findInvoice':case 'customReport':return insightSubmit(form,d);
    case 'supplierPayment':case 'serialChange':case 'purchase':case 'product':case 'supplier':case 'rename':update=await inventorySubmit(form,d);break;
    case 'expense':update=await saveExpense(d);break;
    case 'bulkPriceBatch':case 'stocktakeBatch':case 'catalogImport':case 'receiptDesign':update=await batchSubmit(form,d);break;
    case 'businessSettings':case 'businessCustomer':case 'businessRepayment':case 'businessOffer':update=await businessSubmit(form,d);break;
    default:update=await adminSubmit(form,d);
  }
  if(update){modal.close();await refresh();}
}
let busy=false;
async function run(fn){
  if(busy)return;
  busy=true;document.body.setAttribute('aria-busy','true');
  try{await fn();}catch(e){error(e);}finally{busy=false;document.body.removeAttribute('aria-busy');}
}
document.addEventListener('click',e=>{
  const b=e.target.closest('button[data-do]');
  if(b)run(()=>action(b));
});
document.addEventListener('submit',e=>{e.preventDefault();run(()=>submit(e.target));});
document.addEventListener('change',e=>{
  const el=e.target;
  if(el.id==='language'){setLanguage(el.value);persist()?.catch(error);$('#toast').hidden=true;run(refresh);}
  if(el.name==='movementFilter'){s.product=el.value;s.offset=0;run(inventoryPage);}
  if(el.name==='range'){s.period=s.today.slice(0,{Daily:10,Monthly:7,Yearly:4}[el.value]);run(reports);}
  if(el.id==='period'&&el.value&&el.validity.valid){s.period=el.value;run(reports);}
});
document.addEventListener('input',e=>{
  if(e.target.id==='search'){s.query=e.target.value;s.limit=60;searchResults();}
});
document.addEventListener('keydown',e=>{
  if(desktop&&e.key==='F11'){e.preventDefault();if(!e.repeat)run(()=>request('desktop/fullscreen'));return;}
  if(!s.user||s.page!=='Checkout'||modal.open||busy||e.ctrlKey||e.metaKey||e.altKey)return;
  if(e.key==='F2'){e.preventDefault();$('#search').select();return;}
  if(e.key==='F4'){e.preventDefault();run(()=>registerAction('charge'));return;}
  if(e.key.length===1&&e.target!==$('#search')&&e.target.tagName!=='SELECT')$('#search').focus();
  if(e.key==='Enter'&&e.target===$('#search')){e.preventDefault();scan();}
});
modal.addEventListener('cancel',e=>{if(busy)e.preventDefault();});
modal.addEventListener('close',()=>{if(modal.open)return;modal.innerHTML='';$('#print').innerHTML='';$('#search')?.focus({preventScroll:true});});
run(refresh);

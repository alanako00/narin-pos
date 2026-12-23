import {icon} from './icons.js';
import {picture} from './art.js';

const $ = selector => document.querySelector(selector);
const app=$('#app'), modal=$('#modal');
const esc = s => String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const fmt = v => Number(v).toLocaleString('en-US');
const money = v => fmt(v)+' IQD';
const serial = n => '#'+String(n).padStart(5,'0');
const brand = '<div class="brand"><img src="logo.svg" alt="">Narin <span>POS</span></div>';
const btn = (action,label,cls='',attr='') => `<button type="button" class="${cls}" data-do="${action}" ${attr}>${label}</button>`;
const tool = (action,ic,title) => btn(action,icon(ic),'tool',`title="${title}" aria-label="${title}"`);
const field = (label,name,value='',attrs='required') => `<label>${label}<input name="${name}" value="${esc(value)}" ${attrs}></label>`;
const numberField=(label,name,value,min=0,max=100000000)=>field(label,name,value,`required type="number" min="${min}" max="${max}"`);
const loginFields=`${field('Username','name','','required maxlength="40" autocomplete="username"')}${field('Password','password','','required type="password" maxlength="128" minlength="10" placeholder="At least 10 characters"')}`;
let store,user,products=[],suppliers=[],cart=[],page='Checkout',category='',low=false,query='',receipt;
let month=new Date().toLocaleDateString('sv-SE').slice(0,7);
let notice, busy=false, pending, limit=60;
const countLow=()=>products.filter(p=>p.stock<=p.minimum).length;
const total=()=>cart.reduce((v,p)=>v+p.quantity*p.price,0);
function notify(msg){
  const toast=$('#toast');
  toast.textContent=msg; toast.hidden=false;
  clearTimeout(notice); notice=setTimeout(()=>toast.hidden=true,5000);
}
function error(e){
  const el=modal.open?modal.querySelector('.error'):$('.auth .error');
  if(el) el.textContent=e.message; else notify(e.message);
}
async function api(path,data){
  const response=await fetch('/api/'+path,data===undefined?{}:{
    method:'POST',headers:{'Content-Type':'application/json','X-Narin':'1'},body:JSON.stringify(data)
  }).catch(()=>{throw Error('Connection lost. Check the local server and review receipts before retrying.')});
  if(response.status===401 || response.status===403){location.reload();throw Error('Please sign in again.')}
  if(response.status===429) throw Error('Too many attempts. Try again in a minute.');
  const result=await response.json().catch(()=>null);
  if(!response.ok) throw Error(result?.error||'Check the entered values and try again.');
  return result;
}
function auth(){
  const first=!store;
  app.innerHTML=`<main class="auth">
    <section class="welcome">${brand}<div class="welcomeBody">
      <div class="illustration"><div>${picture('milk')}${picture('bread')}${picture('juice')}</div>
      <div class="crate"><span></span><span></span><span></span></div></div>
      <h1>${first?'Your shop, offline.':esc(store)}</h1>
      <p>Ring up sales, track stock and review your day.<br>Everything stays on this computer.</p></div>
      <div class="local">${icon('shield')} Local database · IQD</div>
    </section>
    <section class="enter"><form id="auth">
      <h2>${first?'Set up your store':'Welcome back'}</h2>
      <p>${first?'Create the owner account for this computer.':'Sign in to open the register.'}</p>
      ${first?field('Store name','store','','required placeholder="My supermarket" maxlength="80" autofocus'):''}
      ${loginFields}
      ${first?'<label class="tick"><input name="samples" type="checkbox"><span>Include 12 sample products<small>Adds editable items to your store inventory.</small></span></label>':''}
      <div class="error" role="alert"></div><button class="primary">${first?'Create store':'Sign in'} ${icon('arrow')}</button>
    </form></section></main>`;
}
function navigation(){
  const pages=user.manager?['Checkout','Inventory','Receipts','Reports','Suppliers','Team','Backups']:['Checkout','Receipts'];
  app.innerHTML=`<div class="layout">
  <aside>${brand}<div class="store">${icon('store')}<strong>${esc(store)}</strong></div>
  <nav>${pages.map(name=>btn('page:'+name,icon(name)+name+(name==='Inventory'&&countLow()?`<b>${countLow()}</b>`:''),page===name?'active':'')).join('')}</nav>
  <footer><div class="avatar">${esc(user.name[0].toUpperCase())}</div><div><strong>${esc(user.name)}</strong><small>${user.manager?'Owner':'Cashier'}</small></div>${tool('logout','logout','Sign out')}</footer>
  </aside>
  <main class="workspace">
  <header><h1>${page}</h1><div class="status"><i></i>Local mode</div><span class="date">${new Date().toLocaleDateString('en-GB',{day:'numeric',month:'short',year:'numeric'})}</span></header>
  <div id="view"></div></main></div>`;
}
const search = placeholder=>`<div class="search">${icon('search',20)}<input id="search" aria-label="${placeholder}" placeholder="${placeholder}" autocomplete="off" value="${esc(query)}">${icon('barcode',23)}</div>`;
function checkout(){
  const options=['',...new Set(products.map(p=>p.category))];
  $('#view').innerHTML=`<div class="checkout"><section class="shelf">
    ${search('Search products or scan a barcode')}
    <div class="chips">${options.map((x,i)=>btn('category:'+i,esc(x||'All products'),x===category?'selected':'')).join('')}</div>
    <div id="grid"></div></section><section class="panel cart" id="cart"></section></div>`;
  grid(); basket(); $('#search').focus();
}
function matches(p){
  const s=query.trim().toLowerCase();
  return (p.name+' '+p.barcode+' '+p.category).toLowerCase().includes(s);
}
function grid(){
  const cards=products.filter(p=>matches(p)&&(!category||p.category===category));
  $('#grid').innerHTML=cards.slice(0,limit).map(p=>btn('add:'+p.id,`<div class="image ${p.art}">${picture(p.art)}
    ${p.stock<=p.minimum?`<small class="tag">${p.stock?'Low stock':'Sold out'}</small>`:''}</div>
    <strong>${esc(p.name)}</strong><div><b>${money(p.price)}</b><span>${icon('plus',16)}</span></div>`,
    'product',p.stock?'':'disabled')).join('')||`<div class="empty">${icon('Inventory',40)}<h3>${products.length?'No matches':'Your shelves are empty'}</h3>
    ${!products.length&&user.manager?btn('product','Add first product','primary'):''}</div>`;
  if(cards.length>limit)$('#grid').insertAdjacentHTML('beforeend',btn('more','Show more products','secondary'));
}
function adjust(id,delta){
  const p=products.find(x=>x.id===id);
  let line=cart.find(x=>x.id===id);
  if(delta>0&&(!p||(line?.quantity||0)>=Math.min(p.stock,10000))) return notify('No more units available.');
  if(!line) {line={...p,quantity:0};cart.push(line);}
  line.quantity+=delta; cart=cart.filter(x=>x.quantity>0);
  basket(); $('#search').focus();
}
function basket(){
  const qty=cart.reduce((n,x)=>n+x.quantity,0);
  $('#cart').innerHTML=`<div class="between"><h2>Current sale <em>${qty}</em></h2>${cart.length?tool('clear','trash','Clear sale'):''}</div>
    <div class="lines">${cart.map(x=>`<div class="line"><div class="between"><strong>${esc(x.name)}</strong><b>${fmt(x.quantity*x.price)}</b></div>
    <div class="between"><small>${money(x.price)} each</small><div class="step">${tool('down:'+x.id,'minus','Remove one')}${x.quantity}${tool('add:'+x.id,'plus','Add one')}</div></div></div>`).join('')||
    `<div class="empty"><div class="round">${icon('basket',38)}</div><h3>No items yet</h3>Scan a barcode or select a product</div>`}</div>
    <div class="totals"><div class="between muted">Items <span>${qty}</span></div><div class="between"><h2>Total</h2><h2>${money(total())}</h2></div>
    <button class="primary" data-do="charge" ${qty?'':'disabled'}>${icon('cash',21)} Take payment</button></div>`;
}
function dialog(title,html,form='',submit='Save'){
  modal.innerHTML=`<div class="between"><h2>${esc(title)}</h2>${tool('close','close','Close')}</div>
  ${form?`<form id="${form}">${html}<div class="error" role="alert"></div><button class="primary">${submit}</button></form>`:html}`;
  if(!modal.open)modal.showModal();
}
function charge(){
  dialog('Cash payment',`<div class="summary">Total due<h1>${money(total())}</h1></div>
    ${numberField('Cash received (IQD)','cash',total(),total(),1000000000000000)}
    <div class="between"><strong>Change</strong><strong id="change">0 IQD</strong></div>
    <label class="tick"><input type="checkbox" name="print" ${localStorage.print==='yes'?'checked':''}>Open print dialog after payment</label>`,
    'charge','Complete sale');
  const cash=$('[name=cash]');cash.focus();cash.select();
  cash.oninput=()=>$('#change').textContent=cash.value>=total()?money(cash.value-total()):'Insufficient cash';
}
async function pay(items,cash,original=null,print=false){
  const body={items,cash,original};
  const key=JSON.stringify(body);
  if(pending?.key!==key)pending={key,id:crypto.randomUUID()};
  const result=await api('pay',{...body,id:pending.id});
  pending=null;
  if(!original)cart=[];
  showReceipt(result,true);
  if(print)window.print();
  await refresh();
}
function showReceipt(r,completed=false){
  receipt=r;
  const refund=!!r.original;
  const paper=`<div class="paper"><h2>${esc(store)}</h2>
    <p>${refund?'Refund':'Sale'} ${serial(r.number)} ${refund?'for '+serial(r.original):''}<br>${stamp(r.occurred)} · ${esc(r.employee)}</p>
    ${r.items.map(x=>`<div class="between"><span>${esc(x.name)}<small>${x.quantity} × ${fmt(x.price)}</small></span><b>${fmt(x.quantity*x.price)}</b></div>`).join('')}
    <div class="between"><strong>${refund?'Cash refunded':'Total'}</strong><strong>${money(r.total)}</strong></div>
    ${refund?'':`<div class="between">Received <b>${money(r.cash)}</b></div><div class="between">Change <b>${money(r.cash-r.total)}</b></div>`}</div>`;
  $('#print').innerHTML=paper;
  dialog(completed?(refund?'Refund complete':'Sale complete'):'Receipt '+serial(r.number),paper+
    `<div class="actions">${btn('print',icon('print')+' Print receipt','primary')}
    ${user.manager&&!refund&&r.items.some(x=>x.returned<x.quantity)?btn('refund','Return items','secondary'):''}</div>`);
}
function refund(){
  dialog('Return items',`<p>Choose quantities from ${serial(receipt.number)}. Returned items go back into stock.</p>
    ${receipt.items.map(x=>numberField(esc(x.name)+' · '+(x.quantity-x.returned)+' available',x.id,0,0,x.quantity-x.returned)).join('')}
    <strong id="due">Refund 0 IQD</strong>`,'refund','Confirm cash refund');
  $('#refund').oninput=()=>$('#due').textContent='Refund '+money(receipt.items.reduce((n,x)=>n+x.price*Number($('#refund').elements[x.id].value),0));
}

const stamp=s=>new Date(s).toLocaleString('en-GB',{dateStyle:'medium',timeStyle:'short'});
const table=(headers,rows)=>`<div class="panel scroll"><table><thead><tr>${headers.map(x=>`<th>${x}</th>`).join('')}</tr></thead><tbody>${rows.map(row=>`<tr>${row.map(v=>`<td>${v}</td>`).join('')}</tr>`).join('')||`<tr><td colspan="${headers.length}" class="muted">No records to show</td></tr>`}</tbody></table></div>`;
const toolbar=(title,action,text)=>`<div class="between bar"><h2>${title}</h2>${btn(action,icon('plus')+text,'primary')}</div>`;
function inventory(){
  const filtered=products.filter(x=>matches(x)&&(!low||x.stock<=x.minimum));
  $('#stock').innerHTML=table(['Product','Category','Cost (IQD)','Price (IQD)','In stock','Supplier',''],
    filtered.slice(0,limit).map(p=>[
      `<strong>${esc(p.name)}</strong><small>${esc(p.barcode)}</small>`,esc(p.category),fmt(p.cost),fmt(p.price),
      `<b class="${p.stock<=p.minimum?'warn':''}">${fmt(p.stock)}</b>`,esc(suppliers.find(s=>s.id===p.supplier)?.name||'—'),
      tool('product:'+p.id,'edit','Edit product')]));
  if(filtered.length>limit)$('#stock').insertAdjacentHTML('beforeend',btn('more','Show more products','secondary'));
}
function productForm(id){
  const p=products.find(x=>x.id===id);
  dialog(p?'Edit product':'Add product',`${field('Product name','name',p?.name,'required maxlength="80"')}
    <div class="pair">${field('Barcode','barcode',p?.barcode,'required maxlength="64"')}${field('Category','category',p?.category,'required list="categories" maxlength="40"')}</div>
    <datalist id="categories">${[...new Set(products.map(x=>x.category))].map(x=>`<option value="${esc(x)}"></option>`).join('')}</datalist>
    <div class="pair">${numberField('Unit cost (IQD)','cost',p?.cost)}${numberField('Sale price (IQD)','price',p?.price,1)}</div>
    <div class="pair">${numberField('Stock on hand','stock',p?.stock??0,0,1000000)}${numberField('Low-stock level','minimum',p?.minimum??5,0,1000000)}</div>
    <label>Supplier<select name="supplier"><option value="">None</option>${suppliers.map(s=>`<option value="${esc(s.id)}" ${s.id===p?.supplier?'selected':''}>${esc(s.name)}</option>`).join('')}</select></label>
    <input type="hidden" name="id" value="${p?.id||''}"><input type="hidden" name="revision" value="${p?.revision||0}">`,'product','Save product');
}
async function history(number=''){
  const records=await api('receipts'+(number?'?number='+Number(number):''));
  $('#records').innerHTML=table(['Receipt','Date and time','Cashier','Type','Total',''],records.map(x=>[
    serial(x.number),stamp(x.occurred),esc(x.employee),x.original?'Refund for '+serial(x.original):'Sale',
    money(x.original?-x.total:x.total),btn('receipt:'+x.id,'View','secondary')]));
}
async function reports(){
  const days=await api('reports/'+month);
  const sum=k=>days.reduce((n,d)=>n+d[k],0);
  $('#report').innerHTML=`<div class="stats">${[['Revenue','revenue'],['Refunds','refunds'],['Net sales','net'],['Gross profit','profit']].map(([title,k])=>`<div class="panel">${title}<h2>${money(sum(k))}</h2></div>`).join('')}</div>
    ${table(['Day','Sales','Revenue','Refunds','Net sales','Net cost','Gross profit'],days.map(d=>[d.day,d.sales,fmt(d.revenue),fmt(d.refunds),fmt(d.net),fmt(d.cost),`<b>${fmt(d.profit)}</b>`]))}
    <p>Amounts in IQD. Gross profit uses the unit cost saved at checkout. Refunds reduce profit on the return date. Expenses are excluded.</p>`;
}
async function refresh(){
  products=await api('products');
  navigation();
  const view=$('#view');
  switch(page){
    case 'Checkout': checkout(); break;
    case 'Inventory':
      suppliers=await api('suppliers');
      view.innerHTML=toolbar(products.length+' products','product','Add product')+
        `<div class="filters">${search('Search inventory')}${btn('low','Low stock · '+countLow(),low?'selected':'secondary')}</div><div id="stock"></div>`;
      inventory();break;
    case 'Receipts':
      view.innerHTML=`<div class="between bar"><h2>Recent transactions</h2>
        <form id="find"><input type="number" min="1" name="number" placeholder="Receipt number" aria-label="Receipt number"><button class="secondary">Find</button></form></div>
        <div id="records"></div><p>Showing up to 100 recent transactions. Enter a receipt number to find an older sale.</p>`;
      await history();break;
    case 'Reports':
      view.innerHTML=`<div class="between bar"><h2>Monthly overview</h2><input type="month" id="month" aria-label="Month" value="${month}"></div><div id="report"></div>`;
      await reports();break;
    case 'Suppliers':
      suppliers=await api('suppliers');
      view.innerHTML=toolbar('Supplier directory','supplier','Add supplier')+table(['Name','Phone','Products',''],suppliers.map(s=>[
        esc(s.name),esc(s.phone),products.filter(p=>p.supplier===s.id).length,tool('supplier:'+s.id,'edit','Edit supplier')]));
      break;
    case 'Team':{
      const members=await api('team');
      view.innerHTML=toolbar('Staff accounts','cashier','Add cashier')+table(['Username','Role','Status',''],members.map(m=>[
        esc(m.name),m.manager?'Owner':'Cashier',m.active?'Active':'Disabled',
        m.manager?'':btn('toggle:'+m.id+':'+!m.active,m.active?'Disable':'Enable','secondary')]))+
        '<p>Cashiers can sell products, view receipts and print copies. Only the owner can refund sales and manage the store.</p>';
      break;
    }
    case 'Backups':
      view.innerHTML=`<article class="panel"><div class="round">${icon('Backups',32)}</div><h2>Local backups</h2>
      <p>Narin saves a snapshot before the first change each day after setup. Create another at closing time to include today’s sales.</p>
      <p>Copy backups to a separate, protected drive. Anyone with the database file can read your store data.</p>
      ${btn('backup','Create backup','primary')}<p id="backupPath"></p></article>`;
  }
}
async function action(value){
  const [cmd,id,arg]=value.split(':');
  switch(cmd){
    case 'page':page=id;category=query='';low=false;limit=60;return refresh();
    case 'more':limit+=60;return page==='Checkout'?grid():inventory();
    case 'logout':
      if(cart.length&&!confirm('Discard the current sale and sign out?'))return;
      await api('logout',{});location.reload();break;
    case 'close':modal.close();break;
    case 'category':limit=60;category=['',...new Set(products.map(p=>p.category))][id];checkout();break;
    case 'add':adjust(id,1);break;
    case 'down':adjust(id,-1);break;
    case 'clear':if(confirm('Clear all items from this sale?')){cart=[];basket();}break;
    case 'charge':charge();break;
    case 'print':window.print();break;
    case 'refund':refund();break;
    case 'receipt':showReceipt(await api('receipts/'+id));break;
    case 'product':productForm(id);break;
    case 'low':low=!low;return refresh();
    case 'cashier':dialog('New cashier',loginFields,'team','Create account');break;
    case 'supplier':{
      const s=suppliers.find(x=>x.id===id);
      dialog(s?'Edit supplier':'New supplier',field('Name','name',s?.name)+field('Phone','phone',s?.phone,'maxlength="40"')+
        `<input type="hidden" name="id" value="${esc(id)}">`,'supplier','Save supplier');break;
    }
    case 'toggle':await api('team/'+id+'/'+arg,{});return refresh();
    case 'backup':$('#backupPath').textContent='Verified backup saved to '+(await api('backup',{})).path;break;
  }
}
async function submit(form){
  const d=Object.fromEntries(new FormData(form));
  switch(form.getAttribute('id')){
    case 'auth':
      await api(store?'login':'setup',{...d,samples:!!d.samples});return boot();
    case 'charge':
      localStorage.print=d.print?'yes':'no';
      return pay(cart.map(({id,quantity,price})=>({id,quantity,price})),+d.cash,null,!!d.print);
    case 'refund':{
      const items=receipt.items.map(x=>({id:x.id,quantity:+d[x.id],price:x.price})).filter(x=>x.quantity);
      if(!items.length)throw Error('Select at least one item.');
      return pay(items,0,receipt.id);
    }
    case 'find':return history(d.number);
    case 'product':
      for(const k of ['price','cost','minimum','stock','revision']) d[k]=+d[k];
      await api('products',{...d,id:d.id||null,supplier:d.supplier||null});
      if(cart.some(x=>x.id===d.id)){
        cart=cart.filter(x=>x.id!==d.id);
        notify('Edited item removed from current sale. Scan it again.');
      }
      category=query='';break;
    case 'supplier':await api('suppliers',{...d,id:d.id||null});break;
    case 'team':await api('team',d);break;
  }
  modal.close();await refresh();
}
async function run(fn){
  if(busy)return;
  busy=true;
  try{await fn();}catch(e){error(e);}finally{busy=false;}
}
document.addEventListener('click',e=>{
  const b=e.target.closest('button[data-do]');
  if(b)run(()=>action(b.dataset.do));
});
document.addEventListener('submit',e=>{e.preventDefault();run(()=>submit(e.target));});
document.addEventListener('change',e=>{
  if(e.target.id==='month'&&e.target.value){month=e.target.value;run(reports);}
});
document.addEventListener('input',e=>{
  if(e.target.id==='search'){
    query=e.target.value;limit=60;
    if(page==='Checkout')grid();else inventory();
  }
});
document.addEventListener('keydown',e=>{
  if(!user||page!=='Checkout'||modal.open||busy||e.ctrlKey||e.metaKey||e.altKey)return;
  if(e.key.length===1&&e.target!==$('#search'))$('#search').focus();
  if(e.key==='Enter'&&e.target===$('#search')){
    e.preventDefault();
    const match=products.find(p=>p.barcode===query.trim());
    if(!match){$('#search').select();return notify('Barcode not found.');}
    query=category='';checkout();adjust(match.id,1);
  }
});
modal.addEventListener('cancel',e=>{if(busy)e.preventDefault();});
modal.addEventListener('close',()=>{modal.innerHTML='';$('#print').innerHTML='';$('#search')?.focus();});
async function boot(){
  ({store,user}=await api('state'));
  if(!user)auth();else await refresh();
}
run(boot);

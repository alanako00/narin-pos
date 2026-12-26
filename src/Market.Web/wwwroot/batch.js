import {desktop,request,setCart} from './platform.js';
import {$,state as s,t,esc,btn,field,num,select,dialog,table,api,money,units,qty,rawQty,limits,notify} from './ui.js';

let proposal=[], counts=new Map(), importValid=false, designLogo=null, revision=0;
const productOptions=()=>s.products.map(p=>[p.id,p.name+' · '+p.barcode]);
const byId=id=>s.products.find(p=>p.id===id);
function invalidate(){revision++;proposal=[];importValid=false;const target=$('#batchPreview');if(target)target.innerHTML='';}
function fileBase64(file,max){
  if(!file||file.size>max)throw Error('File is too large or missing.');
  return new Promise((resolve,reject)=>{
    const reader=new FileReader();
    reader.onload=()=>resolve(String(reader.result).split(',')[1]);
    reader.onerror=()=>reject(Error('Cannot read file.'));
    reader.readAsDataURL(file);
  });
}
function removeChanged(items){
  const ids=new Set(items.map(p=>p.id));
  const before=s.cart.length;s.cart=s.cart.filter(p=>!ids.has(p.id));
  if(s.cart.length!==before){setCart(!!s.cart.length);notify('Edited item removed from current sale. Scan it again.');}
}
function bulk(){
  invalidate();
  const scopes=[['all','All products'],['selected','Selected products'],['category','Category'],['brand','Brand'],['supplier','Supplier']];
  dialog('Bulk price updates',
    select('scope',scopes.map(([k,v])=>[k,t(v)]),'all')+'<div id="batchGroup"></div>'+
    select('method',[['increasePercent','Increase by percentage'],['decreasePercent','Decrease by percentage'],['increaseFixed','Increase by IQD'],['decreaseFixed','Decrease by IQD'],['margin','Target gross margin (%)']].map(([k,v])=>[k,t(v)]))+
    num('Amount','amount',10,0,limits.unitPrice,0.01)+btn('batchPricePreview','Preview changes','secondary')+'<div id="batchPreview"></div>','bulkPriceBatch','Apply price changes');
  const form=$('#bulkPriceBatch');
  function scope(){
    const mode=form.elements.scope.value;
    const options=mode==='selected'?productOptions():mode==='supplier'?s.suppliers.map(x=>[x.id,x.name]):
      [...new Set(s.products.map(p=>p[mode]).filter(Boolean))].map(x=>[x,x]);
    $('#batchGroup').innerHTML=mode==='all'?'':select('group',options,'',mode==='selected'?'multiple size="7"':'');
    invalidate();
  }
  form.elements.scope.onchange=scope;form.oninput=invalidate;scope();
}
async function pricePreview(){
  const form=$('#bulkPriceBatch'),scope=form.elements.scope.value,group=form.elements.group;
  const ids=scope==='all'?s.products.map(p=>p.id):scope==='selected'?[...group.selectedOptions].map(x=>x.value):
    s.products.filter(p=>p[scope]===group.value).map(p=>p.id);
  const start=revision;
  const result=await api('products/prices',{products:ids,method:form.elements.method.value,amount:Number(form.elements.amount.value)});
  if(start!==revision)return;
  proposal=result;
  $('#batchPreview').innerHTML=table(['Product','Barcode','Old price','New price'],
    proposal.map(p=>[esc(p.name),esc(p.barcode),money(byId(p.id).price),money(p.price)]));
}
function stocktaking(){
  counts=new Map();
  dialog('Stocktaking',field('Barcode','scan','','autocomplete="off"')+
    select('product',s.products.filter(p=>p.trackStock!==false).map(p=>[p.id,p.name+' · '+p.barcode]))+num('Actual count','count',0,0,limits.stock,0.001)+
    btn('batchSetCount','Set count','secondary')+'<div id="batchPreview"></div>','stocktakeBatch','Complete stocktaking');
  const form=$('#stocktakeBatch');
  form.elements.scan.onkeydown=e=>{
    if(e.key!=='Enter')return;e.preventDefault();
    const p=s.products.find(p=>p.trackStock!==false&&p.barcode===form.elements.scan.value.trim());
    if(!p){notify('Barcode not found.');return;}
    form.elements.product.value=p.id;
    if(p.weighted){form.elements.count.value=qty(counts.get(p.id)||0,p);form.elements.count.focus();form.elements.count.select();}
    else{try{setCount(p,(counts.get(p.id)||0)+1);form.elements.scan.value='';form.elements.scan.focus();}catch(e){notify(e.message);}}
  };
  form.elements.product.onchange=()=>{const p=byId(form.elements.product.value);form.elements.count.value=qty(counts.get(p.id)||0,p);};
  form.elements.scan.focus();
}
function setCount(p,n){
  if(!p||!Number.isInteger(n)||n<0||n>limits.stock)throw Error('Check product quantities and duplicates.');
  counts.set(p.id,n);
  $('#batchPreview').innerHTML=table(['Product','Recorded stock','Actual count','Difference','Cost difference',''],[...counts].map(([id,count])=>{
    const item=byId(id),diff=count-item.stock;
    return [esc(item.name),esc(units(item.stock,item)),esc(units(count,item)),esc(units(diff,item)),money(Math.round(diff*(item.cost||0)/(item.weighted?1000:1))),btn('batchRemoveCount:'+id,'Remove','secondary')];
  }));
}
function importExcel(){
  invalidate();
  dialog('Import Excel',`<p>${t('Download the template. Format barcode cells as text. Stock is an absolute count.')}</p>`+
    (desktop?btn('batchTemplate','Download template','secondary'):`<a class="secondary" href="/api/products/template" download>${t('Download template')}</a>`)+
    field('Excel workbook','workbook','','type="file" accept=".xlsx" required')+
    `<label class="tick"><input type="checkbox" name="update">${t('Update existing products by barcode')}</label>`+
    btn('batchImportPreview','Preview changes','secondary')+'<div id="batchPreview"></div>','catalogImport','Import products');
  $('#catalogImport').onchange=invalidate;
}
async function importPreview(){
  const start=revision;
  const form=$('#catalogImport');
  const workbook=await fileBase64(form.elements.workbook.files[0],20000000);
  const rows=await api('products/import-preview',{workbook,updateExisting:form.elements.update.checked});
  if(start!==revision)return;
  proposal=rows.filter(r=>r.product).map(r=>r.product);importValid=proposal.length>0&&!rows.some(r=>r.error);
  $('#batchPreview').innerHTML=table(['Row','Barcode','Product','Stock','Price (IQD)','Action'],rows.map(r=>[
    r.row,esc(r.barcode),esc(r.name),r.product?esc(units(r.product.stock,r.product)):'',r.product?money(r.product.price):'',esc(t(r.error||r.action))]));
}
async function stockHistory(id){
  if(id){
    const lines=await api('stocktakes/'+id);
    dialog('Stocktake details',table(['Product','Barcode','Recorded stock','Actual count','Difference','Unit cost','Cost difference'],
      lines.map(x=>[esc(x.name),esc(x.barcode),units(x.previous,x),units(x.actual,x),units(x.actual-x.previous,x),money(x.cost),money(x.value)]))+
      btn('batchStockHistory','Stocktake history','secondary'));
  }else{
    const rows=await api('stocktakes');
    dialog('Stocktake history',table(['Date and time','Employee','Counted products',''],rows.map(x=>[
      esc(new Date(x.occurred).toLocaleString()),esc(x.employee),x.products,btn('batchStockHistory:'+x.id,'View','secondary')])));
  }
}
export function receiptLogo(logo){return logo?`data:image/${logo.startsWith('iVBOR')?'png':'jpeg'};base64,${logo}`:'logo.svg';}
export async function receiptDesign(){
  const settings=await api('receipt-settings');designLogo=settings.logo;
  $('#view').innerHTML=`<div class="panel"><form id="receiptDesign">${field('Receipt title (optional)','title',settings.title,'maxlength="80"')}
    ${field('Address','address',settings.address,'maxlength="160"')}${field('Phone','phone',settings.phone,'maxlength="60"')}
    ${field('Receipt footer','footer',settings.footer,'maxlength="160"')}${field('Choose logo','logo','','type="file" accept="image/png,image/jpeg"')}
    ${btn('batchDefaultLogo','Default logo','secondary')}<div class="paper" id="designPreview"></div><div class="error"></div><button class="primary">${t('Save')}</button></form></div>`;
  const form=$('#receiptDesign');
  function preview(){ $('#designPreview').innerHTML=`<img width="80" alt="" src="${receiptLogo(designLogo)}"><h2>${esc(form.elements.title.value||s.store)}</h2><p>${esc(form.elements.address.value)}<br>${esc(form.elements.phone.value)}</p><p>${esc(form.elements.footer.value)}</p>`; }
  form.oninput=preview;
  form.elements.logo.onchange=async()=>{try{const f=form.elements.logo.files[0];if(f){if(!['image/png','image/jpeg'].includes(f.type))throw Error('Choose PNG or JPEG.');designLogo=await fileBase64(f,1048576);preview();}}catch(e){notify(e.message);}};
  preview();return true;
}
export async function batchAction(cmd,key){
  switch(cmd){
    case 'batchPrices':bulk();break;
    case 'batchPricePreview':await pricePreview();break;
    case 'batchStocktake':stocktaking();break;
    case 'batchStockHistory':await stockHistory(key);break;
    case 'batchSetCount':{const f=$('#stocktakeBatch'),p=byId(f.elements.product.value);const value=f.elements.count.value;
      const raw=Number(value)*(p?.weighted?1000:1);
      if(!value.trim()||Math.abs(raw-Math.round(raw))>0.000001)throw Error('Check product quantities and duplicates.');
      setCount(p,Math.round(raw));break;}
    case 'batchRemoveCount':counts.delete(key);if(counts.size){const [id,n]=counts.entries().next().value;setCount(byId(id),n);}else $('#batchPreview').innerHTML='';break;
    case 'batchImport':importExcel();break;
    case 'batchTemplate':await request('desktop/catalog-template');break;
    case 'batchImportPreview':await importPreview();break;
    case 'batchDefaultLogo':designLogo=null;$('#receiptDesign').elements.logo.value='';$('#receiptDesign').oninput();break;
  }
}
export async function batchSubmit(form,d){
  switch(form.id){
    case 'bulkPriceBatch':
      if(!proposal.length)throw Error('Preview changes first.');
      if(!confirm(t('Apply price changes')+'?'))return false;
      await api('products/batch',proposal);removeChanged(proposal);break;
    case 'stocktakeBatch':{
      if(!counts.size)throw Error('Enter at least one count.');
      if(!confirm(t('Complete stocktaking')+'?'))return false;
      const rows=[...counts].map(([id,quantity])=>({product:id,revision:byId(id).revision,quantity}));
      await api('products/stocktake',rows);removeChanged(rows.map(x=>({id:x.product})));break;}
    case 'catalogImport':
      if(!importValid)throw Error('Preview a valid workbook first.');
      if(!confirm(t('Import products')+'?'))return false;
      await api('products/batch',proposal);removeChanged(proposal);break;
    case 'receiptDesign':
      await api('receipt-settings',{title:d.title,address:d.address,phone:d.phone,footer:d.footer,logo:designLogo});break;
  }
  return true;
}

import {desktop,request} from './platform.js';
import {icon} from './icons.js';
import {t,lang} from './languages.js';
export {t,lang,icon};
export const $=s=>document.querySelector(s), app=$('#app'),modal=$('#modal');
export const state={store:null,user:null,products:[],cart:[],page:'Checkout',query:'',category:'',limit:60,offset:0,filter:'',shifts:[],suppliers:[],period:'',product:''};
// Mirrors StoreLimits in the shared database service.
export const limits={stock:10000000,unitPrice:500000000,pieces:100000,lines:1000,sale:5000000000000000,tender:8000000000000000,openingExpense:100000000000000};
export const esc=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
export const fmt=v=>Number(v).toLocaleString('en-US',{maximumFractionDigits:3});
export const money=v=>fmt(v)+' '+t('IQD');
export const serial=n=>'#'+String(n).padStart(5,'0');
export const stamp=s=>new Date(s).toLocaleString(lang==='en'?'en-GB':lang,{dateStyle:'medium',timeStyle:'short'});
export const units=(n,p)=>p.weighted?fmt(n/1000)+' '+t('kg'):fmt(n)+(p.unitLabel?' '+p.unitLabel:'');
export const qty=(n,p)=>p.weighted?Number(n)/1000:Number(n);
export const rawQty=(n,p)=>Math.round(Number(n)*(p.weighted?1000:1));
export const lineValue=(q,price,p)=>p.weighted?Math.floor((q*price+500)/1000):q*price;
export const id=()=>crypto.randomUUID?.()??'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g,c=>{
  const n=crypto.getRandomValues(new Uint8Array(1))[0]&15;return (c==='x'?n:(n&3)|8).toString(16);
});
export const btn=(action,label,cls='',attr='')=>`<button type="button" class="${cls}" data-do="${esc(action)}" ${attr}>${t(label)}</button>`;
export const tool=(action,ic,title)=>btn(action,icon(ic),'tool',`title="${t(title)}" aria-label="${t(title)}"`);
export const field=(label,name,value='',attrs='required')=>`<label>${t(label)}<input name="${name}" value="${esc(value)}" ${attrs}></label>`;
export const num=(label,name,value,min=0,max=limits.unitPrice,step=1)=>field(label,name,value,`required type="number" min="${min}" max="${max}" step="${step}"`);
export const pass=(label,name='password')=>field(label,name,'','required type="password" maxlength="128" minlength="10" autocomplete="new-password"');
export const hidden=(name,v)=>`<input type="hidden" name="${name}" value="${esc(v)}">`;
export const tick=(name,label,on=false)=>`<label class="tick"><input type="checkbox" name="${name}" ${on?'checked':''}>${t(label)}</label>`;
export const select=(name,options,v='',attrs='')=>`<select name="${name}" aria-label="${esc(t(name))}" ${attrs}>${options.map(([k,title])=>`<option value="${esc(k)}" ${k===v?'selected':''}>${esc(title)}</option>`).join('')}</select>`;
export const table=(headers,rows)=>`<div class="panel scroll"><table><thead><tr>${headers.map(x=>`<th>${t(x)}</th>`).join('')}</tr></thead><tbody>${rows.map(row=>`<tr>${row.map(v=>`<td>${v}</td>`).join('')}</tr>`).join('')||`<tr><td colspan="${headers.length}" class="muted">${t('No records to show')}</td></tr>`}</tbody></table></div>`;
export const toolbar=(title,buttons='')=>`<div class="between bar"><h2>${t(title)}</h2><div class="buttons">${buttons}</div></div>`;
export const search=title=>`<div class="search">${icon('search',20)}<input id="search" aria-label="${t(title)}" placeholder="${t(title)}" autocomplete="off" value="${esc(state.query)}">${icon('barcode',23)}</div>`;
export const serialField=(p,count)=>`<label>${esc(p.name)} × ${count} · ${t('One serial per line')}<textarea dir="ltr" rows="3" name="sn-${esc(p.id)}"></textarea></label>`;
export const serialCodes=value=>value?.split(/\r?\n/).map(s=>s.trim()).filter(Boolean);
export const matches=p=>[p.name,p.barcode,p.category,p.brand,p.family,p.choice].join(' ').toLowerCase().includes(state.query.trim().toLowerCase());
export const expired=p=>p.expiry&&p.expiry<state.today;
export const find=id=>state.products.find(x=>x.id===id);
export const languageMenu=()=>select('Language',[['en','English'],['ckb','کوردی'],['ar','العربية']],lang,'id="language"');
export function dialog(title,html,form='',submit='Save'){
  modal.innerHTML=`<div class="between"><h2>${esc(t(title))}</h2>${tool('close','close','Close')}</div>
  ${form?`<form id="${form}">${html}<div class="error" role="alert"></div><button class="primary">${t(submit)}</button></form>`:html}`;
  if(!modal.open)modal.showModal();
}
let timer;
export function notify(message){
  const toast=$('#toast');
  toast.textContent=t(message);toast.hidden=false;
  clearTimeout(timer);timer=setTimeout(()=>toast.hidden=true,5500);
}
export function error(e){
  const el=modal.open?modal.querySelector('.error'):$('.auth .error');
  if(el)el.textContent=t(e.message);else notify(e.message);
}
export async function api(path,data){
  if(desktop)return request(path,data);
  const response=await fetch('/api/'+path,data===undefined?{}:{
    method:'POST',headers:{'Content-Type':'application/json','X-Narin':'1'},body:JSON.stringify(data)
  }).catch(()=>{throw Error('Connection lost. Check receipts before retrying.')});
  if(response.status===401){location.reload();throw Error('Sign in');}
  if(response.status===429)throw Error('Too many attempts. Try again in a minute.');
  const result=await response.json().catch(()=>null);
  if(!response.ok)throw Error(result?.error||'Check the entered values and try again.');
  return result;
}

export const can=action=>state.access?.actions.includes(action)===true;

// The standalone build uses an in-process native message channel. Web builds
// retain cookie authentication, browser storage and the existing HTTP API.
export const desktop=!!window.NARIN_DESKTOP_BUILD;
const boot=window.NarinStart;
delete window.NarinStart;
export const prefs=desktop?boot.prefs:localStorage;
export const transient=desktop?{removeItem(k){delete this[k];}}:sessionStorage;
let seq=0;
const pending=new Map();
if(desktop){
  window.external.receiveMessage(encoded=>{
    const bytes=Uint8Array.from(atob(encoded),c=>c.charCodeAt(0));
    const reply=JSON.parse(new TextDecoder().decode(bytes));
    const call=pending.get(reply.seq);
    if(!call)return;
    pending.delete(reply.seq);
    if(reply.expired)signOut();
    if(reply.error)call.reject(Error(reply.error));
    else call.resolve(reply.result);
  });
}
export function request(path,data){
  return new Promise((resolve,reject)=>{
    const id=++seq;
    pending.set(id,{resolve,reject});
    try{window.external.sendMessage(JSON.stringify({key:boot.key,seq:id,path,data}));}
    catch(e){pending.delete(id);reject(e);}
  });
}
export function signOut(){
  transient.removeItem('pending');
  if(desktop)window.dispatchEvent(new Event('narin-signout'));
  else location.reload();
}
export function persist(){
  if(desktop)return request('desktop/preferences',prefs);
}
export function setCart(open){
  if(desktop)request('desktop/cart',open);
}

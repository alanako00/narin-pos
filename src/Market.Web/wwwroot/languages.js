import {prefs} from './platform.js';
// English source | Arabic | Sorani Kurdish
const words=new Map(window.NarinWords.trimEnd().split('\n').map(line=>{const [key,ar,ckb]=line.split('|');return [key,{ar,ckb}]}));
export let lang='en';
export function setLanguage(value){
  lang=['ar','ckb'].includes(value)?value:'en';
  document.documentElement.lang=lang;
  document.dir=lang==='en'?'ltr':'rtl';
  prefs.language=lang;
}
setLanguage(prefs.language);
export const t=key=>words.get(key)?.[lang]??key;

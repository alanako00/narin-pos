import {desktop,request} from './platform.js';
import {t,fmt} from './ui.js';

// Browser canvas supplies local Arabic/Sorani shaping. Each page is a JPEG embedded
// in a standard PDF. Workbook export retains editable numeric and text cells.
export async function savePDF(store,period,blocks){
  await document.fonts.ready;
  const canvas=document.createElement('canvas');
  canvas.width=1684;canvas.height=1190;
  const c=canvas.getContext('2d'),rtl=document.dir==='rtl';
  c.direction=rtl?'rtl':'ltr';
  const chunks=[],offsets=[0],pages=[];
  let size=0;
  function push(x){
    const part=typeof x==='string'?new TextEncoder().encode(x):x;
    size+=part.length;chunks.push(part);
  }
  function start(n){offsets[n]=size;push(n+' 0 obj\n');}
  function object(n,body){start(n);push(body+'\nendobj\n');}
  push('%PDF-1.4\n');
  object(1,'<< /Type /Catalog /Pages 2 0 R >>');
  function text(label,x,y,w,color='#19332c',font='22px sans-serif'){
    c.font=font;c.fillStyle=color;c.textAlign=rtl?'right':'left';
    c.fillText(String(label),rtl?1684-x:x,y,w);
  }
  for(const [title,headers,rows] of blocks){
    const width=1564/headers.length;
    for(let at=0;at<Math.max(1,rows.length);at+=19){
      c.fillStyle='white';c.fillRect(0,0,1684,1190);
      text(store+'   /   '+period,60,70,1300,'#007e62','bold 32px sans-serif');
      text(t(title)+'   ·   '+t('IQD'),60,132,1564,'#19332c','bold 38px sans-serif');
      c.fillStyle='#174638';c.fillRect(60,166,1564,54);
      headers.forEach((head,i)=>text(t(head),70+i*width,202,width-20,'white','bold 22px sans-serif'));
      rows.slice(at,at+19).forEach((row,j)=>{
        const y=220+46*j;
        if(j%2===0){c.fillStyle='#edf6f2';c.fillRect(60,y,1564,46);}
        row.forEach((value,i)=>text(typeof value==='number'?fmt(value):value,70+i*width,y+31,width-20));
      });
      if(!rows.length)text(t('No records to show'),70,260,1000);
      text('Narin POS    /    '+(pages.length+1),60,1150,900,'#526b63');
      const jpeg=await new Promise(resolve=>canvas.toBlob(resolve,'image/jpeg',.92));
      const n=3+pages.length*3;
      pages.push(n+' 0 R');
      object(n,`<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 595] /Resources << /XObject << /P ${n+1} 0 R >> >> /Contents ${n+2} 0 R >>`);
      start(n+1);
      push(`<< /Type /XObject /Subtype /Image /Width 1684 /Height 1190 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${jpeg.size} >>\nstream\n`);
      push(new Uint8Array(await jpeg.arrayBuffer()));push('\nendstream\nendobj\n');
      const paint='q 842 0 0 595 0 0 cm /P Do Q';
      object(n+2,`<< /Length ${paint.length} >>\nstream\n${paint}\nendstream`);
    }
  }
  object(2,`<< /Type /Pages /Kids [${pages.join(' ')}] /Count ${pages.length} >>`);
  const cross=size;
  push('xref\n0 '+offsets.length+'\n0000000000 65535 f \n');
  for(const x of offsets.slice(1))push(String(x).padStart(10,'0')+' 00000 n \n');
  push(`trailer\n<< /Size ${offsets.length} /Root 1 0 R >>\nstartxref\n${cross}\n%%EOF\n`);
  if(desktop){
    const content=await new Promise((resolve,reject)=>{
      const reader=new FileReader();
      reader.onerror=()=>reject(reader.error);
      reader.onload=()=>resolve(reader.result.split(',')[1]);
      reader.readAsDataURL(new Blob(chunks,{type:'application/pdf'}));
    });
    return request('desktop/pdf',{period,content});
  }
  const link=document.createElement('a');
  link.href=URL.createObjectURL(new Blob(chunks,{type:'application/pdf'}));
  link.download='Narin-'+period+'.pdf';link.click();setTimeout(()=>URL.revokeObjectURL(link.href),60000);
}

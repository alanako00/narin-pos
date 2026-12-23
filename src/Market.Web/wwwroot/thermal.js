import {request} from './platform.js';

// Draw the localized receipt with the system text shaper so names, Arabic
// and Kurdish print the same way on devices without matching code pages.
export async function directPrint(paper,width){
  const lines=[];
  for(const row of paper.children){
    if(row.matches('h2,p'))lines.push(...row.innerText.split('\n'));
    else{
      const left=row.firstChild;
      const right=row.lastElementChild.textContent;
      if(left.querySelector?.('small')){
        lines.push(left.firstChild.textContent);
        lines.push(left.querySelector('small').textContent+'   =   '+right);
      }else lines.push(left.textContent.trim()+'    '+right);
    }
  }
  const canvas=document.createElement('canvas');
  const step=width===384?32:38;
  if(lines.length*step>24000)throw Error('Use the print dialog for this receipt.');
  canvas.width=width;canvas.height=step;
  const ctx=canvas.getContext('2d',{willReadFrequently:true});
  ctx.textAlign='center';ctx.textBaseline='middle';ctx.direction=document.dir;
  let bits='';
  for(const [index,line] of lines.entries()){
    ctx.fillStyle='white';ctx.fillRect(0,0,width,step);
    ctx.fillStyle='black';ctx.font=(index?'':'bold ')+(step-10)+'px sans-serif';
    ctx.fillText(line,width/2,step/2,width-14);
    const pixels=ctx.getImageData(0,0,width,step).data;
    for(let at=0;at<pixels.length;at+=32){
      let b=0;
      for(let i=0;i<8;i++)if(pixels[at+4*i]<160)b|=128>>i;
      bits+=String.fromCharCode(b);
    }
  }
  await request('desktop/print',{width,bitmap:btoa(bits)});
}

import {desktop,request,signOut} from './platform.js';
import {$,state as s,can,t,esc,btn,tool,icon,fmt,money,stamp,num,field,pass,hidden,dialog,api,table,toolbar,notify,limits} from './ui.js';

export const role=m=>m.owner?'Owner':m.manager?'Manager':'Cashier';
const password=()=>pass('Current password','current');
export function adminAction(cmd,key,arg){
  switch(cmd){
    case 'folder':return request('desktop/folder').then(folder=>{if(folder)$('#backup').elements.folder.value=folder;});
    case 'openShift':dialog('Open shift',num('Starting cash','amount',0,0,limits.openingExpense),'openShift','Open shift');break;
    case 'closeShift':{
      const shift=s.shifts.find(x=>x.id===key);
      dialog('Close shift',hidden('reference',key)+`<div class="summary">${esc(shift.name)} · ${t('Expected')}<h2>${money(shift.expected)}</h2></div>`+
        num('Counted','amount','',0,limits.tender)+'<strong id="variance"></strong>','closeShift','Close shift');
      $('[name=amount]').oninput=e=>$('#variance').textContent=t('Difference')+' '+money(e.target.value-shift.expected);
      break;
    }
    case 'staff':dialog(key==='manager'?'New manager':'New cashier',hidden('role',key)+field('Username','name')+pass('Password')+
      `<small>${t('At least 10 characters')}</small>`,'team','Create account');break;
    case 'toggle':return api('team/'+key+'/'+arg,{}).then(()=>true);
    case 'recover':dialog('Recover owner account',field('Username','name')+field('Recovery code','code')+pass('New password'),'recover');break;
    case 'code':dialog('Recovery code',`<p>${t('This replaces the previous code. Store the new code offline.')}</p>`+password(),'code','Generate code');break;
    case 'password':dialog('Change password',hidden('target',key||s.user.id)+password()+pass('New password')+`<small>${t('Password changes invalidate recovery codes and sessions.')}</small>`,'password');break;
    case 'auditNext':s.offset=Number(key);return true;
  }
}
export async function adminSubmit(form,d){
  switch(form.id){
    case 'openShift':await api('shifts/open',{amount:+d.amount});break;
    case 'closeShift':{
      const closed=await api('shifts/close',{id:d.reference,amount:+d.amount});
      notify(t('Difference')+' '+money(closed.difference));break;
    }
    case 'code':{
      const r=await api('recovery-code',{current:d.current,password:''});
      dialog('Recovery code',`<p>${t('Save this single-use code now. It will not be shown again.')}</p><pre dir="ltr">${esc(r.code)}</pre>`);
      s.user.hasRecovery=true;return;
    }
    case 'recover':await api('recover',d);$('#modal').close();notify('Password updated. Sign in again.');return;
    case 'password':
      await api('password/'+d.target,d);
      if(d.target===s.user.id){signOut();return;}
      notify('Password updated. Sign in again.');break;
    case 'team':await api('team',{...d,manager:d.role==='manager'});break;
    case 'backup':{
      const result=await api('backup',{folder:d.folder.trim()||null});
      $('#backupPath').textContent=t('Verified backup saved to')+' '+result.path;return;
    }
  }
  return true;
}
export async function adminPage(){
  const view=$('#view');
  switch(s.page){
    case 'Shifts':{
      const x=s.active;
      view.innerHTML=toolbar('Cash reconciliation',(!can('reports')&&can('expenses')?btn('expense','Add expense','secondary'):'')+(x?btn('closeShift:'+x.id,'Close shift','primary'):btn('openShift','Open shift','primary')))+
        (x?`<div class="stats">${[['Opening',x.opening],['Cash sales',x.sales],['Cash refunds',x.refunds],['Expected',x.expected]].map(([a,v])=>`<div class="panel">${t(a)}<h2>${money(v)}</h2></div>`).join('')}</div>`:
        `<p>${t('Open a shift before taking cash, or the first sale starts one at zero.')}</p>`)+
        table(['Opened','Employee','Opening','Cash sales','Cash refunds','Cash repayments','Card repayments','Expenses','Card','Expected','Counted','Difference','Closed'],s.shifts.map(r=>[
          stamp(r.opened),esc(r.name),fmt(r.opening),fmt(r.sales),fmt(r.refunds),fmt(r.cashRepayments),fmt(r.cardRepayments),fmt(r.expenses),fmt(r.card),fmt(r.expected),
          r.closed?fmt(r.counted):'—',r.closed?fmt(r.difference):'—',r.closed?stamp(r.closed):btn('closeShift:'+r.id,'Close shift','secondary')]));
      break;
    }
    case 'Team':{
      const members=await api('team');
      view.innerHTML=toolbar('Staff accounts',btn('staff:manager','Add manager','secondary')+btn('staff:cashier','Add cashier','primary'))+
        table(['Username','Role','Status',''],members.map(m=>[
          esc(m.name),t(role(m)),t(m.active?'Active':'Disabled'),
          `<div class="buttons">${m.active?btn('password:'+m.id,'Change password','secondary'):''}
          ${m.owner?'':btn('toggle:'+m.id+':'+!m.active,m.active?'Disable':'Enable','secondary')}</div>`]))+
        `<article class="panel recovery"><h2>${t('Owner recovery')}</h2><p>${t(members.find(m=>m.owner).hasRecovery?'Recovery code active':'No recovery code yet')}</p>${btn('code','Generate code','primary')}</article>`;
      break;
    }
    case 'Audit':{
      const rows=await api('audit'+(s.offset?'?before='+s.offset:''));
      view.innerHTML=toolbar('Activity log',s.offset?btn('auditNext:0','Latest','secondary'):'')+
        table(['Date and time','Employee','Action','Details'],rows.map(r=>[stamp(r.occurred),esc(r.employee),esc(t(r.action)),esc(r.detail)]))+
        (rows.length===150?btn('auditNext:'+rows.at(-1).number,'Older entries','secondary'):'');break;
    }
    case 'Backups':
      view.innerHTML=`<article class="panel"><div class="round">${icon('Backups',32)}</div><h2>${t('Local backups')}</h2>
        <p>${t('A verified snapshot is saved before the first change each day. Back up again at closing.')}</p>
        <p>${t('Keep a protected copy on a separate drive. Database files are not encrypted.')}</p>
        <form id="backup">${field('USB or local folder (optional)','folder','','placeholder="E:&#92;Narin"')}${desktop?btn('folder','Choose folder','secondary'):''}<button class="primary">${t('Create backup')}</button></form>
        <p id="backupPath"></p><h3>${t('Restore a backup')}</h3><p>${t('Stop the register. Run the restore command from the installation guide with a new, empty folder.')}</p></article>`;
  }
}

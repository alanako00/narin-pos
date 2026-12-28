import {$,api,esc,field,select,tick,t,stamp,notify} from './ui.js';

export async function configurationPage(){
  const [config,team]=await Promise.all([api('configuration'),api('team')]);
  const {identity,revision,roles,permissions,assignments}=config;
  const request=JSON.stringify({identity,revision},null,2);
  const employees=team.filter(x=>!x.owner);
  const roleOptions=roles.map(r=>[r.name,r.name]);
  const options=[['',t('Original role')],...roleOptions];
  $('#view').innerHTML=`
    <section class="panel configuration">
      <h2>${esc(config.package)} · ${t('Revision')} ${revision}</h2>
      <h3>${t('Authorized features')}</h3><p>${config.authorized.map(esc).join(' · ')}</p>
      <details><summary>${t('Business rules')}</summary>
        ${Object.entries(config.rules).map(([k,v])=>`<p>${esc(k)} · ${esc(String(v??'—'))}</p>`).join('')}
      </details>
      <h3>${t('Export request')}</h3>
      <textarea dir="ltr" aria-label="${t('Export request')}" readonly rows="7">${esc(request)}</textarea>
      <form id="configurationImport">
        ${field('Import signed file','file','','type="file" accept=".json,application/json" required')}
        <button class="primary">${t('Apply')}</button>
      </form>
      <h3>${t('Revision history')}</h3>
      ${config.history.map(h=>`<p>#${h.revision} · ${esc(h.package)} · ${stamp(h.applied)} · ${esc(h.employee)} ${h.rollbackOf?'↩ '+h.rollbackOf:''}</p>`).join('')}
    </section>
    <section class="panel configuration">
      <h2>${t('Employee roles')}</h2>
      ${select('editRole',[['',t('New role')],...roleOptions])}
      <form id="roleSave">
        ${field('Name','name','','required maxlength="40"')}
        <h3>${t('Role permissions')}</h3>
        <div class="grants">${permissions.map(key=>tick('grant-'+key,key,false)).join('')}</div>
        <button class="primary">${t('Save')}</button>
      </form>
      ${employees.length?`<form id="roleAssign"><h3>${t('Role assignments')}</h3>
        ${select('employee',employees.map(x=>[x.id,x.name]))}
        ${select('role',options)}
        <button class="primary">${t('Apply')}</button></form>`:''}
    </section>`;
  const editor=$('#roleSave');
  $('[name=editRole]').onchange=e=>{
    const chosen=roles.find(r=>r.name===e.target.value);
    editor.elements.name.value=chosen?.name||'';
    editor.elements.name.readOnly=!!chosen;
    for(const key of permissions)editor.elements['grant-'+key].checked=!!chosen?.permissions.includes(key);
  };
  const assignment=$('#roleAssign');
  if(assignment){
    const {employee,role}=assignment.elements;
    employee.onchange=()=>{role.value=assignments.find(x=>x.employee===employee.value)?.role||'';};
    employee.onchange();
  }
}

export async function configurationSubmit(form,d){
  if(form.id==='configurationImport'){
    if(!d.file||d.file.size>32768)throw Error('File exceeds 32 KiB.');
    const document=await d.file.text();
    if(!confirm(t('Apply signed configuration?')))return;
    await api('configuration/import',{document});
  }else if(form.id==='roleSave'){
    const permissions=Object.keys(d).filter(k=>k.startsWith('grant-')).map(k=>k.slice(6));
    await api('roles',{name:d.name,permissions});
  }else{
    await api('roles/assign',{employee:d.employee,role:d.role||null});
  }
  notify(t('Saved'));
}

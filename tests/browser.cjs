const { chromium }=require('playwright-core');
const {spawn}=require('node:child_process');
const fs=require('node:fs');
const assert=require('node:assert/strict');
(async()=>{
const root=process.env.NARIN_TEST_ROOT||process.cwd()+'/publish/v2/linux-x64';
const port=await new Promise((resolve,reject)=>{
  const listener=require('node:net').createServer();
  listener.once('error',reject).listen(0,'127.0.0.1',()=>{
    const port=listener.address().port;
    listener.close(()=>resolve(port));
  });
});
const dir=fs.mkdtempSync(require('node:os').tmpdir()+'/narin-test-');console.log('Browser test files',dir);
const server=spawn(root+'/Market.Web',[],{cwd:root,env:{...process.env,NARIN_DATA:dir,NARIN_PORT:String(port),Logging__LogLevel__Default:'Information'},stdio:['ignore','pipe','inherit']});
let browser,page;
try{
await new Promise((resolve,reject)=>{
 const timeout=setTimeout(()=>reject(Error('Server did not start')),10000);
 server.once('exit',()=>reject(Error('Server stopped')));
 server.stdout.on('data',data=>{
   if(data.toString().includes('Now listening on: http://127.0.0.1:'+port)){clearTimeout(timeout);resolve();}
 });
});
browser=await chromium.launch({channel:'chrome',headless:true,chromiumSandbox:true});
page=await browser.newPage({viewport:{width:1366,height:820}});
page.setDefaultTimeout(4000);
const errors=[];
page.on('pageerror',e=>{errors.push(String(e));console.error(e)});
page.on('response',r=>{if(r.status()>=400) console.log(r.status(),r.url())});
const role=(name)=>page.getByRole('button',{name,exact:true});
const click=async(name)=>role(name).click();
const see=async s=>page.getByText(s,{exact:true}).first().waitFor();
const fill=(n,v)=>page.locator('[name="'+n+'"]').fill(String(v));
const shot=n=>page.screenshot({path:dir+'/'+n+'.png'});
const remote=[];
page.on('request',r=>{if(!r.url().startsWith('http://127.0.0.1:'+port+'/'))remote.push(r.url())});
await page.goto('http://127.0.0.1:'+port);
await see('Set up your store');await shot('setup');
await fill('store','Roj Market');await fill('name','Alan');await fill('password','OfflineTest1');
await page.locator('[name=samples]').check();
await click('Create store');await see('No items yet');await shot('checkout');
await page.locator('#search').fill('1001');await page.locator('#search').press('Enter');
await click('Add one');await page.locator('.product').nth(1).click();
await see('4,000 IQD');await shot('basket');
await click('Hold sale');await fill('label','Waiting customer');
await page.locator('#holdSale button.primary').click();await see('No items yet');
await click('Resume sale');await page.locator('#resumeSale button.primary').click();
await see('4,000 IQD');await click('Take payment');
await fill('cash','5000');await click('Complete sale');await see('Sale complete');await shot('receipt');
await page.pdf({path:dir+'/receipt.pdf',width:'80mm',height:'160mm'});
await click('Return items');await page.locator('#refund input').first().fill('1');
await click('Confirm refund');await see('Refund complete');await click('Close');
await click('Reports');await page.locator('#report .stats>div:nth-child(4)').getByText('750 IQD',{exact:true}).waitFor();await shot('reports');
for(const [button,file] of [['a[download]','report.xlsx'],['[data-do=pdf]','report.pdf']]){
 const dl=page.waitForEvent('download',{timeout:12000});await page.locator(button).click();
 await (await dl).saveAs(dir+'/'+file);
}
await page.locator('select[name=range]').selectOption('Yearly');await page.locator('#period[type=number]').waitFor();
await click('Add expense');await fill('reason','Fuel');await fill('amount',500);await click('Save');await see('Fuel');
await click('Suppliers');await click('Add supplier');await fill('name','Sunrise');await click('Save supplier');await see('Sunrise');
await page.locator('nav button').filter({hasText:'Inventory'}).click();
await click('Add product');await fill('name','Another item');await fill('barcode','000047');await fill('category','New');
await fill('price',1000);await fill('cost',700);await fill('stock',5);
await page.locator('select[name=supplier]').selectOption({label:'Sunrise'});await click('Save product');await see('000047');
await page.getByText('Low stock · 3').click();
await page.locator('tbody tr').nth(2).waitFor();
await click('Add product');await fill('name','Fresh cheese');await fill('barcode','0012');await fill('category','Dairy');
await page.locator('[name=unit]').selectOption('kg');
await fill('cost',2500);await fill('price',4000);await fill('stock','3.25');await click('Save product');await see('0012');
await click('Orders');await click('New order');await page.locator('select[name=supplier]').selectOption({label:'Sunrise'});
await page.locator('select[name=product]').selectOption({label:'Fresh cheese · 0012'});
await fill('quantity','0.75');await click('Create order');await see('Pending');await click('View');
page.once('dialog',d=>d.accept());await click('Receive stock');await see('Received');
await click('Checkout');await page.locator('body:not([aria-busy]) #search').waitFor();await page.keyboard.press('F2');await page.keyboard.type('0012');await page.keyboard.press('Enter');
await fill('weight','0.75');await click('Set weight');await see('3,000 IQD');await page.keyboard.press('F4');
await fill('discount',250);await fill('card',1000);await fill('cash',2000);await click('Complete sale');await see('Sale complete');
await page.locator('dialog').getByText('2,750 IQD').waitFor();await click('Close');
await click('Shifts');await page.locator('.bar button').click();await fill('amount',4250);
await page.locator('dialog button.primary').click();await page.locator('dialog').waitFor({state:'hidden'});
await click('Audit');await see('Purchase Received');
for(const [lang,menu] of [['ar','نقطة البيع'],['ckb','فرۆشتن'],['en','Checkout']]){
 await page.locator('#language').selectOption(lang);await click(menu);await page.locator('#search').waitFor();
 assert.equal(await page.locator('html').getAttribute('dir'),lang==='en'?'ltr':'rtl');
 await shot(lang);
}
await click('Backups');await click('Create backup');await page.getByText('Verified backup saved',{exact:false}).waitFor();
await click('Team');await click('Add cashier');await fill('name','Cash');await fill('password','SomeCashierTest');await click('Create account');
await see('Cash');await click('Generate code');await fill('current','OfflineTest1');
await page.locator('dialog button.primary').click();await page.locator('dialog pre').waitFor();
assert.equal((await page.locator('dialog pre').textContent()).length,48);await click('Close');
await click('Configuration');await see('Authorized features');
const request=JSON.parse(await page.getByLabel('Export request').inputValue());
assert.equal(request.revision,0);assert.equal(request.identity.installationId.length,32);
await page.locator('#roleSave [name=name]').fill('Counter');
await page.locator('[name=grant-checkout]').check();
await page.locator('#roleSave button.primary').click();
await page.locator('[name=editRole]').selectOption('Counter');
assert.equal(await page.locator('[name=grant-checkout]').isChecked(),true);
const assign=async roleName=>{
  await page.locator('#roleAssign [name=role]').selectOption(roleName);
  const updated=page.waitForResponse(r=>r.url().endsWith('/api/configuration')&&r.ok());
  await page.locator('#roleAssign button.primary').click();
  await updated;await page.locator('body:not([aria-busy])').waitFor();
  assert.equal(await page.locator('#roleAssign [name=role]').inputValue(),roleName);
};
await assign('Counter');await assign('');
await click('Sign out');await see('Welcome back');
await fill('name','Cash');await fill('password','SomeCashierTest');await click('Sign in');await see('No items yet');
// Customer accounts are enabled in this store. Reject unexpected manager/owner routes too.
assert.deepEqual(await page.locator('nav button').evaluateAll(buttons=>buttons.map(b=>b.dataset.do)),
  ['page:Checkout','page:Receipts','page:Shifts','page:Customers']);
await click('Receipts');await see('Refund for #00001');await click('Checkout');
await page.setViewportSize({width:390,height:844});await shot('phone');
assert.equal(await page.evaluate(()=>document.body.scrollWidth),390);
assert.deepEqual(errors,[]);assert.deepEqual(remote,[]);console.log('Browser checks passed');
} catch(e){console.error(e); if(page){console.log((await page.locator('body').innerText()).slice(-900)); await page.screenshot({path:dir+'/error.png'})}process.exitCode=1}
finally{if(browser)await browser.close();server.kill('SIGINT')}
})();

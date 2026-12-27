// Run with Playwright Core and Chrome against a local build of Market.Web.
// NARIN_TEST_ROOT points at the folder with Market.Web.dll.
const { chromium }=require('playwright-core');
const { spawn }=require('node:child_process');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const os=require('node:os');
const net=require('node:net');
const root=path.resolve(process.env.NARIN_TEST_ROOT);
const dir=fs.mkdtempSync(path.join(os.tmpdir(),'narin-features-'));
async function freePort(){
  const listener=net.createServer();
  return new Promise((resolve,reject)=>listener.once('error',reject).listen(0,'127.0.0.1',()=>{
    const port=listener.address().port;
    listener.close(()=>resolve(port));
  }));
}
function start(port){
  return spawn(process.env.DOTNET_HOST_PATH||'dotnet',[path.join(root,'Market.Web.dll')],{
    windowsHide:true,cwd:process.env.NARIN_CONTENT_ROOT||root,stdio:['ignore','pipe','pipe'],
    env:{...process.env,NARIN_DATA:dir,NARIN_PORT:String(port),Logging__LogLevel__Default:'Information'}});
}
(async()=>{
  const port=await freePort(),server=start(port);
  let browser,second;
  const errors=[];
  const base='http://127.0.0.1:'+port;
  try{
    server.stderr.on('data',b=>console.error(b.toString()));
    await new Promise((resolve,reject)=>{
      const timeout=setTimeout(()=>reject(Error('Startup timeout')),15000);
      server.once('exit',()=>{clearTimeout(timeout);reject(Error('Web server stopped'));});
      server.stdout.on('data',b=>{if(b.toString().includes('Now listening')){clearTimeout(timeout);resolve();}});
    });
    second=start(await freePort());
    await new Promise((resolve,reject)=>{
      const timeout=setTimeout(()=>reject(Error('Second register not blocked')),10000);
      let output='';
      second.stderr.on('data',b=>output+=b);
      second.once('exit',code=>{clearTimeout(timeout);if(code!==1||!output.includes('Cannot lock'))reject(Error('Wrong lock result'));else resolve();});
    });
    assert.equal((await fetch(base+'/api/dashboard')).status,401);
    console.log('Register lock and signed-out access verified');
    browser=await chromium.launch({channel:'chrome',headless:true,chromiumSandbox:true});
    const page=await browser.newPage({viewport:{width:1366,height:820}});
    page.setDefaultTimeout(8000);
    page.on('pageerror',e=>{errors.push(String(e));console.error(e);});
    page.on('response',r=>{if(r.status()>=400)console.log(r.status(),r.url());});
    const click=async selector=>{await page.locator(selector).first().click();await page.locator('body:not([aria-busy])').waitFor();};
    const nav=name=>click('[data-do="page:'+name+'"]');
    const fill=(name,value)=>page.locator('[name="'+name+'"]').fill(value);
    const see=value=>page.getByText(value,{exact:true}).filter({visible:true}).first().waitFor();
    await page.goto(base);
    await fill('store','Test business');await fill('name','Owner');await fill('password','OfflineTest1');
    await click('#auth .primary');
    await nav('Business settings');
    const flag=page.locator('[name=serialTracking]');
    assert.equal(await flag.isChecked(),false);
    const optional=page.locator('nav [data-do="page:Product variants"],nav [data-do="page:Warranty tracking"]');
    assert.equal(await optional.count(),0);
    await page.locator('[name=warrantyTracking]').check();
    await page.locator('[name=productVariants]').check();
    await flag.check();await click('#businessSettings .primary');
    assert.equal(await optional.count(),2);
    await nav('Inventory');await click('[data-do=product]');
    for(const [key,value] of Object.entries({name:'Test phone',barcode:'001234',category:'Device',cost:'600',price:'1000',stock:'2'}))await fill(key,value);
    await click('#product .primary');
    await click('[data-do^="serials:"]');
    await fill('codes','SN01\nSN02');await click('#serialChange .primary');
    await nav('Warranty tracking');await click('[data-do=featureTerms]');await fill('months','12');
    await click('#warrantyForm .primary');
    await nav('Checkout');await click('.product');
    await click('[data-do=charge]');await page.locator('#charge textarea').fill('SN01');await click('#charge .primary');
    await see('Sale complete');await see('S/N SN01');
    assert.ok((await page.locator('#modal .paper').innerText()).includes('Warranty until'));
    await click('[data-do^="insightInvoice:"]');await fill('buyer','Retail buyer');await click('#issueInvoice .primary');
    await see('Print invoice');
    assert.ok((await page.pdf({format:'A4'})).length>1000);
    await click('[data-do=close]');await nav('Invoices');await see('INV-00001');
    await click('[data-do^="insightInvoice:"]');await see('Print invoice');await click('[data-do=close]');
    console.log('Enrollment, sale, invoice and print preview passed');
    await nav('Dashboard');await see('Last 7 days');
    await nav('Custom reports');await page.locator('#customReport input[type=checkbox]').nth(1).check();
    await click('#customReport .primary');
    const dl=page.waitForEvent('download');await click('[data-do=insightExcel]');
    assert.ok((await dl).suggestedFilename().endsWith('.xlsx'));
    await nav('Receipts');await click('[data-do^="receipt:"]');await click('[data-do=refund]');
    await page.locator('#refund input').first().fill('1');
    await page.locator('#refund textarea').fill('sn01');await click('#refund .primary');await see('Refund complete');
    await click('[data-do=close]');await nav('Inventory');await click('[data-do^="serials:"]');
    assert.equal(await page.locator('#codeList tbody tr').count(),2);
    await click('[data-do=close]');await nav('Warranty tracking');await see('Returned');await see('SN01');
    console.log('Dashboard, custom Excel export and warranty return passed');
    await nav('Product variants');await click('[data-do=featureNew]');
    for(const [k,v] of Object.entries({family:'Phone',choice:'Red',barcode:'VAR100',category:'Device',price:'800',cost:'500',stock:'3'}))await fill(k,v);
    await click('#variantForm .primary');await see('VAR100');
    await click('[data-do=featureLink]');await fill('family','Phone');await fill('choice','Blue');await click('#variantForm .primary');
    await see('Blue');
    await nav('Customers');await click('[data-do=businessCustomer]');await fill('name','Customer 1');await click('#businessCustomer .primary');
    await nav('Checkout');await see('Test phone · Blue');await page.locator('.product').filter({hasText:'Phone · Red'}).click();
    await click('[data-do=charge]');await page.locator('#charge [name=customer]').selectOption({index:1});
    await fill('credit','800');await click('#charge .primary');await see('Sale complete');
    await click('[data-do^="featureWarranty:"]');await fill('months','6');await click('#warrantyForm .primary');
    await see('Print receipt');await click('[data-do=close]');
    await nav('Debt reminders');await see('Upcoming');await click('[data-do^="featureDate:"]');
    const date=await page.locator('#reminderForm [name=due]').getAttribute('min');
    await fill('due',date);await click('#reminderForm .primary');await see('Due today');
    await click('[data-do^="businessRepayment:"]');await fill('cash','800');await click('#businessRepayment .primary');
    await see('No records to show');
    await nav('Business settings');
    for(const field of ['warrantyTracking','productVariants','debtReminders'])await page.locator('[name='+field+']').uncheck();
    await click('#businessSettings .primary');assert.equal(await optional.count(),0);
    assert.equal(await page.locator('nav [data-do="page:Debt reminders"]').count(),0);
    await nav('Checkout');await see('Phone · Red');
    assert.deepEqual(errors,[]);
    console.log('Product groups, credit sale, receipt warranty, reminder dates, repayment and disabled navigation passed');
  }finally{
    await browser?.close();
    if(second&&second.exitCode===null)second.kill();
    server.kill();
  }
})().catch(e=>{console.error(e);process.exitCode=1;});

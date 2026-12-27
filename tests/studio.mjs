import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';
const browser = await chromium.launch({executablePath:process.env.CHROME_BIN});
try {
  for (const width of [320,1280]) {
    const page = await browser.newPage({ viewport: {width,height:800} });
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    await page.goto('http://127.0.0.1:5081/');
    const click = name => page.getByRole('button',{name,exact:true}).click({timeout:8000});
    const preview=page.locator('#preview');
    await preview.waitFor({timeout:8000});
    assert.equal(await page.locator('.workspace').evaluate(el=>getComputedStyle(el).display),'grid');
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
    for(const tab of ['Mental maths','Arithmetic','Fractions','Money','Time','Maths stories']){
      await click(tab);
      assert.match(await preview.getAttribute('aria-label'),/day 1/);
    }
    await click('Mixed pack');
    await click('7');
    await click('Next day');
    await page.locator('#preview[aria-label*="day 2"]').waitFor({timeout:3000});
    await click('Answer key');
    await page.locator('#preview[aria-label*=" = "]').waitFor({timeout:3000});
    await click('Worksheet');
    await click('Download PDF');
    await page.getByText('Full pack · 56 questions').waitFor({timeout:8000});
    await click('Close');
    await click('Add one Fractions');
    await page.getByText('9 of 20 per day · 63 total').waitFor({timeout:8000});
    await page.reload();
    await page.getByText('9 of 20 per day · 63 total').waitFor({timeout:8000});
    await click('Save pack');
    await page.getByRole('link',{name:'Saved packs'}).click();
    await click('Open');
    await click('Practise now');
    const dialog=page.getByRole('dialog');
    const answer=dialog.getByLabel('Your answer');
    await answer.waitFor({timeout:5000});
    assert.equal(await dialog.locator('input').count(),1);
    await click('Check answer');
    await dialog.getByText('Enter a whole number before checking.').waitFor({timeout:3000});
    const original=await dialog.locator('.problem').innerText();
    const correct=original.split(' =')[0].split(' × ').map(Number).reduce((x,y)=>x*y);
    assert.ok(Number.isFinite(correct));
    await answer.fill(String(correct));
    await answer.press('Enter');
    await dialog.getByText('Correct!',{exact:true}).waitFor({timeout:3000});
    await click('Next question');
    await dialog.getByText('Question 2 of 9').waitFor({timeout:3000});
    assert.equal(await answer.inputValue(),'');
    for(let n=2;n<=9;n++){
      await answer.fill('9999999');
      await click('Check answer');
      await click(n===9?'See score':'Next question');
    }
    await dialog.getByText('1 / 9 correct').waitFor({timeout:3000});
    await click('Retry missed questions (8)');
    await dialog.getByText('Question 1 of 8').waitFor({timeout:3000});
    await click('Close practice');
    await click('Practise now');
    await dialog.getByText('Question 1 of 9').waitFor({timeout:3000});
    assert.equal(await dialog.locator('.problem').innerText(),original);
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
    await page.keyboard.press('Escape');
    await dialog.waitFor({state:'hidden'});
    // Simulate an entitlement expiring while a workbook is already open.
    const pages = [[{prompt:'7 × 3',answer:21}]];
    const session = {signed:true,accountId:'fixture',expiresIn:300,token:'test-only',expires:Math.floor(Date.now()/1000)+600,monthly:1,weekly:0,orders:[],notices:[]};
    await page.route('**/api/v1/session',r=>r.fulfill({json:session}));
    await page.route('**/api/v1/exports',r=>r.fulfill({json:{id:'fixture',repeat:false}}));
    await page.route('**/exports/fixture/document',r=>r.fulfill({json:pages}));
    let attempts=0;
    await page.route('**/exports/fixture/teacher',r=>r.fulfill(++attempts===1 ? {json:pages} : {status:404}));
    await page.addInitScript(()=>{
      window.prints=[];
      window.print=()=>window.prints.push([...document.querySelectorAll('.sheet h2')].map(h=>h.innerText));
    });
    await page.goto('http://127.0.0.1:5081/#account');
    await page.reload();
    await page.getByRole('button',{name:'Use one Plus credit'}).waitFor({timeout:8000});
    await click('Use one Plus credit');
    await page.getByLabel('Print answers separately').check({timeout:5000});
    await click('Print or save PDF');
    await page.waitForFunction(()=>window.prints.length===1,null,{timeout:5000});
    await click('Print or save PDF');
    await page.getByText(/Separate answers require/).waitFor({timeout:5000});
    assert.equal(attempts,2);
    assert.deepEqual(await page.evaluate(()=>window.prints),[['WorksheetPack · Day 1 · Answers']]);
    assert.deepEqual(errors,[]);
    await page.close();
  }
} finally {await browser.close();}

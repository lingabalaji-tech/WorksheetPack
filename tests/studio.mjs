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
    await page.getByText('8 of 20 per day · 56 total').waitFor({timeout:10000});
    await click('Review pack');
    await page.getByText('Full pack · 56 questions').waitFor({timeout:8000});
    await page.locator('summary').filter({hasText:'Fractions'}).click();
    await click('Add one Fractions');
    await page.getByText('9 of 20 per day · 63 total').waitFor({timeout:8000});
    await page.reload();
    await page.getByText('9 of 20 per day · 63 total').waitFor({timeout:8000});
    await page.locator('summary').filter({hasText:'Practise online'}).click();
    const fields=page.locator('input[type=number]');
    assert.equal(await fields.count(),9);
    await fields.first().fill('9999');
    await page.getByText('Try again',{exact:true}).waitFor({timeout:8000});
    await click('Day 2');
    await page.getByText('Try again',{exact:true}).waitFor({state:'hidden',timeout:5000});
    await page.waitForFunction(()=>document.querySelector('input[type=number]')?.value==='',null,{timeout:5000});
    assert.equal(await fields.first().inputValue(),'');
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
    assert.deepEqual(errors,[]);
    await page.close();
  }
} finally {await browser.close();}

import { chromium } from 'playwright-core';
import {randomUUID} from 'node:crypto';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
const browser=await chromium.launch({executablePath:process.env.CHROME_BIN});
const base='http://127.0.0.1:5082/';
const email='demo-'+randomUUID()+'@example.invalid',password='Test!9'+randomUUID();
const open=async()=>{
  const p=await browser.newPage();
  p.setDefaultTimeout(6000);
  p.on('pageerror',e=>console.error(e.message));
  await p.goto(base);
  await p.locator('.demoBanner').waitFor();
  return p;
};
const click=(p,name)=>p.getByRole('button',{name,exact:true}).click();
const link=(p,name)=>p.getByRole('link',{name}).first().click();
async function login(p,first){
  await link(p,/Upgrade/);
  await p.locator('.login').waitFor();
  if(first){
    await click(p,'Create account');
    await p.getByLabel('Username',{exact:false}).first().fill('demo'+email.slice(5,16));
    await p.getByLabel('Email',{exact:true}).fill(email);
    await p.getByLabel('Password',{exact:true}).fill(password);
    await click(p,'Register');
    await p.getByText(/If your details are valid/).waitFor();
  }else await p.getByLabel('Username or email').fill(email);
  await p.getByLabel('Password',{exact:true}).fill(password);
  await click(p,'Sign in');
  await p.getByText('Try Monthly Plus',{exact:true}).waitFor();
}
async function plan(p,label){
  await click(p,label);
  await click(p,'Confirm demo change');
  await p.locator('dialog[open]').waitFor({state:'hidden'});
  await p.locator('main').getByText(/Demo plan updated/).waitFor();
}
try{
 const p=await open();
 await click(p,'Save pack');
 await p.locator('main').getByText('Guest pack saved in this browser.').waitFor();
 await login(p,true);
 await plan(p,'Try Weekly Workbook');
 await p.locator('main').getByText(/Weekly credits 1/).waitFor();
 await plan(p,'Try Monthly Plus');
 await p.locator('main').getByText(/Weekly credits 1 · Plus credits 10/).waitFor();
 await click(p,'Continue to workbook');
 await click(p,'Save pack');
 await p.locator('main').getByText('Pack saved to your account.').waitFor();
 await click(p,'Shuffle questions');
 await click(p,'Save pack');
 await link(p,'Saved packs');
 await p.locator('.libraryItem').nth(1).waitFor();
 await link(p,'Builder');
 await click(p,'Download PDF');
 const [download]=await Promise.all([p.waitForEvent('download'),click(p,'Use one Plus credit')]);
 const pdf=await readFile(await download.path());
 assert.match(pdf.toString('latin1'),/\/Count 10\b/);
 await link(p,'Plans');
 await p.locator('main').getByText(/Weekly credits 1 · Plus credits 9/).waitFor();
 await plan(p,'Switch to Free');
 await p.reload();
 await link(p,'Saved packs');
 await p.locator('.libraryItem').nth(1).waitFor();
 assert.equal(await p.locator('.libraryItem').count(),2);
 assert.equal(await p.locator('.account:visible').count(),0);
 await click(p,'My profile');await click(p,'Sign out');await p.locator('.signLink').waitFor();await p.locator('#preview').waitFor();
 await link(p,'Saved packs');await p.getByText(/Saved in this browser/).waitFor();
 const q=await open();
 await login(q,false);
 await link(q,'Saved packs');
 await q.locator('.libraryItem').nth(1).waitFor();
 q.once('dialog',d=>d.accept());await q.getByRole('button',{name:'Delete'}).first().click();
 await q.locator('.libraryItem').nth(1).waitFor({state:'hidden'});await click(q,'My profile');
 await click(q,'Sign out');
 console.log('PASS: guest separation, upgrade, full PDF, Plus first, downgrade, reload, second browser, delete');
}finally{await browser.close()}

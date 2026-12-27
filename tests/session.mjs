import { chromium } from 'playwright-core';
import { randomUUID } from 'node:crypto';
import assert from 'node:assert/strict';

const browser=await chromium.launch({executablePath:process.env.CHROME_BIN});
const context=await browser.newContext();
const account='http://127.0.0.1:5081/#account';
const email='wp-session-'+randomUUID()+'@example.invalid';
const password='Test!1'+randomUUID();
const [a,b]=await Promise.all([context.newPage(),context.newPage()]);
const click=(page,name)=>page.getByRole('button',{name,exact:true}).click({timeout:5000});
const signed=page=>page.getByRole('button',{name:'Sign out',exact:true}).waitFor({timeout:6000});
const guest=page=>page.getByRole('link',{name:'Sign in',exact:true}).waitFor({timeout:6000});
try {
  await a.goto(account);
  await guest(a);
  await b.goto(account);
  await guest(b);
  await click(a,'Create account');
  await a.getByLabel('Username',{exact:false}).first().fill('u'+randomUUID().slice(0,12));
  await a.getByLabel('Email',{exact:true}).fill(email);
  await a.getByLabel('Password',{exact:true}).fill(password);
  await click(a,'Register');
  await a.getByText(/If your details are valid/).waitFor({timeout:5000});
  await a.getByLabel('Password',{exact:true}).fill(password);
  await click(a,'Sign in');
  await Promise.all([signed(a),signed(b)]);
  await b.reload();
  await signed(b);
  assert.ok((await context.cookies()).some(c=>c.name.includes('Identity.Application') && c.httpOnly && c.sameSite==='Strict'));
  assert.equal(await b.evaluate(()=>JSON.stringify(localStorage).includes('token')),false);
  // An idle tab must not renew. A trusted interaction after 30 seconds should.
  let renewals=0;
  b.on('request',request=>{if(request.url().endsWith('/session/renew'))renewals++});
  await b.waitForTimeout(31000);
  assert.equal(renewals,0);
  const renewed=b.waitForResponse(r=>r.url().endsWith('/session/renew'),{timeout:6000});
  await b.keyboard.press('Tab');
  assert.equal((await renewed).status(),200);
  assert.equal(renewals,1);
  await click(a,'Sign out');
  await Promise.all([guest(a),guest(b)]);
  await b.reload();
  await guest(b);
  console.log('Passed: registration, cross-tab login, restore, cookie flags, logout and reload.');
} finally {await browser.close()}

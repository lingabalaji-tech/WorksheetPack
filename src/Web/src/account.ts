import { Component, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';

type Question = {prompt:string;answer:number};
type Session = {
  mfaEnabled:boolean; accountId:string; token:string; signed:boolean; admin:boolean; free:boolean; monthly:number; weekly:number; expires:number;
  notices:{id:string;message:string;read:boolean}[];
  orders:{id:string;plan:string;status:string;amount:number;created:number}[];
};
type Metrics = { buyers:number; starters:number; exporters:number;
  checkouts:{plan:string;status:string;count:number}[]; exports:{plan:string;count:number}[] };

@Component({
  selector:'wp-account', standalone:true, imports:[FormsModule,DatePipe], templateUrl:'./account.html'
})
export class Account {
  recipe = input.required<unknown>();
  enabled = input(false);
  session = signal<Session|null>(null);
  metrics = signal<Metrics|null>(null);
  message = signal('');
  pending = signal(false);
  mfa = signal(false);
  link = signal('');
  document = signal<Question[][]>([]);
  keys = true;
  email = '';
  password = '';
  code = '';
  enrollment = signal('');
  recovery = signal<string[]>([]);

  enroll(confirm:boolean){
    void this.run(async()=>{
      const password = this.password;
      this.password = '';
      if(!confirm) {
        this.enrollment.set((await this.request<{key:string}>('authenticator/start',{password})).key);
      } else {
        const info = await this.request<{codes:string[]}>('authenticator/enable',{code:this.code});
        this.enrollment.set('');
        this.recovery.set(info.codes);
        this.code = '';
      }
      await this.refresh();
    });
  }
  seed = signal(this.readSeed());

  constructor(){ void this.run(() => this.refresh()); }

  readSeed(){
    try {
      const saved = localStorage.getItem('wp.seed.v1');
      if (saved && /^\d{1,10}$/.test(saved) && +saved <= 4294967295) return +saved;
    } catch {}
    return this.fresh();
  }
  fresh(){
    const value = crypto.getRandomValues(new Uint32Array(1))[0];
    try { localStorage.setItem('wp.seed.v1',String(value)); } catch {}
    return value;
  }
  async request<T>(path:string, body?:unknown):Promise<T>{
    const res = await fetch('/api/v1/'+path, body === undefined
      ? {signal:AbortSignal.timeout(15000)}
      : {method:'POST',headers:{'Content-Type':'application/json','X-Worksheet-Token':this.session()?.token ?? ''},
         body:JSON.stringify(body),signal:AbortSignal.timeout(18000)});
    if (!res.ok) {
      const reasons:Record<number,string> = {
        400:'Check the form and try again.',401:'Sign in or check your credentials.',
        402:'No credits left for this option.',403:'Session changed. Refresh this page.',
        409:'A request is pending or your balance changed. Refresh status.',
        429:'Too many attempts. Please wait before retrying.',503:'Account or payment services are unavailable.'
      };
      throw new Error(reasons[res.status] ?? 'Request failed. Refresh status before retrying.');
    }
    return res.status === 204 || !res.headers.get('content-type')?.includes('json') ? undefined as T : await res.json();
  }

  async run(action:()=>Promise<void>){
    if(this.pending())return;
    this.pending.set(true); this.message.set('');
    try { await action(); }
    catch(e){this.message.set(e instanceof Error ? e.message : 'Please retry.');}
    finally{this.pending.set(false);}
  }

  async refresh(){
    const next = await this.request<Session>('session');
    this.session.set(next);
    if(!next.admin)this.metrics.set(null);
    if(!next.orders.some(o=>o.status==='pending'))this.link.set('');
  }
  reload(){void this.run(()=>this.refresh());}

  auth(path:'login'|'logout'|'register'|'mfa'|'recovery'){
    void this.run(async()=>{
      const body = path==='logout'?{}:(path==='mfa'||path==='recovery')?{code:this.code}:{email:this.email,password:this.password};
      this.password=''; this.code=''; this.enrollment.set(''); this.recovery.set([]);
      const result = await this.request<{requiresMfa?:boolean}|undefined>(path,body);
      this.mfa.set(!!result?.requiresMfa);
      this.document.set([]); this.link.set(''); this.metrics.set(null);
      if(path==='register')this.message.set('If your details are valid, you can now sign in.');
      if(path==='logout')this.email='';
      await this.refresh();
    });
  }

  checkout(plan:string){
    void this.run(async()=>{
      this.link.set('');
      const {url}=await this.request<{url:string}>('checkouts',{plan});
      const target=new URL(url);
      if(target.protocol!=='https:' || !['rzp.io','rzp.in','razorpay.com'].includes(target.host))
        throw new Error('Unexpected payment link.');
      this.link.set(target.href);
      await this.refresh();
    });
  }
  update(path:string){
    void this.run(async()=>{await this.request(path,{});await this.refresh();});
  }
  report(start:string,end:string){
    void this.run(async()=>this.metrics.set(await this.request<Metrics>('admin/metrics?'+new URLSearchParams({start,end}))));
  }

  download(tier:string){
    void this.run(async()=>{
      this.document.set([]);
      const result = await this.request<{id:string;repeat:boolean}>('exports',{recipe:this.recipe(),seed:this.seed(),tier});
      this.document.set(await this.request<Question[][]>('exports/'+result.id+'/document'));
      this.message.set(result.repeat?'Already unlocked. No additional credit used.':'Workbook unlocked. Use Print to save a PDF.');
      await this.refresh();
    });
  }
  print(){window.print();}
}

import { practice, Recipe, Question } from './practice';
import { Component, input, signal, computed, output, effect } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';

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
  recipe = input.required<Recipe>();
  opened = output<Recipe>();
  day = signal(0);
  practice = computed(()=>practice(this.recipe(),this.seed()));
  page = computed(()=>this.practice()[this.day()] ?? []);
  answers:Record<number,number>={};
  customTitle='';
  standard=true;
  teacher=false;
  saves = signal<{recipe:Recipe;seed:number}[]>([]);
  private readonly savedKey='wp.library.v1';
  available(){return (this.session()?.expires??0)>Date.now()/1000?10:1;}
  save(){
    if(this.saves().length>=this.available())return;
    this.persist([...this.saves(),{recipe:this.recipe(),seed:this.seed()}]);
  }
  persist(next:{recipe:Recipe;seed:number}[]){
    try {localStorage.setItem(this.savedKey,JSON.stringify(next));this.saves.set(next);}
    catch {this.message.set('Unable to save on this device.');}
  }
  remove(index:number){this.persist(this.saves().filter((_,i)=>i!==index));}
  open(index:number){
    const pack=this.saves()[index];
    this.seed.set(pack.seed);
    try {localStorage.setItem('wp.seed.v1',String(pack.seed));} catch {}
    this.opened.emit(pack.recipe);
  }
  selectDay(index:number){this.day.set(index);this.answers={};}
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

  constructor(){
    try {
      const saved=JSON.parse(localStorage.getItem(this.savedKey)??'[]');
      if(Array.isArray(saved))this.saves.set(saved.slice(0,10).filter(x=>
        x?.recipe && Number.isInteger(x.seed) && [1,3,5,7].includes(x.recipe.days) &&
        [2,3,4,5].includes(x.recipe.grade) && Number.isInteger(x.recipe.table) && x.recipe.table>=1 && x.recipe.table<=12 &&
        ['Easy','Medium','Hard'].includes(x.recipe.difficulty) &&
        ['mental','arithmetic','fractions','money','stories','time'].every(k=>
          Number.isInteger(x.recipe[k]) && x.recipe[k]>=0 && x.recipe[k]<=20) &&
        practice(x.recipe,x.seed)[0].length<=20));
    } catch {}
    effect(()=>{this.recipe();this.seed();this.selectDay(0);this.document.set([]);});
    void this.run(()=>this.refresh());
  }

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
      this.standard=tier==='free';
      this.teacher=false;
      this.document.set(await this.request<Question[][]>('exports/'+result.id+'/document'));
      this.message.set(result.repeat?'Already unlocked. No additional credit used.':'Workbook unlocked. Use Print to save a PDF.');
      await this.refresh();
    });
  }
  print(){window.print();}
}

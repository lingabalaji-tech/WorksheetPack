import {AuthService, Saved} from './auth.service';
import { practice, Recipe, Question } from './practice';
import { ChangeDetectorRef, Component, inject, input, signal, computed, output, effect } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';

type Metrics = { buyers:number; starters:number; exporters:number;
  checkouts:{plan:string;status:string;count:number}[]; exports:{plan:string;count:number}[] };

@Component({
  selector:'wp-account', standalone:true, imports:[FormsModule,DatePipe], templateUrl:'./account.html'
})
export class Account {
  recipe = input.required<Recipe>();
  opened = output<Recipe>();
  shuffled=output<void>();
  customTitle='';
  standard=true;
  teacher=false;
  printingTeacher=false;
  private documentId='';
  private changes=inject(ChangeDetectorRef);
  private readonly guestPacks=signal<Saved[]>([]);
  readonly saves=computed(()=>this.session()?.signed ? this.session()?.packs??[] : this.guestPacks());
  private readonly savedKey='wp.library.v1';
  available(){return (this.session()?.expires??0)>Date.now()/1000?10:1;}
  planName(){return this.available()===10?'Monthly Plus':this.session()?.weekly?'Weekly Workbook':'Free';}
  async save(){
    if(this.pending() || !this.size(this.recipe()) || this.saves().length>=this.available())return;
    const pack={recipe:this.recipe(),seed:this.seed()};
    if(this.session()?.signed){
      await this.run(async()=>{
        await this.request('packs',pack);
        await this.refresh();
        this.message.set('Pack saved to your account.');
      });
    }else if(this.persist([...this.saves(),pack]))this.message.set('Guest pack saved in this browser.');
  }
  private persist(next:Saved[]){
    try {localStorage.setItem(this.savedKey,JSON.stringify(next));this.guestPacks.set(next);return true;}
    catch {this.message.set('Unable to save on this device.');return false;}
  }
  async remove(index:number){
    const pack=this.saves()[index];
    if(this.session()?.signed){
      if(pack?.id)return this.run(async()=>{
        await this.request('packs/'+pack.id+'/remove',{});
        await this.refresh();
      });
    }else this.persist(this.guestPacks().filter((_,i)=>i!==index));
  }
  signedIn=output<void>();
  newPack=output<void>();
  loggedOut=output<void>();
  username='';
  registering=signal(false);
  libraryError=signal('');
  size(r:Recipe){return r.arithmetic+r.fractions+r.stories+r.mental+r.time+r.money;}
  topicName(r:Recipe){
    const names=[r.arithmetic && 'Times tables',r.fractions && 'Fractions',r.stories && 'Maths stories',
      r.mental && 'Mental maths',r.time && 'Time',r.money && 'Money'].filter(Boolean);
    return names.length===1?names[0]:'Mixed pack';
  }
  async confirmDelete(pack:Saved){
    if(!window.confirm('Delete this saved pack?'))return;
    this.libraryError.set('');
    const index=this.saves().indexOf(pack);
    if(index<0)return;
    await this.remove(index);
    if(this.saves().includes(pack))this.libraryError.set(this.message()||'Could not delete this pack.');
  }
  getOptions(){
    return this.request<{available:boolean;freeRepeat:boolean;fullRepeat:boolean}>('exports/options',{recipe:this.recipe(),seed:this.seed()});
  }
  open(index:number,fresh=false){
    const pack=this.saves()[index];
    this.seed.set(fresh?this.fresh():pack.seed);
    try {localStorage.setItem('wp.seed.v1',String(this.seed()));} catch {}
    this.opened.emit(fresh?{...pack.recipe,version:2}:pack.recipe);
  }

  section=input('account');
  enabled = input(false);
  live = input(false);
  billingAvailable = input(false);
  private readonly service=inject(AuthService);
  readonly session=this.service.session;
  private readonly request=this.service.request.bind(this.service);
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
        return this.service.existingSessionChanged();
      }
      await this.refresh();
    });
  }
  seed = signal(this.readSeed());

  constructor(){
    try {
      const saved=JSON.parse(localStorage.getItem(this.savedKey)??'[]');
      if(Array.isArray(saved))this.guestPacks.set(saved.slice(0,10).filter(x=>
        x?.recipe && [0,2].includes(x.recipe.version??0) && Number.isInteger(x.seed) && [1,3,5,7].includes(x.recipe.days) &&
        [2,3,4,5].includes(x.recipe.grade) && Number.isInteger(x.recipe.table) && x.recipe.table>=1 && x.recipe.table<=12 &&
        ['Easy','Medium','Hard'].includes(x.recipe.difficulty) &&
        ['mental','arithmetic','fractions','money','stories','time'].every(k=>
          Number.isInteger(x.recipe[k]) && x.recipe[k]>=0 && x.recipe[k]<=20) &&
        practice(x.recipe,x.seed)[0].length<=20));
    } catch {}
    effect(()=>{this.recipe();this.seed();this.document.set([]);});
    effect(()=>{
      if(this.service.revision()){
        this.password=this.email=this.code=this.customTitle=this.documentId="";
        this.enrollment.set(""); this.recovery.set([]); this.mfa.set(false);
        this.document.set([]); this.metrics.set(null); this.link.set("");
        this.message.set("Your session changed. Check your sign-in status.");
      }
    });
    void this.run(async()=>{
      await this.refresh();
      const result = new URLSearchParams(location.search).get('auth');
      if(result==='mfa')this.mfa.set(true);
      if(result==='existing')this.message.set('Use your original sign-in method. We could not link this social account.');
      if(result==='failed')this.message.set('Social sign-in did not finish. Please try again.');
      if(result)history.replaceState(null,'',location.pathname+location.hash);
    });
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
  async run(action:()=>Promise<void>){
    if(this.pending())return;
    this.pending.set(true); this.message.set('');
    try { await action(); }
    catch(e){this.message.set(e instanceof Error ? e.message : 'Please retry.');}
    finally{this.pending.set(false);}
  }

  async refresh(){
    await this.service.refresh();
    const next=this.session();
    if(!next)return;

    if(!next.admin)this.metrics.set(null);
    if(!next.orders.some(o=>o.status==='pending'))this.link.set('');
  }
  reload(){void this.run(()=>this.refresh());}

  auth(path:'login'|'logout'|'register'|'mfa'|'recovery'){
    void this.run(async()=>{
      const body = path==='logout'?{}:(path==='mfa'||path==='recovery')?{code:this.code}:{email:this.email,password:this.password,username:path==='register'?this.username:undefined};
      this.password=''; this.code=''; this.enrollment.set(''); this.recovery.set([]);
      const result = await this.request<{requiresMfa?:boolean}|undefined>(path,body);
      this.mfa.set(!!result?.requiresMfa);
      this.document.set([]); this.link.set(''); this.metrics.set(null);
      if(path==='register'){
        this.registering.set(false);
        this.email=this.username.trim()||this.email;
        this.message.set('If your details are valid, you can now sign in.');
      }
      if(path==='logout'){this.email=this.username=this.customTitle='';this.recovery.set([]);}
      if(path!=='register' && !result?.requiresMfa){
        await this.service.existingSessionChanged();
        if(this.session()?.signed)this.signedIn.emit();
        if(path==='logout')this.loggedOut.emit();
        return;
      }
      await this.refresh();
    });
  }

  switchDemo(plan:string){
    return this.run(async()=>{
      await this.request('demo/plan',{plan});
      await this.refresh();
      this.message.set('Demo plan updated. No payment was taken.');
    });
  }

  checkout(plan:string){
    void this.run(async()=>{
      this.link.set('');
      const {url}=await this.request<{url:string}>('checkouts',{plan,live:this.live()});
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
    return this.run(async()=>{
      this.document.set([]);
      const recipe=this.recipe(), seed=this.seed();
      const result = await this.request<{id:string;repeat:boolean}>('exports',{recipe,seed,tier});
      const pages=await this.request<Question[][]>('exports/'+result.id+'/document');
      if (this.recipe()!==recipe || this.seed()!==seed) {
        this.message.set('The previous workbook was unlocked. Your current draft has changed.');
        await this.refresh();
        return;
      }
      this.documentId=result.id;
      this.standard=tier==='free';
      this.teacher=false;
      this.document.set(pages);
      this.message.set(result.repeat?'Already unlocked. No additional credit used.':'Workbook unlocked. Use Print to save a PDF.');
      await this.refresh();
    });
  }
  print(){
    if (!this.teacher || this.standard) { window.print(); return; }
    void this.run(async()=>{
      const pages=this.document();
      try {
        await this.request<Question[][]>('exports/'+this.documentId+'/teacher');
      } catch (error) {
        this.teacher=false;
        throw error;
      }
      if (this.document()!==pages || !this.teacher) return;
      this.printingTeacher=true;
      try {
        this.changes.detectChanges();
        window.print();
      } finally {
        this.printingTeacher=false;
        this.changes.detectChanges();
      }
    });
  }
}

import { PracticeDialog } from './practice-dialog';
import {provideHttpClient,withInterceptors} from '@angular/common/http';
import {sessionInterceptor} from './auth.service';
import {practice} from './practice';
import {icons,styles} from './symbols';
import {draw,layout,pdfFile} from './paper.js';
import {FormsModule} from '@angular/forms';
import {viewChild,ElementRef,HostListener,effect} from '@angular/core';
import { Account } from './account';
import { Component, computed, signal } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';

const topics = [
  ['arithmetic', 'Times tables', '7 × 6 = ?'],
  ['fractions', 'Fractions', 'What is half of 18?'],
  ['stories', 'Maths stories', 'Each bag holds 8 apples. How many in 3 bags?'],
  ['mental', 'Mental maths', '34 + 19 = ?'],
  ['money', 'Money', '₹50 − ₹18 = ?'],
  ['time', 'Time', 'How many minutes in 2 hours?']
] as const;
type Topic = typeof topics[number][0];
type Recipe = Record<Topic, number> & { version?:number; grade: number; days: number; table: number; difficulty: string };
type Quote = { total: number; perDay: number; freeCopy: Recipe };
type Plan = { code: string; quota: number; amountPaise: number; period: string };
const defaults: Recipe = { version:2, grade: 4, table: 7, difficulty: 'Medium', days: 7,
  arithmetic: 4, fractions: 2, stories: 2, mental: 0, money: 0, time: 0 };
const sum = (r: Recipe) => topics.reduce((n, [key]) => n + r[key], 0);
const draftKey = 'worksheetpack.studio.v1';

function restore(): Recipe {
  try {
    const r = JSON.parse(localStorage.getItem(draftKey) ?? 'null');
    if (r && [0,2].includes(r.version??0) && [1,3,5,7].includes(r.days) && [2,3,4,5].includes(r.grade)
        && ['Easy','Medium','Hard'].includes(r.difficulty)
        && Number.isInteger(r.table) && r.table >= 1 && r.table <= 12
        && topics.every(([key]) => Number.isInteger(r[key]) && r[key] >= 0 && r[key] <= 20)
        && sum(r) <= 20) {
      return Object.fromEntries(Object.keys(defaults).map(k => [k,r[k]])) as Recipe;
    }
  } catch { /* Browser storage may be unavailable. */ }
  return {...defaults,arithmetic:0,fractions:0,stories:0,mental:10,days:5};
}

@Component({
  selector: 'wp-studio', imports:[Account,FormsModule,PracticeDialog], standalone: true, templateUrl: './studio.html'
})
class Studio {
  readonly topics = topics;
  readonly tables = Array.from({length: 12}, (_, i) => i + 1);
  readonly recipe = signal(restore());
  readonly count = computed(() => sum(this.recipe()));
  readonly total = computed(() => this.count() * this.recipe().days);
  readonly quote = signal<Quote | null>(null);
  readonly live = signal(false);
  readonly billingAvailable = signal(false);
  readonly checkoutEnabled = signal(false);
  readonly plans = signal<Plan[]>([]);
  readonly status = signal('');
  readonly storageWarning = signal(false);
  readonly busy = signal(false);

  readonly icons=icons;
  readonly tabs=[
    ['mental','Mental maths',styles[0]],['arithmetic','Arithmetic',styles[1]],
    ['fractions','Fractions',styles[3]],['money','Money',styles[4]],['time','Time',styles[5]],
    ['stories','Maths stories',styles[6]],['mixed','Mixed pack',['#e7dfff','#5e3ed9','m12 3 10 5-10 5L2 8zM2 12l10 5 10-5M2 16l10 5 10-5']]
  ] as const;
  selected=signal<Topic|'mixed'>(this.category(this.recipe()));
  private mix=this.selected()==='mixed'?this.recipe():defaults;
  account=viewChild.required(Account);
  preview=viewChild.required<ElementRef<HTMLCanvasElement>>('preview');
  exportBox=viewChild.required<ElementRef<HTMLDialogElement>>('exportBox');
  day=signal(0);
  page=signal(0);
  answers=signal(false);
  title=signal('');
  section=signal(this.route());
  printing=false;
  freeCount=sum;
  week=computed(()=>practice(this.recipe(),this.account().seed()));
  layout=computed(()=>layout(this.recipe(),this.week()[this.day()]??[],this.title()));
  pageCount=computed(()=>this.layout().pages.length);
  private paint=effect(()=>{
    const {settings,pages}=this.layout(),canvas=this.preview().nativeElement;
    const day=this.day(),key=this.answers(),index=this.page();
    if(!pages[index])return;
    const render=()=>draw(canvas,settings,day,key,index,pages);
    render();
    void document.fonts.ready.then(()=>{if(this.layout().pages===pages && this.day()===day && this.answers()===key && this.page()===index)render()});
  });
  route(){
    const value=location.hash.slice(1);
    return ['upgrade','signin','account','saved','pricing'].includes(value)?value:'builder';
  }
  @HostListener('window:hashchange')
  navigate(){
    if(this.section()!==this.route()){
      this.account().password='';this.account().registering.set(false);
      this.account().message.set('');
    }
    this.section.set(this.route());window.scrollTo(0,0);
  }
  go(section:string){location.hash=section;this.navigate();}
  category(r:Recipe):Topic|'mixed'{
    const active=topics.filter(([k])=>r[k]);
    return active.length===1?active[0][0]:'mixed';
  }
  shuffle(){
    this.account().seed.set(this.account().fresh());
    this.change({version:2});
  }
  hint(){
    if(this.recipe().version!==2)return 'Original pack. Shuffle to use the new question mix.';

    return {mental:'Add, subtract, find missing numbers and continue patterns.',arithmetic:'Practise each fact before revisiting it in a new format.',fractions:'Find fractions of whole numbers.',time:'Convert hours and minutes into minutes.',money:'Calculate change in rupees.',stories:'Solve short multiplication stories.',mixed:'Set a topic to zero to leave it out.'}[this.selected()];
  }
  choose(topic:Topic|'mixed'){
    if(topic===this.selected())return;
    if(this.selected()==='mixed')this.mix=this.recipe();
    this.selected.set(topic);
    const patch:Partial<Recipe>={};
    for(const [k] of topics)patch[k]=topic==='mixed'?this.mix[k]:k===topic?10:0;
    this.change(patch);
  }
  setCount(n:number){const k=this.selected();if(k!=='mixed')this.change({[k]:n});}
  move(step:number){this.page.set(0);this.day.update(d=>d+step);}
  restorePack(r:Recipe){this.title.set('');this.answers.set(false);this.selected.set(this.category(r));this.change({...r,version:r.version??0});this.go('builder');}
  async save(){
    const a=this.account(),before=a.saves().length;
    if(before>=a.available()){this.go('saved');return;}
    await a.save();
    this.status.set(a.message());
  }
  async deliver(tier:string){
    const a=this.account(),quote=this.quote();
    if(!quote||a.pending())return;
    const recipe=tier==='free'?quote.freeCopy:this.recipe();
    const title=tier==='free'?'':this.title();
    a.customTitle=title;
    await a.download(tier);
    const days=a.document();
    if(!days.length || !this.exportBox().nativeElement.open){
      if(!days.length && a.session())this.options.set(await a.getOptions().catch(()=>null));
      return;
    }
    const canvas=document.createElement('canvas');
    canvas.width=1584;canvas.height=2240;
    const sheets:Uint8Array[]=[];
    try {
      for(const key of a.keys?[false,true]:[false]){
        for(const [d,items] of days.entries()){
          const {settings,pages}=layout(recipe,items,title);
          for(let i=0;i<pages.length;i++){
            draw(canvas,settings,d,key,i,pages);
            const data=canvas.toDataURL('image/jpeg',0.92).split(',')[1];
            sheets.push(Uint8Array.from(atob(data),c=>c.charCodeAt(0)));
          }
        }
      }
      const url=URL.createObjectURL(pdfFile(sheets,canvas.width,canvas.height));
      const link=document.createElement('a');
      link.href=url;
      if(this.printing){link.target='_blank';link.rel='noopener';}
      else link.download='WorksheetPack-Class-'+recipe.grade+'.pdf';
      link.click();
      setTimeout(()=>URL.revokeObjectURL(url),120000);
      this.exportBox().nativeElement.close();
      this.status.set(this.printing?'Use Print in the PDF viewer.':'PDF prepared.');
    } catch {a.message.set('Could not render the PDF. Reopen this pack to retry without another debit.');}
  }

  options=signal<{available:boolean;freeRepeat:boolean;fullRepeat:boolean}|null>(null);
  newPack(){
    const a=this.account();
    a.seed.set(a.fresh());a.keys=true;a.customTitle='';
    this.title.set('');this.answers.set(false);
    this.mix=defaults;
    this.restorePack({...defaults,arithmetic:0,fractions:0,stories:0,mental:10,days:5});
  }
  upgrade(){this.go(this.account().session()?.signed?'pricing':'upgrade');}
  demo=signal(false);
  local=location.origin==='http://127.0.0.1:5081';
  previewPlan=signal('');
  afterLogin(){
    if(this.section()==='upgrade')this.go('pricing');
    else this.go('account');
  }
  @HostListener('window:focus')
  syncPlan(){
    if(this.account().session()?.signed && this.checkoutEnabled())this.account().reload();
  }
  async changeDemo(){
    const a=this.account();
    if(a.pending())return;
    await a.switchDemo(this.previewPlan());
    this.planInfo().nativeElement.close();
  }
  planInfo=viewChild.required<ElementRef<HTMLDialogElement>>('planInfo');
  planAction(code:string){
    if(!this.account().session()?.signed){this.go('upgrade');return;}
    if(!this.checkoutEnabled()){
      this.previewPlan.set(code);
      this.planInfo().nativeElement.showModal();
    }else this.account().checkout(code);
  }
  constructor() {
    fetch('/api/v1/plans').then(async response => {
      if (response.ok) {
        const data = await response.json();
        this.plans.set(data.plans);
        this.demo.set(data.demo===true);
        this.live.set(data.live === true);
        this.billingAvailable.set(data.billingAvailable === true);
        this.checkoutEnabled.set(data.checkoutEnabled === true);
      }
    }).catch(() => this.plans.set([]));
  }

  change(patch: Partial<Recipe>) {
    const next = {...this.recipe(),version:2, ...patch};
    if (sum(next) > 20 || topics.some(([k]) => next[k] < 0)) return;
    this.day.set(0);this.page.set(0);this.recipe.set(next);
    this.quote.set(null);
    this.status.set('');
    try { localStorage.setItem(draftKey, JSON.stringify(next)); }
    catch { this.storageWarning.set(true); }
  }

  adjust(key: Topic, by: number) {
    this.change({[key]: this.recipe()[key] + by});
  }

  clear() {
    this.change({arithmetic:0, fractions:0, stories:0, mental:0, money:0, time:0});
  }

  async review(printing=false) {
    this.printing=printing;
    const draft = this.recipe();
    if (!sum(draft) || this.busy()) return;
    this.busy.set(true);
    this.status.set('Checking your pack…');
    try {
      const response = await fetch('/api/v1/exports/check', {
        method: 'POST', headers: {'Content-Type':'application/json'},
        body: JSON.stringify(draft), signal: AbortSignal.timeout(10000)
      });
      if (!response.ok) throw Error();
      const quote: Quote = await response.json();
      const a=this.account();
      this.options.set(null);
      if(a.session()){
        await a.refresh();
        this.options.set(await a.getOptions());
      }
      if (draft === this.recipe()) {
        this.quote.set(quote);
        this.status.set('');this.account().message.set('');this.exportBox().nativeElement.showModal();
      }
    } catch {
      if (draft === this.recipe()) this.status.set('Could not check your pack. Your selections are still here. Try again.');
    } finally { this.busy.set(false); }
  }
}
bootstrapApplication(Studio,{providers:[provideHttpClient(withInterceptors([sessionInterceptor]))]}).catch(() => console.error('Studio could not start.'));

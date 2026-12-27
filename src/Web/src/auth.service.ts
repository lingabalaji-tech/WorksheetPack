import type {Recipe} from './practice';
import { HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom, tap } from 'rxjs';

const root='/api/v1/';

export const sessionInterceptor:HttpInterceptorFn=(req,next)=>{
  if(!req.url.startsWith(root))return next(req);
  const auth=inject(AuthService);
  const current=auth.session();
  const mutation=!['GET','HEAD'].includes(req.method);
  const secured=mutation && current ? req.clone({setHeaders:{'X-Worksheet-Token':current.token}}) : req;
  return next(secured).pipe(tap({error:(error:HttpErrorResponse)=>{
    if(current && current===auth.session() && (error.status===401 || error.status===403)
      && !['login','mfa','recovery','authenticator/start'].includes(req.url.slice(root.length))){
      auth.reset();
    }
  }}));
};

@Injectable({providedIn:'root'})
export class AuthService {
  private readonly http=inject(HttpClient);
  private readonly current=signal<Session|null>(null);
  readonly session=this.current.asReadonly();
  private readonly tabs=typeof BroadcastChannel==='undefined'?null:new BroadcastChannel('worksheetpack-session');
  private deadline=0;
  private timer?:number;
  private lastRenewal=0;
  private renewing=false;
  private generation=0;
  readonly revision=signal(0);

  constructor(){
    for(const type of ['pointerdown','keydown','wheel','input']){
      document.addEventListener(type,event=>{
        if(event.isTrusted && !document.hidden)void this.activity();
      },{capture:true,passive:true});
    }
    document.addEventListener('visibilitychange',()=>{
      if(!document.hidden && this.session()?.signed && Date.now()>=this.deadline)this.reset();
    });
    if(this.tabs)this.tabs.onmessage=({data})=>{
      if(data==='identity')this.reset();
      if(data==='renew' && this.session()?.signed)void this.refresh().catch(()=>{});
    };
  }

  private schedule(seconds:number){
    window.clearTimeout(this.timer);
    this.deadline=Date.now()+seconds*1000;
    if(seconds>0)this.timer=window.setTimeout(()=>this.reset(),seconds*1000);
  }

  reset(){
    this.generation++;
    this.schedule(0);
    this.current.set(null);
    this.revision.update(n=>n+1);
    void this.refresh().catch(()=>{});
  }

  async existingSessionChanged(){
    this.generation++;
    this.schedule(0);
    this.current.set(null);
    this.tabs?.postMessage('identity');
    await this.refresh();
  }

  async refresh(){
    const old=this.session();
    const session=await this.request<Session>('session');
    if(old!==this.session())return;
    if(old && old.accountId!==session.accountId)this.revision.update(n=>n+1);
    this.current.set(session);
    this.schedule(session.signed?session.expiresIn:0);
  }

  private async activity(){
    const current=this.session();
    if(!current?.signed || this.renewing)return;
    if(Date.now()>=this.deadline){this.reset();return;}
    if(Date.now()-this.lastRenewal<30000 || this.deadline-Date.now()>270000)return;
    this.renewing=true;
    this.lastRenewal=Date.now();
    try{
      const result=await this.request<{expiresIn:number}>('session/renew',{});
      if(this.session()===current){
        this.schedule(result.expiresIn);
        this.tabs?.postMessage('renew');
      }
    }catch{ /* The existing deadline remains in force on network errors. */ }
    finally{this.renewing=false;}
  }

  async request<T>(path:string,body?:unknown):Promise<T>{
    const version=this.generation;
    try{
      const result=await firstValueFrom(this.http.request<T>(body===undefined?'GET':'POST',root+path,
        {body,timeout:body===undefined?15000:18000}));
      if(version!==this.generation)throw new Error('Session changed. Please retry.');
      return result;
    }catch(error){
      if(!(error instanceof HttpErrorResponse))throw error;
      const reasons:Record<number,string>={
        400:'Check the form and try again.',401:'Sign in or check your credentials.',
        402:'No credits left for this option.',403:'Session or permission changed. Check your account.',
        404:path.endsWith('/teacher')?'Separate answers require an active Plus plan and an unlocked full workbook.':'Workbook or account item unavailable.',
        409:'A request is pending or your balance changed. Refresh status.',
        429:'Too many attempts. Please wait before retrying.',503:'Account or payment services are unavailable.'
      };
      throw new Error(reasons[error.status]??'Request failed. Refresh status before retrying.');
    }
  }
}

export type Saved = {id?:string;recipe:Recipe;seed:number};
type Session = {
  packs:Saved[]; username:string|null; email:string|null; providers:string[];
  mfaEnabled:boolean; expiresIn:number; accountId:string|null; token:string; signed:boolean; admin:boolean; free:boolean; monthly:number; weekly:number; expires:number;
  notices:{id:string;message:string;read:boolean}[];
  orders:{id:string;plan:string;status:string;amount:number;created:number}[];
};

import {ChangeDetectorRef, inject, Component, ElementRef, output, viewChild} from '@angular/core';
import {FormsModule} from '@angular/forms';
import {Question, Recipe, skills} from './practice';

type Item = Question & {label:string};
const labels = {
  arithmetic:'Times tables', fractions:'Fractions', stories:'Maths stories',
  mental:'Mental maths', money:'Money', time:'Time'
};

@Component({
  selector:'wp-practice', standalone:true, imports:[FormsModule],
  templateUrl:'./practice-dialog.html'
})
export class PracticeDialog {
  private changes=inject(ChangeDetectorRef);
  private box=viewChild.required<ElementRef<HTMLDialogElement>>('box');
  private field=viewChild<ElementRef<HTMLInputElement>>('field');
  private submit=viewChild<ElementRef<HTMLButtonElement>>('submit');
  nextDay=output<number>();
  title='';
  day=0;
  original:Item[][]=[];
  items:Item[]=[];
  missed:Item[]=[];
  index=0;
  score=0;
  answer='';
  error='';
  checked=false;
  correct=false;
  revision=false;
  get question(){return this.items[this.index];}

  start(recipe:Recipe,days:Question[][],day:number){
    const active=skills.filter(k=>recipe[k]>0);
    this.title=active.length>1?'Mixed practice':labels[active[0]];
    const order=skills.flatMap(k=>Array.from({length:recipe[k]},()=>k));
    const seen=new Set<string>();
    this.original=days.map(rows=>rows.map((q,i)=>{
      const key=order[i];
      const focus={
        mental:recipe.version===2?'Mixed questions':'Addition',
        arithmetic:'Table of '+recipe.table, fractions:'Fraction of a set',
        money:'Rupees', time:'Minutes', stories:'Word problems'
      }[key];
      const repeat=seen.has(q.prompt);
      seen.add(q.prompt);
      return {...q,label:labels[key]+' · '+focus+(repeat?' · Revision':'')};
    }));
    this.day=day;
    this.begin(this.original[this.day]);
    this.changes.detectChanges();
    this.box().nativeElement.showModal();
  }

  begin(items:Item[],revision=false){
    this.items=items;
    this.revision=revision;
    this.missed=[];
    this.score=0;
    this.index=0;
    this.resetAnswer();
  }

  private resetAnswer(){
    this.answer=this.error='';
    this.checked=this.correct=false;
    requestAnimationFrame(()=>this.field()?.nativeElement.focus());
  }

  check(){
    if(this.checked){
      this.index++;
      this.resetAnswer();
      if(!this.question)requestAnimationFrame(()=>this.box().nativeElement.querySelector<HTMLButtonElement>('button.finishAction')?.focus());
      return;
    }
    if(!/^\d{1,9}$/.test(this.answer.trim())){
      this.error='Enter a whole number before checking.';
      this.field()?.nativeElement.focus();
      return;
    }
    this.error='';
    this.checked=true;
    this.correct=Number(this.answer)===this.question.answer;
    if(this.correct)this.score++;
    else this.missed.push(this.question);
    this.submit()?.nativeElement.focus();
  }
  advance(){
    this.day++;
    this.nextDay.emit(this.day);
    this.begin(this.original[this.day]);
  }
  clear(){
    this.original=[];this.items=[];this.missed=[];this.answer='';this.score=0;
  }
}

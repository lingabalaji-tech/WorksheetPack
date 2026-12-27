export type Recipe = {
  version?:number; grade:number; days:number; table:number; difficulty:string;
  mental:number; arithmetic:number; money:number; time:number; fractions:number; stories:number;
};
export type Question = { prompt:string; answer:number };

function legacy(recipe:Recipe,seed:number):Question[][] {
  let state=seed;
  const next=(cap:number)=>{
    state=(Math.imul(state,1664525)+1013904223)>>>0;
    return Math.floor(state * cap / 4294967296);
  };
  const level=recipe.difficulty==='Easy'?1:recipe.difficulty==='Hard'?3:2;
  const range=recipe.grade*level*5;
  return Array.from({length:recipe.days},()=>{
    const items:Question[]=[];
    for(let i=0;i<recipe.arithmetic;i++){
      const x=next(6+level*3)+1;
      items.push({prompt:recipe.table+' × '+x,answer:recipe.table*x});
    }
    for(let i=0;i<recipe.fractions;i++){
      const d=2+next(level+1), x=1+next(Math.floor(range/d));
      items.push({prompt:'1/'+d+' of '+(x*d),answer:x});
    }
    for(let i=0;i<recipe.stories;i++){
      const x=2+next(4*level),y=2+next(recipe.grade+2);
      items.push({prompt:x+' bags each hold '+y+' oranges. How many oranges in all?',answer:x*y});
    }
    for(let i=0;i<recipe.mental;i++){
      const x=1+next(range),y=1+next(range);
      items.push({prompt:x+' + '+y,answer:x+y});
    }
    for(let i=0;i<recipe.money;i++){
      const cost=1+next(range),change=1+next(range);
      items.push({prompt:'Spend ₹'+cost+' from ₹'+(cost+change)+'. Change in rupees?',answer:change});
    }
    for(let i=0;i<recipe.time;i++){
      const h=1+next(level*3),m=next(12)*5;
      items.push({prompt:'How many minutes in '+h+' h '+m+' min?',answer:h*60+m});
    }
    return items;
  });
}

// Each skill has an independent stream so a reduced day keeps the first
// questions of every included skill. Keep the ordering in sync with the API.
export const skills=['arithmetic','fractions','stories','mental','money','time'] as const;
export type Skill=typeof skills[number];

function series(recipe:Recipe,seed:number,skill:Skill,index:number):Question[]{
  let state=(seed+Math.imul(index+1,785413))>>>0;
  function pick(size:number){
    state=(Math.imul(state,1664525)+1013904223)>>>0;
    return Math.floor(state*size/4294967296);
  }
  const difficulty=['Easy','Medium','Hard'].indexOf(recipe.difficulty);
  const level=Math.max(0,Math.min(8,(recipe.grade-2)*2+difficulty));
  const max=[12,20,30,50,80,100,150,200,300][level];
  const table=recipe.table;
  const facts=Array.from({length:[12,20,30][difficulty]},(_,i)=>i+1);
  const fractions:Question[]=[];
  if(skill==='fractions' && recipe.fractions){
    for(let d=2;d<=Math.min(12,5+level);d++)
      for(let n=1;n<d;n++)
        for(let k=1;k<=14+level;k++)
          fractions.push({prompt:n+'/'+d+' of '+(k*d),answer:n*k});
  }
  const seen=new Set<string>();
  const items:Question[]=[];
  function build(i:number):Question{
    const q=(prompt:string,answer:number)=>({prompt,answer});
    switch(skill){
      case 'arithmetic':{
        const pos=i%facts.length;
        if(pos===0){
          const last=facts.at(-1);
          for(let j=facts.length-1;j>0;j--){
            const k=pick(j+1);
            [facts[j],facts[k]]=[facts[k],facts[j]];
          }
          if(facts[0]===last)[facts[0],facts[1]]=[facts[1],facts[0]];
        }
        const x=facts[pos], product=table*x;
        switch(Math.floor(i/facts.length)){
          case 0:return q(table+' × '+x,product);
          case 1:return q(table+' × ? = '+product,x);
          case 2:return q(product+' ÷ '+table,x);
          case 3:return q('? × '+table+' = '+product,x);
          case 4:return q(product+' ÷ ? = '+x,table);
          case 5:return q('? ÷ '+table+' = '+x,product);
          case 6:return q(product+', '+(product+table)+', ?',product+2*table);
          case 7:return q(product+', ?, '+(product+2*table),product+table);
          case 8:return q('?, '+(product+table)+', '+(product+2*table),product);
          case 9:return q((product+2*table)+', '+(product+table)+', ?',product);
          case 10:return q((product+2*table)+', ?, '+product,product+table);
          default:return q('?, '+(product+table)+', '+product,product+2*table);
        }
      }
      case 'mental':{
        const a=2+pick(max-1), b=1+pick(a-1);
        switch(i%4){
          case 0:return q(a+' + '+b,a+b);
          case 1:return q(a+' − '+b,a-b);
          case 2:return q(b+' + ? = '+a,a-b);
          default:{
            const step=[2,3,5,10,4,6,7,9,12][pick(Math.min(9,3+level))], x=pick(max+1);
            return q(x+', '+(x+step)+', '+(x+2*step)+', ?',x+3*step);
          }
        }
      }
      case 'fractions':{
        const j=pick(fractions.length),item=fractions[j];
        fractions[j]=fractions[fractions.length-1];
        fractions.pop();
        return item;
      }
      case 'stories':{
        const a=2+pick(max-1),b=1+pick(a-1),x=2+pick(6+level),y=2+pick(6+level);
        switch(i%4){
          case 0:return q(x+' trays hold '+y+' apples each. How many apples in all?',x*y);
          case 1:return q('Mira reads '+a+' pages on Monday and '+b+' on Tuesday. How many pages in all?',a+b);
          case 2:return q('A bus has '+a+' riders. '+b+' get off. How many remain?',a-b);
          default:return q('Share '+(x*y)+' pencils equally among '+x+' children. How many does each get?',y);
        }
      }
      case 'money':{
        const a=1+pick(max),b=1+pick(max);
        return i%2===0?q('Spend ₹'+a+' from ₹'+(a+b)+'. Change in rupees?',b)
          :q('A pen costs ₹'+a+' and a book costs ₹'+b+'. Total in rupees?',a+b);
      }
      case 'time':{
        const h=1+pick(3+level),m=pick(60);
        if(i%2===0)return q('How many minutes in '+h+' h '+m+' min?',h*60+m);
        const start=pick(30),end=start+1+pick(59-start);
        return q('Minutes from '+h+':'+String(start).padStart(2,'0')+' to '+h+':'+String(end).padStart(2,'0')+'?',end-start);
      }
    }
  }
  for(let i=0;i<recipe[skill]*recipe.days;i++){
    let item=build(i);
    if(skill!=='arithmetic'){
      for(let attempt=0;seen.has(item.prompt) && attempt<1024;attempt++)item=build(i);
      seen.add(item.prompt);
    }
    items.push(item);
  }
  return items;
}

export function practice(recipe:Recipe,seed:number):Question[][]{
  if(recipe.version!==2)return legacy(recipe,seed);
  const streams=skills.map((key,i)=>series(recipe,seed,key,i));
  return Array.from({length:recipe.days},(_,day)=>skills.flatMap((key,i)=>{
    const count=recipe[key];
    return streams[i].slice(day*count,(day+1)*count);
  }));
}
